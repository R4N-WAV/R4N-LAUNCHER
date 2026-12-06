using R4N.Launcher.Core.Versioning;

namespace R4N.Launcher.Core.Catalog;

public sealed record Unsupported(CatalogRelease Release, string Reason);

public sealed record Selection(
    IReadOnlyList<CatalogRelease> Eligible,
    CatalogRelease? Latest,
    CatalogRelease? Update,
    IReadOnlyList<CatalogRelease> Rollbacks,
    IReadOnlyList<Unsupported> NeedsAction);

/// <summary>Which releases of a product this machine may install, and whether one is an update.
/// Versions are compared numerically (semver), never by date or GitHub's "latest" flag.</summary>
public static class ReleaseSelector
{
    public static Selection Select(CatalogProduct product, SemVersion? installed, bool includeBeta, SemVersion launcherVersion, int windowsBuild)
    {
        var eligible = new List<CatalogRelease>();
        var needs = new List<Unsupported>();
        foreach (var r in product.Releases.OrderByDescending(r => r.SemVer))
        {
            if (r.IsBeta && !includeBeta) continue;
            if (SemVersion.Parse(r.MinLauncherVersion) > launcherVersion)
            {
                needs.Add(new Unsupported(r, $"needs R4N Launcher {r.MinLauncherVersion} or newer"));
                continue;
            }
            if (r.MinWindowsBuild > 0 && windowsBuild > 0 && windowsBuild < r.MinWindowsBuild)
            {
                needs.Add(new Unsupported(r, $"needs Windows build {r.MinWindowsBuild} or newer"));
                continue;
            }
            eligible.Add(r);
        }
        var latest = eligible.FirstOrDefault();
        var update = installed is not null && latest is not null && latest.SemVer > installed ? latest : null;
        var rollbacks = installed is null ? [] : eligible.Where(r => r.SemVer < installed).ToList();
        // only report an unsupported release when it is newer than what can be installed (actionable)
        var actionable = needs.Where(n => latest is null || n.Release.SemVer > latest.SemVer).ToList();
        return new Selection(eligible, latest, update, rollbacks, actionable);
    }
}
