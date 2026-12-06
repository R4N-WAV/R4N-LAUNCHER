using R4N.Launcher.Core.Catalog;

namespace R4N.Launcher.Core.Operations;

public enum BatchMode { Install, Update }

public enum BatchItemState { Queued, Running, Done, Failed, Skipped, Cancelled }

public sealed class BatchItem(CatalogProduct product)
{
    public CatalogProduct Product { get; } = product;
    public BatchItemState State { get; internal set; } = BatchItemState.Queued;
    public string Message { get; internal set; } = "";
    public string? Version { get; internal set; }
}

/// <summary>Install multiple / Update multiple. A batch starts from an EMPTY selection every time it is entered;
/// "Select all eligible" picks exactly what the shared resolver says can be installed (or updated) right now.
/// Items run one at a time through the single mutator (the operation engine), and each is resolved again just
/// before it runs: a product that stopped being eligible (installed elsewhere, already current, catalog
/// changed) is skipped, never forced. Cancelling stops before the next item; a running installer finishes.</summary>
public sealed class BatchCoordinator
{
    private readonly HashSet<string> _selected = new(StringComparer.Ordinal);

    public BatchMode Mode { get; private set; }
    public bool Active { get; private set; }
    public IReadOnlyCollection<string> Selected => _selected;

    public static bool Eligible(BatchMode mode, Resolution r) => mode == BatchMode.Install ? r.CanInstall : r.CanUpdate;

    public void Enter(BatchMode mode)
    {
        Mode = mode;
        Active = true;
        _selected.Clear();
    }

    public void Exit()
    {
        Active = false;
        _selected.Clear();
    }

    public bool Toggle(string productId, Resolution r)
    {
        if (!Active || !Eligible(Mode, r)) return false;
        if (!_selected.Add(productId)) _selected.Remove(productId);
        return true;
    }

    public void SelectAllEligible(IEnumerable<Resolution> all)
    {
        if (!Active) return;
        _selected.Clear();
        foreach (var r in all.Where(r => Eligible(Mode, r))) _selected.Add(r.ProductId);
    }

    /// <summary>Runs the selection in catalog order. <paramref name="resolve"/> gives the current resolution;
    /// <paramref name="run"/> performs one operation (the engine serialises them).</summary>
    public async Task<IReadOnlyList<BatchItem>> RunAsync(IReadOnlyList<CatalogProduct> products, Func<CatalogProduct, Resolution> resolve,
        Func<CatalogProduct, OpKind, CatalogRelease, CancellationToken, Task<OpResult>> run, Action<BatchItem>? changed, CancellationToken ct)
    {
        var items = products.Where(p => _selected.Contains(p.ProductId)).Select(p => new BatchItem(p)).ToList();
        foreach (var i in items) changed?.Invoke(i);
        var mode = Mode;
        foreach (var item in items)
        {
            if (ct.IsCancellationRequested)
            {
                item.State = BatchItemState.Cancelled; item.Message = "Cancelled before it started. Nothing was changed.";
                changed?.Invoke(item);
                continue;
            }
            var res = resolve(item.Product);
            if (!Eligible(mode, res) || res.Target is null)
            {
                item.State = BatchItemState.Skipped;
                item.Message = mode == BatchMode.Install ? "Skipped: no longer installable here (" + res.StatusText + ")." : "Skipped: no update to apply any more (" + res.StatusText + ").";
                changed?.Invoke(item);
                continue;
            }
            item.Version = res.Target.Version;
            item.State = BatchItemState.Running; item.Message = (mode == BatchMode.Install ? "Installing " : "Updating to ") + res.Target.Version;
            changed?.Invoke(item);
            OpResult r;
            try { r = await run(item.Product, mode == BatchMode.Install ? OpKind.Install : OpKind.Update, res.Target, ct).ConfigureAwait(false); }
            catch (Exception ex) { r = new OpResult(false, OpStage.Failed, ex.Message); }
            item.State = r.Success ? BatchItemState.Done : r.Stage == OpStage.Cancelled ? BatchItemState.Cancelled : BatchItemState.Failed;
            item.Message = r.Message;
            changed?.Invoke(item);
        }
        _selected.Clear();
        Active = false;
        return items;
    }
}
