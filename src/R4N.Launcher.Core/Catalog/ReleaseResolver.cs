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
    /// <summary>Installed version equals Latest.</summary>
    Current,
    /// <summary>Latest is newer, installable here, and its plug-in payload differs from what is installed.</summary>
    UpdateAvailable,
    /// <summary>Latest is newer but installs the same plug-in payload (repack, renumbered build): nothing to install.</summary>
    NoPluginChanges,
    /// <summary>Latest is newer, but nothing shows that it changes the legacy build that is installed, or the
    /// publisher's record for it is under review.</summary>
    UpdateUnverified,
    /// <summary>The installed version is newer than every published release (a local or unpublished build).</summary>
    InstalledNewer,
    /// <summary>Installed, but the version cannot be identified.</summary>
    VersionUnknown,
    /// <summary>Found without its installer record: shown, not changed.</summary>
    NotManaged,
    /// <summary>Latest is newer than the installed version, but this PC cannot install it (launcher or Windows too old).</summary>
    LatestNotInstallable,
}

/// <param name="Latest">The highest published version (any publication channel). Shown as "Latest" everywhere.</param>
/// <param name="Installable">The highest release this PC can install.</param>
public sealed record Resolution(
    string ProductId,
    ResolutionState State,
    SemVersion? Installed,
    CatalogRelease? InstalledBuild,
    CatalogRelease? Latest,
    CatalogRelease? Installable,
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

    /// <summary>"Installed 1.5.0" / "Not installed" / "Installed · version unknown". Display only.</summary>
    public string InstalledText => Installed is { } v ? $"Installed {v}" : State switch
    {
        ResolutionState.VersionUnknown => "Installed · version unknown",
        ResolutionState.NotManaged => "Installed · version unknown",
        _ => "Not installed",
    };

    /// <summary>"Latest 1.6.0", or "No published version". One fact, no channel summary.</summary>
    public string LatestText => Latest is { } l ? $"Latest {l.Version}" : "No published version";

    /// <summary>Kept for bindings written before 1.2.0: the same text as <see cref="LatestText"/>.</summary>
    public string AvailableText => LatestText;

    public string StatusText => State switch
    {
        ResolutionState.Current => "Up to date",
        ResolutionState.UpdateAvailable => $"Update to {Target!.Version}",
        ResolutionState.NoPluginChanges => $"No plug-in changes in {Target?.Version}",
        ResolutionState.UpdateUnverified => "Update needs review",
        ResolutionState.InstalledNewer => "Installed is ahead of Latest",
        ResolutionState.VersionUnknown => "Verify installation",
        ResolutionState.NotManaged => "Not managed by the launcher",
        ResolutionState.LatestNotInstallable => NeedsAction.Count > 0 ? $"{Latest?.Version} {NeedsAction[0].Reason}" : $"{Latest?.Version} can't be installed on this PC",
        ResolutionState.Unavailable => Installed is null ? (Latest is null ? "No published version" : "Not available for this PC") : "",
        _ => "",
    };

    public bool StatusNeedsAttention => State is ResolutionState.UpdateAvailable or ResolutionState.VersionUnknown or ResolutionState.NotManaged
        or ResolutionState.LatestNotInstallable;
}

