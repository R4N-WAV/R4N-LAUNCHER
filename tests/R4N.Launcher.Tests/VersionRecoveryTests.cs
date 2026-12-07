using System.Text.Json;
using R4N.Launcher.Core.Catalog;
using R4N.Launcher.Core.Operations;

namespace R4N.Launcher.Tests;

/// <summary>Data Pack §2 migration: proven renumbered receipts recover their version; genuine 1.0.0 and later
/// installs survive; reruns change nothing; unknown fields and timestamps are kept.</summary>
public class VersionRecoveryTests
{
    private static CatalogFeed Feed()
    {
        var env = JsonSerializer.Deserialize<CatalogEnvelope>(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "data", "catalog-real-2.json")), CatalogFeed.Json)!;
        var feed = JsonSerializer.Deserialize<CatalogFeed>(Convert.FromBase64String(env.Payload), CatalogFeed.Json)!;
        CatalogValidator.Sanitize(feed);
        ReviewedFacts.Embedded.Apply(feed);
        return feed;
    }

    private static Receipt R(CatalogFeed f, string pid, string version, string? build = null)
    {
        var rel = f.Products.Single(p => p.ProductId == pid).Releases[0];
        return new Receipt(pid, version, build ?? rel.BuildId, rel.Installer.Sha256, rel.Installer.Family, rel.Installer.UninstallKey,
            @"C:\Program Files\Common Files\VST3\" + rel.Bundle.Name, rel.ManifestSha256, "install",
            new DateTimeOffset(2026, 12, 6, 13, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 12, 6, 14, 0, 0, TimeSpan.Zero));
    }

    [Fact]
    public void Recovers_proven_labels_keeps_genuine_and_later_installs_and_is_idempotent()
    {
        using var dir = new TempDir();
        var feed = Feed();
        var store = new ReceiptStore(dir.Sub("receipts"));
        store.Save(R(feed, "r4n.ih1", "1.0.0"));                         // renumbered build, recorded under its label
        store.Save(R(feed, "r4n.anbu", "1.0.0"));                        // genuine 1.0.0
        store.Save(R(feed, "r4n.kural", "1.0.1", "r4n.kural@1.0.1+later")); // a later legitimate install of another build
        store.Save(R(feed, "r4n.x", "1.0.0"));
        // an unknown product and a field from a newer launcher survive
        File.WriteAllText(Path.Combine(store.Folder, "r4n.future.json"), """{"productId":"r4n.future","version":"1.0.0","buildId":"b","installerSha256":"","family":"inno","uninstallKey":"k","bundlePath":"p","manifestSha256":"","operation":"install","installedUtc":"2026-12-01T00:00:00+00:00"}""");
        var ihFile = Path.Combine(store.Folder, "r4n.ih1.json");
        var json = File.ReadAllText(ihFile).TrimEnd('}') + ""","futureField":{"a":1}}""";
        File.WriteAllText(ihFile, json);
        var before = Snapshot(store.Folder);

        var ledger = Path.Combine(dir.Path, "version-recovery.jsonl");
        var m = new VersionRecovery(store, ledger);
        var first = m.Run(feed);
        Assert.Equal(["r4n.ih1", "r4n.x"], first.Select(e => e.ProductId).Order());
        var ih = store.Get("r4n.ih1")!;
        Assert.Equal("0.6.0", ih.Version);
        Assert.Equal("1.0.0", ih.PublishedVersion);
        Assert.Equal(new DateTimeOffset(2026, 12, 6, 14, 0, 0, TimeSpan.Zero), ih.LastVerifiedUtc);
        Assert.Equal(1, JsonDocument.Parse(File.ReadAllText(ihFile)).RootElement.GetProperty("futureField").GetProperty("a").GetInt32());
        Assert.Equal("0.5.2", store.Get("r4n.x")!.Version);
        Assert.Equal("1.0.0", store.Get("r4n.anbu")!.Version);
        Assert.Equal("1.0.1", store.Get("r4n.kural")!.Version);

        var after = Snapshot(store.Folder);
        foreach (var f in new[] { "r4n.anbu.json", "r4n.kural.json", "r4n.future.json" }) Assert.Equal(before[f], after[f]);

        Assert.Empty(m.Run(feed));                                       // rerun: nothing to do
        Assert.Empty(m.Run(feed));
        Assert.Equal(after, Snapshot(store.Folder));
        Assert.Equal(2, File.ReadAllLines(ledger).Length);
    }

    [Fact]
    public void Without_corrections_nothing_is_written()
    {
        using var dir = new TempDir();
        var store = new ReceiptStore(dir.Sub("receipts"));
        var feed = Samples.Feed(1, Samples.Product("r4n.test", Samples.Release("1.0.0")));
        Assert.Empty(new VersionRecovery(store, Path.Combine(dir.Path, "l.jsonl")).Run(feed));
        Assert.False(File.Exists(Path.Combine(dir.Path, "l.jsonl")));
    }

    private static Dictionary<string, string> Snapshot(string folder) =>
        Directory.GetFiles(folder).ToDictionary(f => Path.GetFileName(f), File.ReadAllText);
}
