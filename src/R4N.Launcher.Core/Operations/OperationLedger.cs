using R4N.Launcher.Core.Catalog;
using R4N.Launcher.Core.Install;

namespace R4N.Launcher.Core.Operations;

/// <summary>Which phases an attempt may go through. A read-only check only verifies.</summary>
public enum AttemptKind { Install, Repair, Uninstall, Check }

/// <summary>What one attempt is doing now, as the engine reported it. Immutable: the Library, the plug-in page and the
/// activity bar show the same one.</summary>
public sealed record OpSnapshot(long Ticket, string ProductId, AttemptKind Attempt, OpKind Kind, OpStage Stage, double? Fraction, string Message);

/// <summary>Attempts of operations by product (data pack 6.1). Every progress callback carries the ticket of its attempt,
/// so a callback that arrives after its attempt ended, belongs to another one, or runs backwards changes nothing. One
/// writer: the UI thread.</summary>
public sealed class OperationLedger
{
    private static readonly OpStage[] InstallPath = [OpStage.Queued, OpStage.Downloading, OpStage.Checking, OpStage.Installing, OpStage.Verifying];
    // a repair looks at the files first and verifies again after its installer
    private static readonly OpStage[] RepairPath = [OpStage.Queued, OpStage.Verifying, OpStage.Downloading, OpStage.Checking, OpStage.Installing, OpStage.Verifying];
    private static readonly OpStage[] UninstallPath = [OpStage.Queued, OpStage.Installing, OpStage.Verifying];
    private static readonly OpStage[] CheckPath = [OpStage.Queued, OpStage.Verifying];

    private sealed class Attempt(long ticket, OpStage[] path, CancellationTokenSource cts) { public long Ticket = ticket; public OpStage[] Path = path; public int At; public OpSnapshot Snapshot = null!; public CancellationTokenSource Cts = cts; }

    private readonly Dictionary<string, Attempt> _active = new(StringComparer.Ordinal);
    private long _next;

    /// <summary>The product's snapshot changed; null when its attempt ended.</summary>
    public event Action<string, OpSnapshot?>? Changed;

    public OpSnapshot? this[string productId] => _active.TryGetValue(productId, out var a) ? a.Snapshot : null;
    public bool IsCurrent(OpTicket t) => _active.TryGetValue(t.ProductId, out var a) && a.Ticket == t.Id;

    /// <summary>Starts an attempt, or null when this product already has one (a double click).</summary>
    public OpTicket? Begin(string productId, OpKind kind, string message, bool check = false)
    {
        if (_active.ContainsKey(productId)) return null;
        var attempt = check ? AttemptKind.Check : kind switch { OpKind.Repair => AttemptKind.Repair, OpKind.Uninstall => AttemptKind.Uninstall, _ => AttemptKind.Install };
        var path = attempt switch { AttemptKind.Check => CheckPath, AttemptKind.Repair => RepairPath, AttemptKind.Uninstall => UninstallPath, _ => InstallPath };
        var a = new Attempt(++_next, path, new CancellationTokenSource());
        a.Snapshot = new OpSnapshot(a.Ticket, productId, attempt, kind, OpStage.Queued, null, message);
        _active[productId] = a;
        Changed?.Invoke(productId, a.Snapshot);
        return new OpTicket(a.Ticket, productId, kind, a.Cts);
    }

    /// <summary>Applies one engine report. False when it was not for this moment of this attempt.</summary>
    public bool Progress(OpTicket t, OpProgress p)
    {
        if (!_active.TryGetValue(t.ProductId, out var a) || a.Ticket != t.Id || p.ProductId != t.ProductId || p.Kind != t.Kind) return false;
        var to = -1;
        for (var i = a.At; i < a.Path.Length; i++) if (a.Path[i] == p.Stage) { to = i; break; }
        if (to < 0) return false;
        // the last check needs an installer before it: a late report of a repair's first check is not the second one
        if (p.Stage == OpStage.Verifying && to == a.Path.Length - 1 && a.At < to && a.Path[to - 1] == OpStage.Installing && a.Path[a.At] != OpStage.Installing) return false;
        double? f = p.Fraction is { } x && double.IsFinite(x) ? Math.Clamp(x, 0, 1) : null;
        if (to == a.At && f is { } now && a.Snapshot.Fraction is { } was && now < was) return false;   // the same phase never runs backwards
        a.At = to;
        a.Snapshot = a.Snapshot with { Stage = p.Stage, Fraction = f, Message = p.Message };
        Changed?.Invoke(t.ProductId, a.Snapshot);
        return true;
    }

    /// <summary>Ends the attempt: its spinner and its Cancel stop now, whatever is shown or read afterwards. False when
    /// it had ended already.</summary>
    public bool Finish(OpTicket t)
    {
        if (!_active.TryGetValue(t.ProductId, out var a) || a.Ticket != t.Id) return false;
        _active.Remove(t.ProductId);
        a.Cts.Dispose();
        Changed?.Invoke(t.ProductId, null);
        return true;
    }

    /// <summary>Cancels this attempt only; an attempt that ended is left alone.</summary>
    public void Cancel(OpTicket t) { if (IsCurrent(t)) t.Cts.Cancel(); }

    /// <summary>Whether what is on the PC now agrees with a successful result: success is only shown when both do.</summary>
    public static bool Agrees(OpKind kind, CatalogRelease? target, Detection now) => kind switch
    {
        OpKind.Uninstall => now.Record is null,
        OpKind.Repair => now.Manageable && now.Build is not null,
        _ => target is not null && now.Manageable && now.Version == target.SemVer,
    };

    public static OpResult Reconcile(OpResult r, OpKind kind, CatalogRelease? target, string name, Detection now) =>
        !r.Success || Agrees(kind, target, now) ? r
        : r with
        {
            Success = false, Stage = OpStage.Failed,
            Message = kind == OpKind.Uninstall
                ? $"{name} was reported as removed, but it is still registered as installed. Check for it in Apps & Features."
                : $"{name} was installed, but checking again found {(now.Version is { } v ? "version " + v : now.IsInstalled ? "a version that cannot be identified" : "no installation")}. Use Check files to see its state.",
        };
}

/// <summary>One attempt. <see cref="Cts"/> belongs to it alone and is disposed when it ends.</summary>
public sealed class OpTicket(long id, string productId, OpKind kind, CancellationTokenSource cts)
{
    public long Id { get; } = id;
    public string ProductId { get; } = productId;
    public OpKind Kind { get; } = kind;
    internal CancellationTokenSource Cts { get; } = cts;
    public CancellationToken Token { get; } = cts.Token;
}
