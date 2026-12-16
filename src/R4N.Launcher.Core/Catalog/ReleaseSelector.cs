using R4N.Launcher.Core.Versioning;

namespace R4N.Launcher.Core.Catalog;

public sealed record Unsupported(CatalogRelease Release, string Reason);

/// <param name="Latest">The highest published version of the product, whatever its publication channel and
/// whether or not this PC can install it. This is the one "Latest" every surface shows.</param>
/// <param name="Installable">The highest release this PC can install (launcher and Windows requirements met).</param>
/// <param name="Eligible">Every release this PC can install, newest first.</param>
public sealed record Selection(
    IReadOnlyList<CatalogRelease> Eligible,
    CatalogRelease? Latest,
    CatalogRelease? Installable,
    CatalogRelease? Update,
    IReadOnlyList<CatalogRelease> Rollbacks,
    IReadOnlyList<Unsupported> NeedsAction);

/// <summary>Which releases of a product this machine may install, and whether one is an update.
/// Versions are compared by semantic-version precedence (https://semver.org), never by date, tag or GitHub's
/// "latest" flag. Published pre-releases take part like any other published release: a release flagged as a
/// GitHub pre-release without a version suffix is still the plain version it is labelled with (1.6.0), and a
/// version with a suffix (1.7.0-beta.1) keeps it. There is no channel filter (launcher 1.2.0).</summary>
public static class ReleaseSelector
{
    public static Selection Select(CatalogProduct product, SemVersion? installed, SemVersion launcherVersion, int windowsBuild)
    {
        var eligible = new List<CatalogRelease>();
        var needs = new List<Unsupported>();
        var ordered = product.Releases.OrderByDescending(r => r.SemVer).ToList();
        foreach (var r in ordered)
        {
            if (SemVersion.Parse(r.MinLauncherVersion) > launcherVersion)
            {
                needs.Add(new Unsupported(r, $"needs 4 Audio Launcher {r.MinLauncherVersion} or newer"));
                continue;
            }
            if (r.MinWindowsBuild > 0 && windowsBuild > 0 && windowsBuild < r.MinWindowsBuild)
            {
                needs.Add(new Unsupported(r, $"needs Windows build {r.MinWindowsBuild} or newer"));
                continue;
            }
            eligible.Add(r);
        }
        var latest = ordered.FirstOrDefault();
        var installable = eligible.FirstOrDefault();
        var update = installed is not null && installable is not null && installable.SemVer > installed ? installable : null;
        var rollbacks = installed is null ? [] : eligible.Where(r => r.SemVer < installed).ToList();
        // only report an unsupported release when it is newer than what can be installed (actionable)
        var actionable = needs.Where(n => installable is null || n.Release.SemVer > installable.SemVer).ToList();
        return new Selection(eligible, latest, installable, update, rollbacks, actionable);
    }
}
