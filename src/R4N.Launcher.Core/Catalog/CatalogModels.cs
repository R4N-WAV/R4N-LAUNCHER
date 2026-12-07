using System.Text.Json;
using System.Text.Json.Serialization;
using R4N.Launcher.Core.Versioning;

namespace R4N.Launcher.Core.Catalog;

/// <summary>The signed catalog feed (catalog/build_feed.py). Everything in it is display data or data that is
/// checked before use: commands, elevation flags and absolute paths never come from here.</summary>
public sealed class CatalogFeed
{
    public int Schema { get; set; }
    public string Publisher { get; set; } = "";
    public long Sequence { get; set; }
    public DateTimeOffset GeneratedUtc { get; set; }
    public DateTimeOffset ExpiresUtc { get; set; }
    public List<CatalogProduct> Products { get; set; } = [];
    public List<string> Problems { get; set; } = [];

    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = false,
        ReadCommentHandling = JsonCommentHandling.Disallow,
        MaxDepth = 32,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = false,
    };
}

public sealed class CatalogProduct
{
    public string ProductId { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string Description { get; set; } = "";
    public string Category { get; set; } = "";
    public string SourceRepo { get; set; } = "";
    public RemoteFile? Artwork { get; set; }
    public List<CatalogRelease> Releases { get; set; } = [];
    /// <summary>Genuine UI captures (never cover art), with captions. Optional (catalog 1.1).</summary>
    public List<MediaFile>? Screenshots { get; set; }
    /// <summary>Verified notes of versions that were never published as installable releases (legacy builds).
    /// Display only: nothing here can be installed.</summary>
    public List<HistoricalRelease>? History { get; set; }
    /// <summary>Product-specific delivery note, e.g. where its packages come from or what is not available.</summary>
    public string? Delivery { get; set; }
    /// <summary>The publisher-authored page for one release (catalog 1.2). Optional; validated before use.</summary>
    public ProductPresentation? Presentation { get; set; }
}

public sealed class MediaFile : RemoteFile
{
    public string Title { get; set; } = "";
    public string? Caption { get; set; }
    /// <summary>The product version the capture shows, when known.</summary>
    public string? Version { get; set; }
}

public sealed class HistoricalRelease
{
    public string Version { get; set; } = "";
    public string Channel { get; set; } = "stable";
    public DateTimeOffset? Date { get; set; }
    public List<string> Notes { get; set; } = [];
    /// <summary>Where the notes were verified (commit, release page, report).</summary>
    public string Source { get; set; } = "";
}

public sealed class CatalogRelease
{
    public string Version { get; set; } = "";
    public string Channel { get; set; } = "stable";
    public string BuildId { get; set; } = "";
    public string SourceCommit { get; set; } = "";
    public DateTimeOffset? PublishedUtc { get; set; }
    public string ReleaseUrl { get; set; } = "";
    public string Tag { get; set; } = "";
    public string ReleaseNotes { get; set; } = "";
    public string MinLauncherVersion { get; set; } = "1.0.0";
    public int MinWindowsBuild { get; set; }
    public InstallerFile Installer { get; set; } = new();
    public BundleInfo Bundle { get; set; } = new();
    public List<ManagedFile> Files { get; set; } = [];
    public string ManifestSha256 { get; set; } = "";
    public RemoteFile? Portable { get; set; }
    public RemoteFile? Artwork { get; set; }
    public List<PreviewFile>? Previews { get; set; }
    /// <summary>1-5 short, publisher-reviewed bullets saying what changed (catalog 1.1). Optional.</summary>
    public List<string>? Notes { get; set; }
    /// <summary>Earlier versions whose plug-in payload this release reproduces unchanged (publisher-reviewed
    /// equivalence, e.g. a build that only received a version number). Never inferred.</summary>
    public List<string>? EquivalentTo { get; set; }
    /// <summary>The evidence behind <see cref="EquivalentTo"/>.</summary>
    public string? EquivalenceBasis { get; set; }

    /// <summary>Set by a publisher correction (catalog/reviewed.json "correction"): the version label the release was
    /// originally published under, when that label was a renumbering of an existing build rather than the
    /// product's own version. <see cref="Version"/> then holds the corrected canonical version. Kept for audit and
    /// to recognise installer records that still carry the published label.</summary>
    public string? PublishedVersion { get; set; }
    /// <summary>The evidence behind a version correction.</summary>
    public string? CorrectionBasis { get; set; }
    /// <summary>Set when the publisher's version record for this release conflicts with other evidence and has not
    /// been resolved. The release stays visible but is never offered as an automatic update or downgrade.</summary>
    public string? VersionReview { get; set; }

    [JsonIgnore] private string? _contentId;
    /// <summary>Identity of the installed payload (see <see cref="ContentIdentity"/>); independent of the installer bytes.</summary>
    [JsonIgnore] public string ContentId => _contentId ??= ContentIdentity.Compute(Files);
    [JsonIgnore] public SemVersion SemVer => SemVersion.Parse(Version);
    /// <summary>Published as a GitHub pre-release or with a pre-release suffix. Informational only since 1.2.0:
    /// it never hides a release, and it adds no suffix to the version label.</summary>
    [JsonIgnore] public bool IsBeta => Channel == "beta" || SemVer.IsPrerelease;
}

public class RemoteFile
{
    public string Name { get; set; } = "";
    public string Url { get; set; } = "";
    public string Sha256 { get; set; } = "";
    public long Size { get; set; }
}

public sealed class InstallerFile : RemoteFile
{
    /// <summary>inno | nsis | xsetup: selects one of the launcher's fixed, tested installer adapters.</summary>
    public string Family { get; set; } = "";
    /// <summary>Name of the product's key under ...\CurrentVersion\Uninstall (identity, not a command).</summary>
    public string UninstallKey { get; set; } = "";
    public string Scope { get; set; } = "machine";
}

public sealed class PreviewFile : RemoteFile
{
    public string Title { get; set; } = "";
}

public sealed class BundleInfo
{
    public string Name { get; set; } = "";
    public string Root { get; set; } = "vst3";
}

public sealed class ManagedFile
{
    public string Root { get; set; } = "vst3";
    /// <summary>Relative path with forward slashes, starting with the bundle folder name.</summary>
    public string Path { get; set; } = "";
    public string Sha256 { get; set; } = "";
    public long Size { get; set; }
}

/// <summary>catalog.json as published: the feed bytes plus the Sigstore bundle that signs them.</summary>
public sealed class CatalogEnvelope
{
    public int Schema { get; set; }
    public string Payload { get; set; } = "";
    public JsonElement SigstoreBundle { get; set; }
}
