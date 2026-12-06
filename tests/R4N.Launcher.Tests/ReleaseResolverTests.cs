using System.Text;
using System.Text.Json;
using R4N.Launcher.Core.Catalog;
using R4N.Launcher.Core.Install;
using R4N.Launcher.Core.Platform;
using R4N.Launcher.Core.Versioning;

namespace R4N.Launcher.Tests;

/// <summary>One decision procedure for every surface. Includes the nine rows of the owner's 1.0.1 screenshot,
/// replayed against the REAL signed catalog (sequence 2), and the fixtures of Data Pack §2.</summary>
public class ReleaseResolverTests
{
    private static readonly SemVersion Launcher = SemVersion.Parse("1.1.0");

    private static CatalogFeed RealFeed(string file = "catalog-real-2.json")
    {
        var env = JsonSerializer.Deserialize<CatalogEnvelope>(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "data", file)), CatalogFeed.Json)!;
        var feed = JsonSerializer.Deserialize<CatalogFeed>(Convert.FromBase64String(env.Payload), CatalogFeed.Json)!;
        Assert.Empty(CatalogValidator.Sanitize(feed));
        ReviewedFacts.Embedded.Apply(feed);
        return feed;
    }

    /// <summary>What the detector reports: an installer record with this DisplayVersion, and the catalog build
    /// when the installed binary's fingerprint matches one (fingerprint = true).</summary>
    private static Detection Installed(CatalogProduct p, string version, bool fingerprint)
    {
        var key = p.Releases[0].Installer.UninstallKey;
        var rec = new UninstallEntry(key, "HKLM", p.DisplayName, version, @"C:\Program Files\Common Files\VST3\", "unins000.exe", null, "R4N");
        var v = SemVersion.ParseLoose(version);
        var build = fingerprint ? p.Releases.FirstOrDefault(r => r.SemVer == v) : null;
        Assert.True(!fingerprint || build is not null, $"{p.ProductId} {version} is not a catalog build");
        return new Detection(p.ProductId, rec, v, fingerprint ? VersionEvidence.RecordAndFingerprint : VersionEvidence.InstallerRecord, build,
            @"C:\Program Files\Common Files\VST3\" + p.Releases[0].Bundle.Name, [], []);
    }

    // the owner's screenshot (1.0.1): installed versions as Apps & Features shows them
    [Theory]
    [InlineData("r4n.anbu", "1.0.0", true, ResolutionState.Current)]
    [InlineData("r4n.atelier", "0.4.0", false, ResolutionState.NoPluginChanges)]
    [InlineData("r4n.cry", "1.1.0", true, ResolutionState.InstalledNewer)]
    [InlineData("r4n.ih1", "0.6.0", false, ResolutionState.NoPluginChanges)]
    [InlineData("r4n.isai", "0.13.0", false, ResolutionState.UpdateUnverified)]
    [InlineData("r4n.kural", "0.2.0", false, ResolutionState.UpdateUnverified)]
    [InlineData("r4n.neethi", "1.0.0", true, ResolutionState.Current)]
    [InlineData("r4n.thudi", "1.0.0", true, ResolutionState.Current)]
    [InlineData("r4n.x", "0.1.0", false, ResolutionState.UpdateUnverified)]
    public void Screenshot_rows_reconcile_with_no_false_offer(string id, string installed, bool fingerprint, ResolutionState expected)
    {
        var p = RealFeed().Products.Single(x => x.ProductId == id);
        var r = ReleaseResolver.Resolve(p, Installed(p, installed, fingerprint), includeBeta: false, Launcher, 26100);
        Assert.Equal(expected, r.State);
        Assert.False(r.CanUpdate, $"{id}: {r.Reason}");   // the whole fleet: nothing to update on this machine
    }

    [Fact]
    public void Screenshot_fleet_counts_zero_updates_and_names_cry_beta()
    {
        var feed = RealFeed();
        var rows = new (string, string, bool)[]
        {
            ("r4n.anbu", "1.0.0", true), ("r4n.atelier", "0.4.0", false), ("r4n.cry", "1.1.0", true), ("r4n.ih1", "0.6.0", false),
            ("r4n.isai", "0.13.0", false), ("r4n.kural", "0.2.0", false), ("r4n.neethi", "1.0.0", true), ("r4n.thudi", "1.0.0", true), ("r4n.x", "0.1.0", false),
        };
        var res = rows.Select(t => { var p = feed.Products.Single(x => x.ProductId == t.Item1); return ReleaseResolver.Resolve(p, Installed(p, t.Item2, t.Item3), false, Launcher, 26100); }).ToList();
        Assert.Equal(0, res.Count(r => r.CanUpdate));
        var cry = res.Single(r => r.ProductId == "r4n.cry");
        Assert.Equal("Latest stable 1.0.0 · 1.1.0 beta published", cry.AvailableText);
        Assert.Equal("Beta build installed (newer than stable)", cry.StatusText);
        Assert.Contains("beta", cry.Reason);
        Assert.Null(cry.Target);                            // never a downgrade offer
    }

    [Fact]
    public void Cry_with_beta_on_is_current()
    {
        var p = RealFeed().Products.Single(x => x.ProductId == "r4n.cry");
        var r = ReleaseResolver.Resolve(p, Installed(p, "1.1.0", true), includeBeta: true, Launcher, 26100);
        Assert.Equal(ResolutionState.Current, r.State);
        Assert.Equal("Latest beta 1.1.0", r.AvailableText);
    }

    [Fact]
    public void Cry_100_installed_beta_off_is_current_and_beta_on_is_an_update()
    {
        var p = RealFeed().Products.Single(x => x.ProductId == "r4n.cry");
        Assert.Equal(ResolutionState.Current, ReleaseResolver.Resolve(p, Installed(p, "1.0.0", true), false, Launcher, 26100).State);
        var on = ReleaseResolver.Resolve(p, Installed(p, "1.0.0", true), true, Launcher, 26100);
        Assert.Equal(ResolutionState.UpdateAvailable, on.State);
        Assert.Equal("1.1.0", on.Target!.Version);
    }

    [Fact]
    public void Reviewed_facts_apply_to_the_exact_build_only()
    {
        var feed = RealFeed();
        var ih1 = feed.Products.Single(x => x.ProductId == "r4n.ih1");
        Assert.Equal(["0.6.0"], ih1.Releases[0].EquivalentTo!);
        Assert.NotEmpty(ih1.Releases[0].Notes!);
        Assert.Contains(ih1.History!, h => h.Version == "0.2.1");
        Assert.NotNull(feed.Products.Single(x => x.ProductId == "r4n.isai").Delivery);

        // a rebuild of 1.0.0 with another buildId inherits nothing
        var rebuilt = Samples.Product("r4n.ih1", Samples.Release("1.0.0"));
        var f2 = new CatalogFeed { Schema = 1, Products = [rebuilt] };
        ReviewedFacts.Embedded.Apply(f2);
        Assert.Null(rebuilt.Releases[0].EquivalentTo);
        Assert.Null(rebuilt.Releases[0].Notes);
    }

    [Fact]
    public void Sequence_1_catalog_resolves_the_same_way()
    {
        var p = RealFeed("catalog-real-1.json").Products.Single(x => x.ProductId == "r4n.cry");
        Assert.Equal(ResolutionState.InstalledNewer, ReleaseResolver.Resolve(p, Installed(p, "1.1.0", true), false, Launcher, 26100).State);
    }

    // ---- Data Pack §2 fixtures ----

    private static Detection Det(CatalogProduct p, string v, bool fp) => Installed(p, v, fp);

    [Fact]
    public void Changed_newer_release_is_an_update()
    {
        var p = Samples.Product("r4n.test", Samples.Release("1.0.0"), Samples.Release("1.1.0"));
        var r = ReleaseResolver.Resolve(p, Det(p, "1.0.0", true), false, Launcher, 26100);
        Assert.Equal(ResolutionState.UpdateAvailable, r.State);
        Assert.Equal("Update available: 1.1.0", r.StatusText);
    }

    [Fact]
    public void Numeric_ordering_110_over_19()
    {
        var p = Samples.Product("r4n.test", Samples.Release("1.9.0"), Samples.Release("1.10.0"));
        var r = ReleaseResolver.Resolve(p, Det(p, "1.9.0", true), false, Launcher, 26100);
        Assert.Equal("1.10.0", r.Target!.Version);
        Assert.Equal(ResolutionState.Current, ReleaseResolver.Resolve(p, Det(p, "1.10.0", true), false, Launcher, 26100).State);
    }

    [Fact]
    public void Identical_rewrap_is_no_plugin_changes_although_the_installer_differs()
    {
        var files = new Dictionary<string, byte[]> { ["Test.vst3/Contents/x86_64-win/Test.vst3"] = Encoding.UTF8.GetBytes("same plug-in") };
        var a = Samples.Release("1.0.0", files: files, installer: Encoding.UTF8.GetBytes("installer A"));
        var b = Samples.Release("1.0.1", files: files, installer: Encoding.UTF8.GetBytes("installer B, other title"));
        Assert.NotEqual(a.Installer.Sha256, b.Installer.Sha256);
        Assert.Equal(a.ContentId, b.ContentId);
        var p = Samples.Product("r4n.test", a, b);
        var r = ReleaseResolver.Resolve(p, Det(p, "1.0.0", true), false, Launcher, 26100);
        Assert.Equal(ResolutionState.NoPluginChanges, r.State);
        Assert.False(r.CanUpdate);
    }

    [Fact]
    public void Older_release_is_never_an_update()
    {
        var p = Samples.Product("r4n.test", Samples.Release("1.0.0"), Samples.Release("2.0.0"));
        var r = ReleaseResolver.Resolve(p, Det(p, "2.0.0", true), false, Launcher, 26100);
        Assert.Equal(ResolutionState.Current, r.State);
        Assert.Null(r.Target);
    }

    [Fact]
    public void Local_build_newer_than_every_release_is_not_published_fact()
    {
        var p = Samples.Product("r4n.test", Samples.Release("1.0.0"));
        var r = ReleaseResolver.Resolve(p, Det(p, "3.0.0", false), false, Launcher, 26100);
        Assert.Equal(ResolutionState.InstalledNewer, r.State);
        Assert.Equal("Latest 1.0.0", r.AvailableText);
        Assert.Contains("not installed from a release", r.Reason);
    }

    [Fact]
    public void Legacy_build_with_a_later_changed_release_is_an_update()
    {
        var p = Samples.Product("r4n.test", Samples.Release("1.0.0"), Samples.Release("1.1.0"));
        var r = ReleaseResolver.Resolve(p, Det(p, "0.5.0", false), false, Launcher, 26100);
        Assert.Equal(ResolutionState.UpdateAvailable, r.State);
        Assert.Equal("1.1.0", r.Target!.Version);
    }

    [Fact]
    public void Declared_equivalence_followed_by_a_change_is_an_update()
    {
        var a = Samples.Release("1.0.0"); a.EquivalentTo = ["0.6.0"];
        var p = Samples.Product("r4n.test", a, Samples.Release("1.1.0"));
        var r = ReleaseResolver.Resolve(p, Det(p, "0.6.0", false), false, Launcher, 26100);
        Assert.Equal(ResolutionState.UpdateAvailable, r.State);
        Assert.Contains("declared equal to 0.6.0", r.Reason);
    }

    [Fact]
    public void Equivalence_must_name_an_older_version()
    {
        var a = Samples.Release("1.0.0"); a.EquivalentTo = ["2.0.0"];
        var feed = Samples.Feed(1, Samples.Product("r4n.test", a));
        var problems = CatalogValidator.Sanitize(feed);
        Assert.Null(feed.Products[0].Releases[0].EquivalentTo);
        Assert.Contains(problems, x => x.Contains("equivalence ignored"));
    }

    [Fact]
    public void Same_version_with_a_different_digest_is_left_out_of_the_catalog()
    {
        var feed = Samples.Feed(1, Samples.Product("r4n.test", Samples.Release("1.0.0"),
            Samples.Release("1.0.0", files: new Dictionary<string, byte[]> { ["Test.vst3/Contents/x86_64-win/Test.vst3"] = [1, 2, 3] })));
        var problems = CatalogValidator.Sanitize(feed);
        Assert.Single(feed.Products[0].Releases);
        Assert.Contains(problems, x => x.Contains("listed twice"));
    }

    [Fact]
    public void Not_installed_with_only_a_beta_published_says_so()
    {
        var p = Samples.Product("r4n.test", Samples.Release("1.0.0-beta.1", channel: "beta"));
        var r = ReleaseResolver.Resolve(p, Detection.None("r4n.test"), false, Launcher, 26100);
        Assert.Equal(ResolutionState.Unavailable, r.State);
        Assert.Contains("beta", r.Reason);
        Assert.Equal(ResolutionState.Available, ReleaseResolver.Resolve(p, Detection.None("r4n.test"), true, Launcher, 26100).State);
    }
}

public class ContentIdentityTests
{
    private static ManagedFile F(string path, string sha, long size) => new() { Root = "vst3", Path = path, Sha256 = sha, Size = size };

    [Fact]
    public void Order_and_separator_independent()
    {
        var a = ContentIdentity.Compute([F("A.vst3/x", new string('1', 64), 1), F("A.vst3/y", new string('2', 64), 2)]);
        var b = ContentIdentity.Compute([F("A.vst3\\y", new string('2', 64), 2), F("A.vst3/x", new string('1', 64), 1)]);
        Assert.Equal(a, b);
        Assert.StartsWith("r4n-content-v1:", a);
    }

    [Fact]
    public void Any_change_of_path_size_or_digest_changes_it()
    {
        var baseId = ContentIdentity.Compute([F("A.vst3/x", new string('1', 64), 1)]);
        Assert.NotEqual(baseId, ContentIdentity.Compute([F("A.vst3/z", new string('1', 64), 1)]));
        Assert.NotEqual(baseId, ContentIdentity.Compute([F("A.vst3/x", new string('1', 64), 2)]));
        Assert.NotEqual(baseId, ContentIdentity.Compute([F("A.vst3/x", new string('3', 64), 1)]));
    }

    [Fact]
    public void Case_collision_is_refused() =>
        Assert.Throws<InvalidDataException>(() => ContentIdentity.Compute([F("A.vst3/x", new string('1', 64), 1), F("A.vst3/X", new string('1', 64), 1)]));
}
