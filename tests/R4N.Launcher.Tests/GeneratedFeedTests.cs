using System.Text.Json;
using R4N.Launcher.Core.Catalog;
using R4N.Launcher.Core.Install;
using R4N.Launcher.Core.Platform;
using R4N.Launcher.Core.Versioning;

namespace R4N.Launcher.Tests;

/// <summary>Runs in the catalog workflow against the feed it has just generated (R4N_GENERATED_FEED), before
/// anything is signed: every product, every published build installed, a legacy build, nothing installed,
/// whatever their publication channel. Locally (no variable) it checks the committed real catalogs instead.</summary>
public class GeneratedFeedTests
{
    public static TheoryData<string> Feeds()
    {
        var d = new TheoryData<string>();
        if (Environment.GetEnvironmentVariable("R4N_GENERATED_FEED") is { Length: > 0 } f) d.Add(f);
        else
        {
            d.Add(Path.Combine(AppContext.BaseDirectory, "data", "catalog-real-1.json"));
            d.Add(Path.Combine(AppContext.BaseDirectory, "data", "catalog-real-2.json"));
            d.Add(Path.Combine(AppContext.BaseDirectory, "data", "catalog-real-3.json"));   // live on 2026-12-07 (no Cry 1.6.0)
            d.Add(Path.Combine(AppContext.BaseDirectory, "data", "catalog-real-4.json"));   // live on 2026-12-15 (sequence 17)
            d.Add(Path.Combine(AppContext.BaseDirectory, "data", "catalog-real-5.json"));   // live on 2026-12-16 (sequence 18)
            d.Add(Path.Combine(AppContext.BaseDirectory, "data", "catalog-real-6.json"));   // live on 2026-12-22 (sequence 23)
            d.Add(Path.Combine(AppContext.BaseDirectory, "data", "catalog-real-7.json"));   // live on 2026-12-23 (sequence 26)
            d.Add(Path.Combine(AppContext.BaseDirectory, "data", "catalog-real-8.json"));   // live on 2026-12-24 (sequence 29)
            d.Add(Path.Combine(AppContext.BaseDirectory, "data", "catalog-real-9.json"));   // live on 2026-12-24 (sequence 31)
            d.Add(Path.Combine(AppContext.BaseDirectory, "data", "catalog-real-10.json"));   // live on 2026-12-25 (sequence 33)
        }
        return d;
    }

    private static CatalogFeed Load(string path)
    {
        var bytes = File.ReadAllBytes(path);
        using var doc = JsonDocument.Parse(bytes);
        if (doc.RootElement.TryGetProperty("payload", out var payload))   // an envelope: the feed is inside
            bytes = Convert.FromBase64String(payload.GetString()!);
        return JsonSerializer.Deserialize<CatalogFeed>(bytes, CatalogFeed.Json)!;
    }

    [Theory]
    [MemberData(nameof(Feeds))]
    public void Every_product_resolves_consistently(string path)
    {
        var feed = Load(path);
        Assert.Empty(CatalogValidator.Sanitize(feed));
        ReviewedFacts.Embedded.Apply(feed);
        Assert.NotEmpty(feed.Products);
        var launcher = SemVersion.Parse("1.1.0");
        foreach (var p in feed.Products)
        {
            foreach (var r in p.Releases) Assert.StartsWith(ContentIdentity.Scheme + ":", r.ContentId);
            // a published page (catalog 1.2) is valid, complete and describes a listed release; its media are https
            if (p.Presentation is { } page)
            {
                Assert.Null(PresentationValidator.Check(page, p));
                Assert.True(page.Assets.Values.All(a => a.IsRemote), $"{p.ProductId}: page media must be published URLs");
            }
            {
                var none = ReleaseResolver.Resolve(p, Detection.None(p.ProductId), launcher, 26100);
                Assert.True(none.State is ResolutionState.Available or ResolutionState.Unavailable, $"{p.ProductId}: {none.State}");
                Assert.Equal(p.Releases.Max(r => r.SemVer)!.ToString(), none.Latest!.Version);

                foreach (var installed in p.Releases.Select(r => r.Version).Append("0.0.1"))
                {
                    var res = ReleaseResolver.Resolve(p, Installed(p, installed), launcher, 26100);
                    var v = SemVersion.Parse(installed);
                    Assert.True(res.Target is null || res.Target.SemVer > v, $"{p.ProductId} {installed}: target {res.Target?.Version} is not newer");
                    Assert.Equal(none.Latest.Version, res.Latest!.Version);
                    Assert.False(string.IsNullOrWhiteSpace(res.Reason), $"{p.ProductId} {installed}: no reason");
                    if (p.Releases.Any(r => r.SemVer == v))
                        Assert.True(res.State is ResolutionState.Current or ResolutionState.InstalledNewer or ResolutionState.UpdateAvailable or ResolutionState.NoPluginChanges,
                            $"{p.ProductId} {installed}: {res.State}");
                }
            }
        }
    }

    /// <summary>The owner's case on whatever catalog is being checked: with Cry 1.5.0 installed (a build no catalog
    /// lists), Latest is the highest published Cry, pre-release or not, and it is an Update when it is newer.</summary>
    [Theory]
    [MemberData(nameof(Feeds))]
    public void Cry_150_installed_sees_the_highest_published_cry(string path)
    {
        var feed = Load(path);
        CatalogValidator.Sanitize(feed);
        ReviewedFacts.Embedded.Apply(feed);
        if (feed.Products.FirstOrDefault(p => p.ProductId == "r4n.cry") is not { } cry) return;
        var highest = cry.Releases.Max(r => r.SemVer)!;
        var res = ReleaseResolver.Resolve(cry, Installed(cry, "1.5.0"), SemVersion.Parse("1.2.0"), 26100);
        Assert.Equal("Latest " + highest, res.LatestText);
        Assert.Equal(highest > SemVersion.Parse("1.5.0"), res.CanUpdate);
    }

    private static Detection Installed(CatalogProduct p, string version)
    {
        var rec = new UninstallEntry(p.Releases[0].Installer.UninstallKey, "HKLM", p.DisplayName, version, @"C:\VST3\", "u.exe", null, "R4N");
        var v = SemVersion.Parse(version);
        var build = p.Releases.FirstOrDefault(r => r.SemVer == v);
        return new Detection(p.ProductId, rec, v, build is null ? VersionEvidence.InstallerRecord : VersionEvidence.RecordAndFingerprint, build,
            @"C:\VST3\" + p.Releases[0].Bundle.Name, [], []);
    }
}
