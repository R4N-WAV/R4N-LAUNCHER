using R4N.Launcher.Core.Install;
using R4N.Launcher.Core.Versioning;

namespace R4N.Launcher.Core.Catalog;

/// <summary>What the launcher says and offers for one installation. Every surface (grid card, plug-in page,
/// filter counts, Install/Update multiple, the worker's preflight) reads the same immutable result.</summary>
public enum ResolutionState
{
    /// <summary>Not installed; a compatible verified package exists.</summary>
    Available,
    /// <summary>Not installed; nothing this PC can install (needs a newer launcher/Windows, or no release).</summary>
    Unavailable,
    /// <summary>Installed version equals the newest release offered to this PC.</summary>
    Current,
    /// <summary>A newer, compatible release whose installed payload differs from what is installed.</summary>
    UpdateAvailable,
    /// <summary>A newer release exists, but it installs the same plug-in payload (repack, renumbered build).</summary>
    NoPluginChanges,
    /// <summary>A newer release exists, but nothing shows that it changes the legacy build that is installed.</summary>
    UpdateUnverified,
    /// <summary>The installed version is newer than every release offered to this PC (a beta, or a local build).</summary>
    InstalledNewer,
    /// <summary>Installed, but the version cannot be identified.</summary>
    VersionUnknown,
    /// <summary>Found without its installer record: shown, not changed.</summary>
    NotManaged,
}

public sealed record Resolution(
    string ProductId,
    ResolutionState State,
    SemVersion? Installed,
    CatalogRelease? InstalledBuild,
    CatalogRelease? LatestOffered,
    CatalogRelease? LatestPublished,
    CatalogRelease? Target,
    string Reason,
    IReadOnlyList<CatalogRelease> Eligible,
    IReadOnlyList<CatalogRelease> Rollbacks,
    IReadOnlyList<Unsupported> NeedsAction)
{
    public bool CanUpdate => State == ResolutionState.UpdateAvailable && Target is not null;
    public bool CanInstall => State == ResolutionState.Available && Target is not null;

    public static Resolution Empty(string id) =>
        new(id, ResolutionState.Unavailable, null, null, null, null, null, "", [], [], []);

    /// <summary>"Latest 1.0.0", or with a newer release this PC is not offered: "Latest stable 1.0.0 · 1.1.0 beta published".</summary>
    public string AvailableText
    {
        get
        {
            if (LatestOffered is { } l)
            {
                var head = $"Latest {(l.IsBeta ? "beta " : "")}{l.Version}";
                if (LatestPublished is { } p && p.SemVer > l.SemVer)
                    head = $"Latest {(l.IsBeta ? "" : "stable ")}{l.Version} · {p.Version}{(p.IsBeta ? " beta" : "")} published";
                return head;
            }
            if (NeedsAction.Count > 0) return $"{NeedsAction[0].Release.Version} needs a newer launcher or Windows";
            return LatestPublished is { } q ? $"{q.Version}{(q.IsBeta ? " beta" : "")} published (not offered)" : "No published release";
        }
    }

    public string StatusText => State switch
    {
        ResolutionState.Current => "Up to date",
        ResolutionState.UpdateAvailable => $"Update available: {Target!.Version}",
        ResolutionState.NoPluginChanges => $"No plug-in changes in {Target?.Version}",
        ResolutionState.UpdateUnverified => "Update unverified",
        ResolutionState.InstalledNewer => InstalledBuild?.IsBeta == true ? "Beta build installed (newer than stable)" : "Installed version is newer",
        ResolutionState.VersionUnknown => "Version unknown",
        ResolutionState.NotManaged => "Not managed by the launcher",
        ResolutionState.Unavailable => Installed is null ? "Not available for this PC" : "",
        _ => "",
    };

    public bool StatusNeedsAttention => State is ResolutionState.UpdateAvailable or ResolutionState.VersionUnknown or ResolutionState.NotManaged;
}

