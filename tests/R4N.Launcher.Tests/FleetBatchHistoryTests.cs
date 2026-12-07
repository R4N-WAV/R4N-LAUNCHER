using System.Text.Json;
using R4N.Launcher.Core.Catalog;
using R4N.Launcher.Core.Install;
using R4N.Launcher.Core.Operations;
using R4N.Launcher.Core.Util;
using R4N.Launcher.Core.Versioning;

namespace R4N.Launcher.Tests;

public class FleetRepairTests
{
    private static OpResult Healthy() => new(true, OpStage.Done, "ok", new VerifyResult(3, [], [], []));
    private static OpResult Damaged() => new(false, OpStage.Done, "bad", new VerifyResult(3, ["a"], [], []));
    private static OpResult Unknown() => new(false, OpStage.Done, "Version 0.1.0 is not in the catalog; nothing to compare the files with.");

    [Fact]
    public async Task Healthy_fleet_means_zero_writes()
    {
        var products = Enumerable.Range(0, 9).Select(i => Samples.Product($"r4n.p{i}")).ToList();
        var repairs = 0;
        var fleet = new FleetRepair((_, _) => Task.FromResult(Healthy()), (_, _) => { repairs++; return Task.FromResult(Healthy()); });
        var scan = await fleet.ScanAsync(products, null, CancellationToken.None);
        Assert.True(scan.NothingToRepair);
        var outcomes = await fleet.RepairAsync(scan, null, CancellationToken.None);
        Assert.Empty(outcomes);
        Assert.Equal(0, repairs);
        Assert.Contains("Nothing was changed", scan.Summary);
    }

    [Fact]
    public async Task Scan_finishes_for_every_product_before_any_repair_and_only_damaged_are_repaired()
    {
        var products = new[] { Samples.Product("r4n.a"), Samples.Product("r4n.b"), Samples.Product("r4n.c"), Samples.Product("r4n.d") };
        var log = new List<string>();
        var state = new Dictionary<string, OpResult> { ["r4n.a"] = Healthy(), ["r4n.b"] = Damaged(), ["r4n.c"] = Unknown(), ["r4n.d"] = Damaged() };
        var fleet = new FleetRepair(
            (p, _) => { log.Add("check " + p.ProductId); return Task.FromResult(state[p.ProductId]); },
            (p, _) => { log.Add("repair " + p.ProductId); state[p.ProductId] = Healthy(); return Task.FromResult(new OpResult(true, OpStage.Done, "repaired", Repaired: 1)); });
        var scan = await fleet.ScanAsync(products, null, CancellationToken.None);
        Assert.Equal(["check r4n.a", "check r4n.b", "check r4n.c", "check r4n.d"], log);   // barrier: no write during the scan
        Assert.Equal(["r4n.b", "r4n.d"], scan.Damaged.Select(d => d.Product.ProductId));
        Assert.Equal(1, scan.Unverifiable);
        log.Clear();
        var outcomes = await fleet.RepairAsync(scan, null, CancellationToken.None);
        Assert.Equal(["check r4n.b", "repair r4n.b", "check r4n.d", "repair r4n.d"], log);
        Assert.All(outcomes, o => Assert.True(o.Success));
    }

    [Fact]
    public async Task A_product_that_healed_since_the_scan_is_not_touched()
    {
        var p = Samples.Product("r4n.a");
        var calls = 0;
        var fleet = new FleetRepair((_, _) => Task.FromResult(calls++ == 0 ? Damaged() : Healthy()), (_, _) => throw new InvalidOperationException("must not repair"));
        var scan = await fleet.ScanAsync([p], null, CancellationToken.None);
        var o = await fleet.RepairAsync(scan, null, CancellationToken.None);
        Assert.Contains("no longer damaged", o.Single().Message);
    }
}

public class BatchCoordinatorTests
{
    private static Resolution Res(CatalogProduct p, ResolutionState s) =>
        new(p.ProductId, s, null, null, p.Releases[0], p.Releases[0], s is ResolutionState.Available or ResolutionState.UpdateAvailable ? p.Releases[0] : null, "r", p.Releases, [], []);

    [Fact]
    public void Entry_starts_empty_and_select_all_takes_only_eligible()
    {
        var a = Samples.Product("r4n.a"); var b = Samples.Product("r4n.b"); var c = Samples.Product("r4n.c");
        var bc = new BatchCoordinator();
        bc.Enter(BatchMode.Update);
        var all = new[] { Res(a, ResolutionState.UpdateAvailable), Res(b, ResolutionState.NoPluginChanges), Res(c, ResolutionState.UpdateUnverified) };
        Assert.Empty(bc.Selected);
        bc.SelectAllEligible(all);
        Assert.Equal(["r4n.a"], bc.Selected);
        Assert.False(bc.Toggle("r4n.b", all[1]));             // not eligible: cannot be ticked
        bc.Exit();
        bc.Enter(BatchMode.Update);
        Assert.Empty(bc.Selected);                            // fresh every time
        bc.Enter(BatchMode.Install);
        bc.SelectAllEligible([Res(a, ResolutionState.Available), Res(b, ResolutionState.Current)]);
        Assert.Equal(["r4n.a"], bc.Selected);
    }