/// <summary>The one decision procedure (Data Pack §3). Inputs: what is installed (with evidence) and the verified
/// catalog. A locally detected version never becomes a published fact; an older release is never an update; a
/// newer release counts as an update only when its payload verifiably differs from the installed build.</summary>
public static class ReleaseResolver
{
    public static Resolution Resolve(CatalogProduct product, Detection d, SemVersion launcherVersion, int windowsBuild)
    {
        var installed = d.IsInstalled ? d.Version : null;
        var sel = ReleaseSelector.Select(product, installed, launcherVersion, windowsBuild);
        var latest = sel.Latest;
        var installable = sel.Installable;
        Resolution R(ResolutionState s, CatalogRelease? target, string reason) =>
            new(product.ProductId, s, installed, d.Build, latest, installable, target, reason, sel.Eligible, sel.Rollbacks, sel.NeedsAction);

        if (latest is null)
            return R(d.IsInstalled ? ResolutionState.InstalledNewer : ResolutionState.Unavailable, null,
                d.IsInstalled ? "No version of this product is published, so there is nothing to compare with." : "No version is published.");

        if (!d.IsInstalled)
        {
            if (installable is null)
                return R(ResolutionState.Unavailable, null, sel.NeedsAction.Count > 0
                    ? $"{product.DisplayName} {sel.NeedsAction[0].Release.Version} {sel.NeedsAction[0].Reason}."
                    : $"{product.DisplayName} {latest.Version} has no package this PC can install.");
            return R(ResolutionState.Available, installable, installable == latest
                ? $"{product.DisplayName} {latest.Version} can be installed."
                : $"{product.DisplayName} {latest.Version} {sel.NeedsAction.FirstOrDefault()?.Reason ?? "can't be installed here"}; {installable.Version} can be installed.");
        }
        if (!d.Manageable)
            return R(ResolutionState.NotManaged, null, "This copy was not installed by its installer. The launcher shows it but does not change it.");
        if (installed is null)
            return R(ResolutionState.VersionUnknown, null, "The installed files match no published build and the installer record has no usable version. Check files or reinstall to identify it.");

        if (latest.SemVer < installed)
            return R(ResolutionState.InstalledNewer, null, d.Build is not null
                ? $"{installed} is newer than the newest published release ({latest.Version}). Nothing is downgraded."
                : $"{installed} is newer than every published release ({latest.Version}). It was not installed from a release the catalog lists, so it is never replaced by an older one.");

        if (latest.SemVer == installed)
        {
            if (d.Build is not null && d.Build.ContentId != latest.ContentId)
                return R(ResolutionState.UpdateUnverified, null, $"Two different builds carry version {installed}. Review the release before changing anything.");
            return R(ResolutionState.Current, null, $"{installed} is the latest published version.");
        }

        // Latest is newer than the installed version
        var target = sel.Eligible.FirstOrDefault(r => r.SemVer > installed);
        if (target is null || target != latest)
        {
            var why = sel.NeedsAction.FirstOrDefault(n => n.Release == latest)?.Reason ?? "can't be installed on this PC";
            if (target is null)
                return R(ResolutionState.LatestNotInstallable, null, $"{latest.Version} {why}.");
            // an intermediate installable release exists; it is still offered, the reason names Latest
            return Decide(product, d, installed, target, R) is { State: ResolutionState.UpdateAvailable } u
                ? u with { Reason = $"{latest.Version} {why}. {target.Version} can be installed now: {u.Reason}" }
                : R(ResolutionState.LatestNotInstallable, null, $"{latest.Version} {why}.");
        }
        return Decide(product, d, installed, target, R);
    }

    private static Resolution Decide(CatalogProduct product, Detection d, SemVersion installed, CatalogRelease target,
                                     Func<ResolutionState, CatalogRelease?, string, Resolution> R)
    {
        if (target.VersionReview is { Length: > 0 } review)
            return R(ResolutionState.UpdateUnverified, target, $"The publisher's record for {target.Version} is under review: {review} It is not offered as an update.");
        if (d.Build is { } build)
        {
            return Equivalent(target, build.Version) || target.ContentId == build.ContentId
                ? R(ResolutionState.NoPluginChanges, target, $"{target.Version} installs the same plug-in files as the installed {build.Version}. Nothing to update.")
                : R(ResolutionState.UpdateAvailable, target, $"{target.Version} changes the installed files of {build.Version}.");
        }

        // a build the catalog does not list (installed before numbered releases, or a local build): only the
        // publisher's reviewed equivalence, or a later release that differs from the first published one, says anything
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
        if (first == target && product.Releases.Any(r => r.SemVer < installed))
            // the installed version sits between two published releases: it is a release the catalog no longer
            // lists or a local build, and the newer release is a real, later publication
            return R(ResolutionState.UpdateAvailable, target, $"{target.Version} is a later publication than the installed {iv}.");
        return R(ResolutionState.UpdateUnverified, target,
            $"{target.Version} is the first numbered release after the installed {iv}, and the publisher has not stated whether it changes the plug-in. It is not offered as an update; you can still install it from this page.");
    }

    private static bool Equivalent(CatalogRelease r, string version) =>
        r.EquivalentTo?.Any(v => SemVersion.ParseLoose(v) is { } x && x.ToString() == SemVersion.ParseLoose(version)?.ToString()) == true;
}
