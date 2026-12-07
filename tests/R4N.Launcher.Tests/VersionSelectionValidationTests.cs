using R4N.Launcher.Core.Catalog;
using R4N.Launcher.Core.Versioning;

namespace R4N.Launcher.Tests;

public class SemVersionTests
{
    [Theory]
    [InlineData("1.10.0", "1.9.9")]
    [InlineData("2.0.0", "1.99.99")]
    [InlineData("1.0.0", "1.0.0-rc.1")]
    [InlineData("1.0.0-rc.11", "1.0.0-rc.2")]
    [InlineData("1.0.0-beta.11", "1.0.0-beta.2")]
    [InlineData("1.0.0-beta", "1.0.0-alpha.beta")]
    [InlineData("1.0.0-alpha.1", "1.0.0-alpha")]
    [InlineData("1.0.0-alpha.beta", "1.0.0-alpha.1")]
    public void Orders_numerically_and_per_spec(string greater, string lesser)
    {
        Assert.True(SemVersion.Parse(greater) > SemVersion.Parse(lesser));
        Assert.True(SemVersion.Parse(lesser) < SemVersion.Parse(greater));
    }

    [Fact]
    public void Build_metadata_does_not_order() => Assert.Equal(SemVersion.Parse("1.0.0+a"), SemVersion.Parse("1.0.0+b"));

    [Theory]
    [InlineData("1.0")] [InlineData("01.0.0")] [InlineData("1.0.0-01")] [InlineData("v1.0.0")] [InlineData("")] [InlineData("1.0.0.0")]
    public void Rejects_non_semver(string s) => Assert.False(SemVersion.TryParse(s, out _));

    [Theory]
    [InlineData("1.0", "1.0.0")] [InlineData("v2.3.4", "2.3.4")] [InlineData("1.2.3.0", "1.2.3")] [InlineData("0.13.0", "0.13.0")]
    public void Loose_parse_for_registry_values(string s, string expected) => Assert.Equal(expected, SemVersion.ParseLoose(s)!.ToString());

    [Fact]
    public void Loose_parse_refuses_unrepresentable() => Assert.Null(SemVersion.ParseLoose("1.2.3.4"));
}

public class ReleaseSelectorTests
{
    private static readonly SemVersion Launcher = SemVersion.Parse("1.0.0");

    [Fact]
    public void Published_prereleases_count_and_update_only_when_greater()
    {
        var p = Samples.Product("r4n.test", Samples.Release("1.9.9"), Samples.Release("1.10.0"), Samples.Release("2.0.0-beta.1", channel: "beta"));
        var s = ReleaseSelector.Select(p, SemVersion.Parse("1.9.9"), Launcher, 19045);
        Assert.Equal("2.0.0-beta.1", s.Latest!.Version);
        Assert.Equal("2.0.0-beta.1", s.Update!.Version);
        Assert.Empty(s.Rollbacks);
        var same = ReleaseSelector.Select(p, SemVersion.Parse("2.0.0-beta.1"), Launcher, 19045);
        Assert.Null(same.Update);
        Assert.Equal(["1.10.0", "1.9.9"], same.Rollbacks.Select(r => r.Version));
    }

    [Fact]
    public void A_github_prerelease_flag_adds_no_suffix_and_hides_nothing()
    {
        var p = Samples.Product("r4n.test", Samples.Release("1.0.0"), Samples.Release("1.1.0", channel: "beta"));
        var s = ReleaseSelector.Select(p, SemVersion.Parse("1.0.0"), Launcher, 19045);
        Assert.Equal("1.1.0", s.Update!.Version);
        Assert.Equal("1.1.0", s.Latest!.Version);
    }

