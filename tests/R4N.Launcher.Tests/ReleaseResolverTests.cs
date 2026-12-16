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

    // the owner's screenshot (1.0.1): installed versions as Apps & Features showed them. Since 1.2.0 the
    // renumbered 1.0.0 releases of Atelier, IH1, Kural and X read as the versions they are (0.4.0, 0.6.0, 0.2.0,
    // 0.5.2), and Latest is the highest published version whatever its publication channel.
    [Theory]
    [InlineData("r4n.anbu", "1.0.0", true, ResolutionState.Current, "1.0.0")]
    [InlineData("r4n.atelier", "0.4.0", false, ResolutionState.Current, "0.4.0")]
    [InlineData("r4n.cry", "1.1.0", true, ResolutionState.Current, "1.1.0")]
    [InlineData("r4n.ih1", "0.6.0", false, ResolutionState.Current, "0.6.0")]
    [InlineData("r4n.isai", "0.13.0", false, ResolutionState.UpdateUnverified, "1.0.0")]
    [InlineData("r4n.kural", "0.2.0", false, ResolutionState.Current, "0.2.0")]
    [InlineData("r4n.neethi", "1.0.0", true, ResolutionState.Current, "1.0.0")]
    [InlineData("r4n.thudi", "1.0.0", true, ResolutionState.Current, "1.0.0")]
    [InlineData("r4n.x", "0.1.0", false, ResolutionState.UpdateAvailable, "0.5.2")]   // a newer published version is an update
    public void Screenshot_rows_reconcile_with_no_false_offer(string id, string installed, bool fingerprint, ResolutionState expected, string latest)
    {
        var p = RealFeed().Products.Single(x => x.ProductId == id);
        var r = ReleaseResolver.Resolve(p, Installed(p, installed, fingerprint), Launcher, 26100);
        Assert.Equal(expected, r.State);
        Assert.Equal("Latest " + latest, r.LatestText);
        Assert.Equal("Installed " + installed, r.InstalledText);
        Assert.Equal(expected == ResolutionState.UpdateAvailable, r.CanUpdate);
    }

    [Fact]
    public void No_channel_summary_anywhere()
    {
        var feed = RealFeed();
        foreach (var p in feed.Products)
            foreach (var installed in p.Releases.Select(r => r.Version).Append("0.0.1"))
            {
                var r = ReleaseResolver.Resolve(p, Installed(p, installed, p.Releases.Any(x => x.Version == installed)), Launcher, 26100);
                foreach (var text in new[] { r.LatestText, r.InstalledText, r.StatusText })
                {
                    Assert.DoesNotContain("stable", text);
                    Assert.DoesNotContain("beta", text);
                    Assert.DoesNotContain("published", text);
                }
            }
    }

    [Fact]
    public void Corrected_releases_keep_the_published_label_for_audit()
    {
        var feed = RealFeed();
        foreach (var (id, v) in new[] { ("r4n.ih1", "0.6.0"), ("r4n.atelier", "0.4.0"), ("r4n.kural", "0.2.0"), ("r4n.x", "0.5.2") })
        {
            var r = feed.Products.Single(x => x.ProductId == id).Releases.Single();
            Assert.Equal(v, r.Version);
            Assert.Equal("1.0.0", r.PublishedVersion);
            Assert.False(string.IsNullOrWhiteSpace(r.CorrectionBasis));
            Assert.Null(r.EquivalentTo);
        }
        // genuine 1.0.0 releases are kept exactly
        foreach (var id in new[] { "r4n.anbu", "r4n.thudi", "r4n.neethi", "r4n.isai" })
        {
            var r = feed.Products.Single(x => x.ProductId == id).Releases.Single();
            Assert.Equal("1.0.0", r.Version);
            Assert.Null(r.PublishedVersion);
        }
        Assert.Equal(["1.1.0", "1.0.0"], feed.Products.Single(x => x.ProductId == "r4n.cry").Releases.Select(r => r.Version));
        Assert.NotNull(feed.Products.Single(x => x.ProductId == "r4n.isai").Releases[0].VersionReview);
        // a corrected version is no longer listed as history
        Assert.DoesNotContain(feed.Products.Single(x => x.ProductId == "r4n.ih1").History!, h => h.Version == "0.6.0");
    }

    [Fact]
    public void Applying_the_corrections_twice_changes_nothing()
    {
        var feed = RealFeed();
        var before = System.Text.Json.JsonSerializer.Serialize(feed, CatalogFeed.Json);
        ReviewedFacts.Embedded.Apply(feed);
        Assert.Equal(before, System.Text.Json.JsonSerializer.Serialize(feed, CatalogFeed.Json));
    }

    [Fact]
    public void A_record_carrying_the_published_label_names_the_corrected_build()
    {
        var p = RealFeed().Products.Single(x => x.ProductId == "r4n.ih1");
        var reg = new FakeRegistry();
        reg.Entries[p.Releases[0].Installer.UninstallKey] = (new UninstallEntry(p.Releases[0].Installer.UninstallKey, "HKLM", "IH1", "1.0.0", @"C:\nowhere\", "u.exe", null, "R4N"));
        using var t = new TempDir();
        var d = new Detector(reg, new FakeLocations(t.Sub("sys"), t.Sub("user"))).Detect(p);
        Assert.Equal("0.6.0", d.Version!.ToString());
        Assert.Contains(d.Notes, n => n.Contains("published under"));
    }

    [Fact]
    public void Only_160_published_and_150_installed_is_still_an_update()
    {
        var p = Samples.Product("r4n.cry", Samples.Release("1.6.0", channel: "beta"));
        var r = ReleaseResolver.Resolve(p, Det(p, "1.5.0", false), Launcher, 26100);
        Assert.Equal(ResolutionState.UpdateAvailable, r.State);
        Assert.Equal("Update to 1.6.0", r.StatusText);
    }

    [Fact]
    public void Incident_replay_cry_150_installed_160_published_as_prerelease()
    {
        // installed 1.5.0 from a build the catalog does not list; published 1.0.0 stable, 1.1.0 and 1.6.0 flagged pre-release
        var p = Samples.Product("r4n.cry", Samples.Release("1.0.0"), Samples.Release("1.1.0", channel: "beta"), Samples.Release("1.6.0", channel: "beta"));
        var r = ReleaseResolver.Resolve(p, Det(p, "1.5.0", false), Launcher, 26100);
        Assert.Equal("Installed 1.5.0", r.InstalledText);
        Assert.Equal("Latest 1.6.0", r.LatestText);
        Assert.Equal(ResolutionState.UpdateAvailable, r.State);
        Assert.True(r.CanUpdate);
        Assert.Equal("1.6.0", r.Target!.Version);
        // before 1.6.0 is published, 1.5.0 is ahead of Latest and nothing is downgraded
        var before = Samples.Product("r4n.cry", Samples.Release("1.0.0"), Samples.Release("1.1.0", channel: "beta"));
        var b = ReleaseResolver.Resolve(before, Det(before, "1.5.0", false), Launcher, 26100);
        Assert.Equal(ResolutionState.InstalledNewer, b.State);
        Assert.Equal("Latest 1.1.0", b.LatestText);
        Assert.Null(b.Target);
    }

    [Theory]
    [InlineData("1.6.0", "1.7.0-beta.1", "1.7.0-beta.1")]   // a published pre-release of a higher version outranks
    [InlineData("1.6.0-beta.2", "1.6.0", "1.6.0")]          // the release outranks its pre-releases
    [InlineData("1.6.0-beta.2", "1.6.0-beta.10", "1.6.0-beta.10")] // numeric identifiers compare numerically
    public void Prerelease_precedence(string a, string b, string latest)
    {
        var p = Samples.Product("r4n.test", Samples.Release(a, channel: a.Contains('-') ? "beta" : "stable"), Samples.Release(b, channel: b.Contains('-') ? "beta" : "stable"));
        Assert.Equal("Latest " + latest, ReleaseResolver.Resolve(p, Detection.None("r4n.test"), Launcher, 26100).LatestText);
        var r = ReleaseResolver.Resolve(p, Det(p, a, true), Launcher, 26100);
        Assert.Equal(ResolutionState.UpdateAvailable, r.State);
        Assert.Equal(latest, r.Target!.Version);
    }

    [Fact]
    public void Latest_that_needs_a_newer_launcher_is_shown_with_the_reason_and_no_update()
    {
        var p = Samples.Product("r4n.test", Samples.Release("1.0.0"), Samples.Release("2.0.0", minLauncher: "9.0.0"));
        var r = ReleaseResolver.Resolve(p, Det(p, "1.0.0", true), Launcher, 26100);
        Assert.Equal("Latest 2.0.0", r.LatestText);
        Assert.Equal(ResolutionState.LatestNotInstallable, r.State);
        Assert.False(r.CanUpdate);
        Assert.Contains("needs 4 Audio Launcher 9.0.0", r.StatusText);
    }

    [Fact]
    public void A_release_under_review_is_never_an_automatic_update()
    {
        var a = Samples.Release("1.0.0"); a.VersionReview = "conflicting evidence.";
        var p = Samples.Product("r4n.test", a);
        var r = ReleaseResolver.Resolve(p, Det(p, "0.13.0", false), Launcher, 26100);
        Assert.Equal(ResolutionState.UpdateUnverified, r.State);
        Assert.False(r.CanUpdate);
        Assert.Equal(ResolutionState.Available, ReleaseResolver.Resolve(p, Detection.None("r4n.test"), Launcher, 26100).State);
    }

    [Fact]
    public void Reviewed_facts_apply_to_the_exact_build_only()
    {
        var feed = RealFeed();
        var ih1 = feed.Products.Single(x => x.ProductId == "r4n.ih1");
        Assert.NotEmpty(ih1.Releases[0].Notes!);
        Assert.Contains(ih1.History!, h => h.Version == "0.2.1");
        Assert.NotNull(feed.Products.Single(x => x.ProductId == "r4n.isai").Delivery);

        // a rebuild of 1.0.0 with another buildId inherits nothing, its version included
        var rebuilt = Samples.Product("r4n.ih1", Samples.Release("1.0.0"));
        var f2 = new CatalogFeed { Schema = 1, Products = [rebuilt] };
        ReviewedFacts.Embedded.Apply(f2);
        Assert.Null(rebuilt.Releases[0].EquivalentTo);
        Assert.Null(rebuilt.Releases[0].Notes);
        Assert.Equal("1.0.0", rebuilt.Releases[0].Version);
        Assert.Null(rebuilt.Releases[0].PublishedVersion);
    }

    [Fact]
    public void Sequence_1_catalog_resolves_the_same_way()
    {
        var p = RealFeed("catalog-real-1.json").Products.Single(x => x.ProductId == "r4n.cry");
        Assert.Equal(ResolutionState.Current, ReleaseResolver.Resolve(p, Installed(p, "1.1.0", true), Launcher, 26100).State);
    }

    // ---- Data Pack §2 fixtures ----

    private static Detection Det(CatalogProduct p, string v, bool fp) => Installed(p, v, fp);

    [Fact]
    public void Changed_newer_release_is_an_update()
    {
        var p = Samples.Product("r4n.test", Samples.Release("1.0.0"), Samples.Release("1.1.0"));
        var r = ReleaseResolver.Resolve(p, Det(p, "1.0.0", true), Launcher, 26100);
        Assert.Equal(ResolutionState.UpdateAvailable, r.State);
        Assert.Equal("Update to 1.1.0", r.StatusText);
    }

    [Fact]
    public void Numeric_ordering_110_over_19()
    {
        var p = Samples.Product("r4n.test", Samples.Release("1.9.0"), Samples.Release("1.10.0"));
        var r = ReleaseResolver.Resolve(p, Det(p, "1.9.0", true), Launcher, 26100);
        Assert.Equal("1.10.0", r.Target!.Version);
        Assert.Equal(ResolutionState.Current, ReleaseResolver.Resolve(p, Det(p, "1.10.0", true), Launcher, 26100).State);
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
        var r = ReleaseResolver.Resolve(p, Det(p, "1.0.0", true), Launcher, 26100);
        Assert.Equal(ResolutionState.NoPluginChanges, r.State);
        Assert.False(r.CanUpdate);
    }

    [Fact]
    public void Older_release_is_never_an_update()
    {
        var p = Samples.Product("r4n.test", Samples.Release("1.0.0"), Samples.Release("2.0.0"));
        var r = ReleaseResolver.Resolve(p, Det(p, "2.0.0", true), Launcher, 26100);
        Assert.Equal(ResolutionState.Current, r.State);
        Assert.Null(r.Target);
    }

    [Fact]
    public void Local_build_newer_than_every_release_is_not_published_fact()
    {
        var p = Samples.Product("r4n.test", Samples.Release("1.0.0"));
        var r = ReleaseResolver.Resolve(p, Det(p, "3.0.0", false), Launcher, 26100);
        Assert.Equal(ResolutionState.InstalledNewer, r.State);
        Assert.Equal("Latest 1.0.0", r.LatestText);
        Assert.Equal("Installed is ahead of Latest", r.StatusText);
        Assert.Contains("not installed from a release", r.Reason);
    }

    [Fact]
    public void Legacy_build_with_a_later_changed_release_is_an_update()
    {
        var p = Samples.Product("r4n.test", Samples.Release("1.0.0"), Samples.Release("1.1.0"));
        var r = ReleaseResolver.Resolve(p, Det(p, "0.5.0", false), Launcher, 26100);
        Assert.Equal(ResolutionState.UpdateAvailable, r.State);
        Assert.Equal("1.1.0", r.Target!.Version);
    }

    [Fact]
    public void Declared_equivalence_followed_by_a_change_is_an_update()
    {
        var a = Samples.Release("1.0.0"); a.EquivalentTo = ["0.6.0"];
        var p = Samples.Product("r4n.test", a, Samples.Release("1.1.0"));
        var r = ReleaseResolver.Resolve(p, Det(p, "0.6.0", false), Launcher, 26100);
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
    public void Not_installed_with_only_a_prerelease_published_can_install_it()
    {
        var p = Samples.Product("r4n.test", Samples.Release("1.0.0-beta.1", channel: "beta"));
        var r = ReleaseResolver.Resolve(p, Detection.None("r4n.test"), Launcher, 26100);
        Assert.Equal(ResolutionState.Available, r.State);
        Assert.Equal("Latest 1.0.0-beta.1", r.LatestText);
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
