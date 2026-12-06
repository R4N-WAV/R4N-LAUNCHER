using R4N.Launcher.Core.Catalog;

namespace R4N.Launcher.Core.Operations;

public enum ScanVerdict { Healthy, Damaged, Unverifiable, NotInstalled }

public sealed record ScanItem(CatalogProduct Product, ScanVerdict Verdict, string Message);

public sealed record ScanReport(IReadOnlyList<ScanItem> Items)
{
    public IReadOnlyList<ScanItem> Damaged => Items.Where(i => i.Verdict == ScanVerdict.Damaged).ToList();
    public int Healthy => Items.Count(i => i.Verdict == ScanVerdict.Healthy);
    public int Unverifiable => Items.Count(i => i.Verdict == ScanVerdict.Unverifiable);
    public bool NothingToRepair => Damaged.Count == 0;

    public string Summary => Items.Count == 0 ? "No R4N plug-ins are installed."
        : NothingToRepair
            ? $"All {Healthy} checked installation{(Healthy == 1 ? "" : "s")} match their published files. Nothing was changed." +
              (Unverifiable > 0 ? $" {Unverifiable} could not be checked (no published build to compare with)." : "")
            : $"{Damaged.Count} of {Items.Count} installation{(Items.Count == 1 ? "" : "s")} have damaged or missing files: {string.Join(", ", Damaged.Select(d => d.Product.DisplayName))}." +
              (Unverifiable > 0 ? $" {Unverifiable} could not be checked." : "");
}

public sealed record RepairOutcome(CatalogProduct Product, bool Success, string Message);

/// <summary>Repair for the whole fleet in two phases. Phase 1 is a read-only scan of EVERY installed product and
/// completes (a barrier) before anything is written. Phase 2 repairs only products the scan found damaged, each
/// to the exact build that is installed, one at a time, and only when asked. A healthy fleet means zero writes.</summary>
public sealed class FleetRepair(
    Func<CatalogProduct, CancellationToken, Task<OpResult>> check,
    Func<CatalogProduct, CancellationToken, Task<OpResult>> repair)
{
    public static ScanVerdict Classify(OpResult r) =>
        r.Message == "Not installed." ? ScanVerdict.NotInstalled
        : r.Verification is null ? ScanVerdict.Unverifiable
        : r.Verification.Ok ? ScanVerdict.Healthy
        : ScanVerdict.Damaged;

    public async Task<ScanReport> ScanAsync(IReadOnlyList<CatalogProduct> installed, IProgress<(int Done, int Total, string Name)>? progress, CancellationToken ct)
    {
        var items = new List<ScanItem>();
        for (var i = 0; i < installed.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            progress?.Report((i, installed.Count, installed[i].DisplayName));
            var r = await check(installed[i], ct).ConfigureAwait(false);
            var v = Classify(r);
            if (v != ScanVerdict.NotInstalled) items.Add(new ScanItem(installed[i], v, r.Message));
        }
        progress?.Report((installed.Count, installed.Count, ""));
        return new ScanReport(items);
    }

    /// <summary>Repairs exactly the damaged products of a completed scan. Each is re-checked first: one that
    /// became healthy (or was changed) since the scan is left alone.</summary>
    public async Task<IReadOnlyList<RepairOutcome>> RepairAsync(ScanReport scan, IProgress<(int Done, int Total, string Name)>? progress, CancellationToken ct)
    {
        var outcomes = new List<RepairOutcome>();
        var damaged = scan.Damaged;
        for (var i = 0; i < damaged.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var p = damaged[i].Product;
            progress?.Report((i, damaged.Count, p.DisplayName));
            var again = Classify(await check(p, ct).ConfigureAwait(false));
            if (again != ScanVerdict.Damaged)
            {
                outcomes.Add(new RepairOutcome(p, true, $"{p.DisplayName}: no longer damaged; left as it is."));
                continue;
            }
            var r = await repair(p, ct).ConfigureAwait(false);
            outcomes.Add(new RepairOutcome(p, r.Success, $"{p.DisplayName}: {r.Message}"));
        }
        progress?.Report((damaged.Count, damaged.Count, ""));
        return outcomes;
    }
}