    [Fact]
    public async Task Runs_one_at_a_time_and_skips_what_stopped_being_eligible()
    {
        var a = Samples.Product("r4n.a"); var b = Samples.Product("r4n.b"); var c = Samples.Product("r4n.c");
        var bc = new BatchCoordinator();
        bc.Enter(BatchMode.Install);
        bc.SelectAllEligible([Res(a, ResolutionState.Available), Res(b, ResolutionState.Available), Res(c, ResolutionState.Available)]);
        var running = 0; var maxParallel = 0; var ran = new List<string>();
        var states = new Dictionary<string, ResolutionState> { ["r4n.a"] = ResolutionState.Available, ["r4n.b"] = ResolutionState.Current, ["r4n.c"] = ResolutionState.Available };
        var items = await bc.RunAsync([a, b, c], p => Res(p, states[p.ProductId]), async (p, kind, rel, _) =>
        {
            Assert.Equal(OpKind.Install, kind);
            maxParallel = Math.Max(maxParallel, ++running);
            await Task.Delay(5);
            running--;
            ran.Add(p.ProductId);
            return new OpResult(p.ProductId != "r4n.c", OpStage.Done, p.ProductId == "r4n.c" ? "installer failed" : "ok");
        }, null, CancellationToken.None);
        Assert.Equal(1, maxParallel);
        Assert.Equal(["r4n.a", "r4n.c"], ran);
        Assert.Equal([BatchItemState.Done, BatchItemState.Skipped, BatchItemState.Failed], items.Select(i => i.State));
        Assert.False(bc.Active);
    }

    [Fact]
    public async Task Cancel_stops_before_the_next_item()
    {
        var a = Samples.Product("r4n.a"); var b = Samples.Product("r4n.b");
        var bc = new BatchCoordinator();
        bc.Enter(BatchMode.Install);
        bc.SelectAllEligible([Res(a, ResolutionState.Available), Res(b, ResolutionState.Available)]);
        using var cts = new CancellationTokenSource();
        var items = await bc.RunAsync([a, b], p => Res(p, ResolutionState.Available), (p, _, _, _) =>
        {
            cts.Cancel();
            return Task.FromResult(new OpResult(true, OpStage.Done, "ok"));
        }, null, cts.Token);
        Assert.Equal([BatchItemState.Done, BatchItemState.Cancelled], items.Select(i => i.State));
    }
}

public class ReleaseHistoryTests
{
    [Fact]
    public void Boilerplate_is_filtered_and_empty_stays_empty()
    {
        var notes = "IH1 1.0.0 for Windows.\n\n- **IH1-1.0.0-Windows-x64-Setup.exe**: close your DAW, run it.\n- **r4n-manifest.json**: file list.\n- Faster `formation` view\n";
        Assert.Equal(["Faster formation view"], NotesExtractor.FromMarkdown(notes));
        Assert.Empty(NotesExtractor.FromMarkdown("Cry 1.0.0 for Windows (64-bit VST3). Run Cry-1.0.0-Windows-Setup.exe."));
        Assert.Empty(NotesExtractor.FromMarkdown(null));
    }

    [Fact]
    public void Builds_are_kept_forever_and_marked_unavailable()
    {
        using var dir = new TempDir();
        var file = Path.Combine(dir.Path, "release-history.json");
        var r1 = Samples.Release("1.0.0"); r1.Notes = ["first"];
        var r2 = Samples.Release("1.1.0"); r2.Notes = ["second"];
        var p = Samples.Product("r4n.test", r2, r1);
        p.History = [new HistoricalRelease { Version = "0.4.0", Notes = ["legacy"], Source = "abc" }];
        var store = new ReleaseHistoryStore(file);
        store.Merge(Samples.Feed(1, p), DateTimeOffset.UtcNow);
        store.Save();

        // the next catalog drops 1.0.0 and republishes 1.1.0 as a different build
        var r2b = Samples.Release("1.1.0"); r2b.BuildId = "test@1.1.0-rebuild";
        var store2 = new ReleaseHistoryStore(file);
        store2.Merge(Samples.Feed(2, Samples.Product("r4n.test", r2b)), DateTimeOffset.UtcNow);
        var list = store2.For("r4n.test");
        Assert.Equal(["1.1.0", "1.1.0", "1.0.0", "0.4.0"], list.Select(e => e.Version));
        Assert.False(list.Single(e => e.BuildId == "test@1.0.0").Available);
        Assert.False(list.Single(e => e.BuildId == "test@1.1.0").Available);
        Assert.True(list.Single(e => e.BuildId == "test@1.1.0-rebuild").Available);
        Assert.Equal(["first"], list.Single(e => e.Version == "1.0.0").Notes);
        Assert.True(list.Single(e => e.Version == "0.4.0").Legacy);
    }
}

public class SettingsTests
{
    [Fact]
    public void Unknown_fields_survive_a_save()
    {
        using var dir = new TempDir();
        var f = Path.Combine(dir.Path, "settings.json");
        File.WriteAllText(f, """{"includeBeta":true,"futureThing":{"a":1},"motion":"reduced"}""");
        var s = Settings.Load(f);
        Assert.Equal("reduced", s.Motion);
        // the 1.1.0 "offer beta versions" preference no longer filters anything; it is kept untouched, not obeyed
        Assert.True(s.Unknown!["includeBeta"].GetBoolean());
        s.Save(f);
        using var doc = JsonDocument.Parse(File.ReadAllText(f));
        Assert.Equal(1, doc.RootElement.GetProperty("futureThing").GetProperty("a").GetInt32());
    }
}