/// <summary>The one decision procedure (Data Pack §2). Inputs: what is installed (with evidence), the verified
/// catalog and the channel/compatibility settings. A locally detected version never becomes a published fact; an
/// older release is never an update; a newer release counts as an update only when its payload verifiably differs
/// from the installed build.</summary>
public static class ReleaseResolver
{
    public static Resolution Resolve(CatalogProduct product, Detection d, bool includeBeta, SemVersion launcherVersion, int windowsBuild)
    {
        var installed = d.IsInstalled ? d.Version : null;
        var sel = ReleaseSelector.Select(product, installed, includeBeta, launcherVersion, windowsBuild);
        var published = product.Releases.OrderByDescending(r => r.SemVer).FirstOrDefault();
        var latest = sel.Latest;
        Resolution R(ResolutionState s, CatalogRelease? target, string reason) =>
            new(product.ProductId, s, installed, d.Build, latest, published, target, reason, sel.Eligible, sel.Rollbacks, sel.NeedsAction);

        if (!d.IsInstalled)
            return latest is not null
                ? R(ResolutionState.Available, latest, $"{product.DisplayName} {latest.Version} can be installed.")
                : R(ResolutionState.Unavailable, null, sel.NeedsAction.Count > 0
                    ? $"{product.DisplayName} {sel.NeedsAction[0].Release.Version} {sel.NeedsAction[0].Reason}."
                    : published is not null ? $"{product.DisplayName} {published.Version} is a {published.Channel} release; turn on beta versions in Settings to see it." : "No release is published.");
        if (!d.Manageable)
            return R(ResolutionState.NotManaged, latest, "This copy was not installed by its installer. The launcher shows it but does not change it.");
        if (installed is null)
            return R(ResolutionState.VersionUnknown, latest, "The installed files match no published build and the installer record has no usable version.");

        var newer = sel.Eligible.Where(r => r.SemVer > installed).ToList();
        if (newer.Count == 0)
        {
            if (latest is null)
                return R(ResolutionState.Current, null, "No release newer than the installed version is offered to this PC.");
            if (latest.SemVer == installed)
                return R(ResolutionState.Current, null, $"{installed} is the newest release offered to this PC.");
            // installed is ahead of everything offered: never a downgrade offer
            var why = d.Build is { } b
                ? b.IsBeta && !includeBeta
                    ? $"{installed} is a published beta release. The newest stable release is {latest.Version}; turn on beta versions in Settings to follow beta releases."
                    : $"{installed} is a published release that is newer than the newest release offered to this PC ({latest.Version})."
                : $"{installed} is newer than every published release ({latest.Version}). It was not installed from a release the catalog lists.";
            return R(ResolutionState.InstalledNewer, null, why);
        }

        var target = newer[0];   // the highest eligible; a newer one that needs action never hides it
        if (d.Build is { } build)
        {
            return Equivalent(target, build.Version) || target.ContentId == build.ContentId
                ? R(ResolutionState.NoPluginChanges, target, $"{target.Version} installs the same plug-in files as the installed {build.Version}. Nothing to update.")
                : R(ResolutionState.UpdateAvailable, target, $"{target.Version} changes the installed files of {build.Version}.");
        }

        // a legacy build the catalog does not list (installed before numbered releases): only the publisher's
        // reviewed equivalence, or a later release that differs from the first published one, says anything
        var iv = installed.ToString();
        var declared = product.Releases.Where(r => r.SemVer > installed && Equivalent(r, iv)).OrderBy(r => r.SemVer).ToList();
        if (declared.Count > 0)
        {
            var baseRel = declared[^1];
            return target.ContentId == baseRel.ContentId || Equivalent(target, iv)
                ? R(ResolutionState.NoPluginChanges, target, $"{target.Version} is the same plug-in as the installed {iv}: {baseRel.EquivalenceBasis ?? "declared by the publisher"}.")
                : R(ResolutionState.UpdateAvailable, target, $"{target.Version} changes the plug-in since {baseRel.Version}, which the publisher declared equal to {iv}.");
        }
        var first = product.Releases.Where(r => r.SemVer > installed).OrderBy(r => r.SemVer).First();
        if (first != target && first.ContentId != target.ContentId)
            return R(ResolutionState.UpdateAvailable, target, $"{target.Version} changes the plug-in files since {first.Version}, the first release after {iv}.");
        return R(ResolutionState.UpdateUnverified, target,
            $"{target.Version} is the first numbered release after the installed {iv}, and the publisher has not stated whether it changes the plug-in. It is not offered as an update; you can still install it from this page.");
    }

    private static bool Equivalent(CatalogRelease r, string version) =>
        r.EquivalentTo?.Any(v => SemVersion.ParseLoose(v) is { } x && x.ToString() == SemVersion.ParseLoose(version)?.ToString()) == true;
}