    [Fact]
    public void Newer_release_needing_a_newer_launcher_is_reported_not_offered()
    {
        var p = Samples.Product("r4n.test", Samples.Release("1.0.0"), Samples.Release("2.0.0", minLauncher: "3.0.0"));
        var s = ReleaseSelector.Select(p, SemVersion.Parse("1.0.0"), Launcher, 19045);
        Assert.Null(s.Update);
        Assert.Equal("2.0.0", s.Latest!.Version);
        Assert.Equal("1.0.0", s.Installable!.Version);
        Assert.Single(s.NeedsAction);
        Assert.Contains("3.0.0", s.NeedsAction[0].Reason);
    }

    [Fact]
    public void Old_maintenance_release_published_later_does_not_become_the_update()
    {
        var newer = Samples.Release("2.0.0"); newer.PublishedUtc = DateTimeOffset.UtcNow.AddDays(-10);
        var maint = Samples.Release("1.5.1"); maint.PublishedUtc = DateTimeOffset.UtcNow;
        var s = ReleaseSelector.Select(Samples.Product("r4n.test", maint, newer), SemVersion.Parse("1.5.0"), Launcher, 19045);
        Assert.Equal("2.0.0", s.Update!.Version);
    }
}

public class CatalogValidatorTests
{
    [Theory]
    [InlineData("Test.vst3/../evil.dll")]
    [InlineData("Test.vst3/Contents/../../x")]
    [InlineData("/Test.vst3/x")]
    [InlineData("Test.vst3\\Contents\\x")]
    [InlineData("C:/Windows/x")]
    [InlineData("Test.vst3/Contents/x:ads")]
    [InlineData("Test.vst3/CON")]
    [InlineData("Test.vst3/nul.txt")]
    [InlineData("Other.vst3/x")]
    [InlineData("Test.vst3/x.")]
    [InlineData("Test.vst3")]
    public void Unsafe_paths_rejected(string path) => Assert.False(CatalogValidator.IsSafeBundlePath(path, "Test.vst3"));

    [Fact]
    public void Normal_paths_accepted() => Assert.True(CatalogValidator.IsSafeBundlePath("Test.vst3/Contents/Resources/moduleinfo.json", "Test.vst3"));

    [Theory]
    [InlineData("https://github.com/R4N-WAV/x/releases/download/v1/a.exe", true)]
    [InlineData("https://raw.githubusercontent.com/R4N-WAV/x/abc/a.jpg", true)]
    [InlineData("http://github.com/a", false)]
    [InlineData("https://github.com.evil.com/a", false)]
    [InlineData("https://evil.com/a", false)]
    [InlineData("https://user:pw@github.com/a", false)]
    [InlineData("https://github.com:8443/a", false)]
    [InlineData("file:///C:/a.exe", false)]
    public void Url_allowlist(string url, bool ok) => Assert.Equal(ok, CatalogValidator.IsAllowedUrl(url));

    [Fact]
    public void Invalid_releases_are_dropped_and_reported()
    {
        var bad = Samples.Release("1.1.0");
        bad.Files.Add(new ManagedFile { Root = "vst3", Path = "Test.vst3/../../Windows/evil.dll", Sha256 = new string('c', 64), Size = 1 });
        var unknownFamily = Samples.Release("1.2.0", family: "msi");
        var dup = Samples.Release("1.0.0");
        var feed = Samples.Feed(1, Samples.Product("r4n.test", Samples.Release("1.0.0"), bad, unknownFamily, dup));
        var problems = CatalogValidator.Sanitize(feed);
        Assert.Equal(["1.0.0"], feed.Products[0].Releases.Select(r => r.Version));
        Assert.Equal(3, problems.Count);
    }

    [Fact]
    public void Installer_must_come_from_github_releases()
    {
        var r = Samples.Release("1.0.0");
        r.Installer.Url = "https://objects.githubusercontent.com/whatever/a.exe";
        var feed = Samples.Feed(1, Samples.Product("r4n.test", r));
        CatalogValidator.Sanitize(feed);
        Assert.Empty(feed.Products);
    }

    [Fact]
    public void Newer_schema_is_refused() => Assert.Throws<InvalidDataException>(() => CatalogValidator.Sanitize(new CatalogFeed { Schema = 2 }));
}
