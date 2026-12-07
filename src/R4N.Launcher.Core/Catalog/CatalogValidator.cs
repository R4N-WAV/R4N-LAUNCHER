using System.Text.RegularExpressions;
using R4N.Launcher.Core.Versioning;

namespace R4N.Launcher.Core.Catalog;

/// <summary>Bounds and safety checks on a (signature-verified) feed. A signed catalog is still treated as
/// display data plus digests: releases that break a rule are dropped and reported, never "fixed up".</summary>
public static partial class CatalogValidator
{
    public const int MaxProducts = 500, MaxReleases = 200, MaxFiles = 20000, MaxPreviews = 10;
    public const long MaxInstaller = 2L << 30, MaxArtwork = 4L << 20, MaxPreview = 40L << 20;
    public static readonly string[] Families = ["inno", "nsis", "xsetup"];

    /// <summary>Hosts a catalog URL may name (release downloads redirect to the *.githubusercontent.com CDN).</summary>
    public static readonly string[] AllowedHosts =
        ["github.com", "raw.githubusercontent.com", "objects.githubusercontent.com", "release-assets.githubusercontent.com"];

    [GeneratedRegex(@"^[a-z0-9]+(\.[a-z0-9-]+)+$")] private static partial Regex ProductIdRx();
    [GeneratedRegex(@"^(\{[0-9A-Fa-f-]{36}\}_is1|[A-Za-z0-9 ._-]{1,64})$")] private static partial Regex UninstallKeyRx();
    [GeneratedRegex(@"^[A-Za-z0-9 _.-]{1,64}\.vst3$")] private static partial Regex BundleRx();
    [GeneratedRegex(@"^[0-9a-f]{64}$")] private static partial Regex ShaRx();
    [GeneratedRegex(@"^(CON|PRN|AUX|NUL|COM\d|LPT\d)(\..*)?$", RegexOptions.IgnoreCase)] private static partial Regex DeviceRx();

    public static bool IsAllowedUrl(string? url, bool allowCdn = true) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps && u.IsDefaultPort &&
        string.IsNullOrEmpty(u.UserInfo) && AllowedHosts.Contains(u.Host.ToLowerInvariant()) &&
        (allowCdn || u.Host is "github.com" or "raw.githubusercontent.com");

    public static bool IsSha(string? s) => s is not null && ShaRx().IsMatch(s);
    public static bool IsUninstallKey(string? s) => s is not null && UninstallKeyRx().IsMatch(s);
    public static bool IsBundleName(string? s) => s is not null && BundleRx().IsMatch(s);

    /// <summary>Relative, forward-slash path inside the bundle: no traversal, roots, drive letters, device names,
    /// alternate data streams or trailing dots/spaces (which Windows would silently strip).</summary>
    public static bool IsSafeBundlePath(string path, string bundle)
    {
        if (string.IsNullOrEmpty(path) || path.Length > 400 || path.Contains('\\') || path.Contains(':') || path.Contains('\0') || path.StartsWith('/'))
            return false;
        var parts = path.Split('/');
        if (parts.Length < 2 || !string.Equals(parts[0], bundle, StringComparison.Ordinal)) return false;
        foreach (var p in parts)
        {
            if (p.Length == 0 || p == "." || p == ".." || p.EndsWith('.') || p.EndsWith(' ') || DeviceRx().IsMatch(p)) return false;
            if (p.Any(ch => ch < 32 || "<>\"|?*".Contains(ch))) return false;
        }
        return true;
    }

    /// <summary>Removes invalid products/releases in place and returns what was removed and why.</summary>
    public static List<string> Sanitize(CatalogFeed feed)
    {
        var problems = new List<string>();
        if (feed.Schema != 1) throw new InvalidDataException($"catalog schema {feed.Schema} is not supported by this launcher");
        if (feed.Products.Count > MaxProducts) feed.Products = feed.Products.Take(MaxProducts).ToList();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var p in feed.Products.ToList())
        {
            var why = CheckProduct(p);
            if (why is null && !seen.Add(p.ProductId)) why = "listed twice";
            if (why is not null) { problems.Add($"{p.ProductId}: {why}"); feed.Products.Remove(p); continue; }
            if (p.Artwork is not null && !(IsAllowedUrl(p.Artwork.Url) && IsSha(p.Artwork.Sha256) && p.Artwork.Size is > 0 and <= MaxArtwork))
            {
                problems.Add($"{p.ProductId}: artwork ignored");
                p.Artwork = null;
            }
            var versions = new HashSet<string>();
            foreach (var r in p.Releases.Take(MaxReleases).ToList())
            {
                var rwhy = CheckRelease(r);
                if (rwhy is null && !versions.Add(SemVersion.Parse(r.Version).ToString())) rwhy = "version listed twice";
                if (rwhy is not null) { problems.Add($"{p.ProductId} {r.Version}: {rwhy}"); p.Releases.Remove(r); }
            }
            if (p.Releases.Count > MaxReleases) p.Releases = p.Releases.Take(MaxReleases).ToList();
            p.Releases.Sort((a, b) => b.SemVer.CompareTo(a.SemVer));
            BoundProductExtras(p, problems);
            if (p.Presentation is { } page && PresentationValidator.Check(page, p) is { } pwhy)
            {
                problems.Add($"{p.ProductId}: product page ignored ({pwhy})");
                p.Presentation = null;
            }
            if (p.Releases.Count == 0) { problems.Add($"{p.ProductId}: no valid release"); feed.Products.Remove(p); }
        }
        return problems;
    }

    internal const int MaxNotes = 12, MaxNoteLength = 300, MaxHistory = 60, MaxScreenshots = 12;

    /// <summary>1.1.0 fields (all optional): bounded and checked like everything else, dropped rather than trusted
    /// when malformed. Declared equivalence must name an older valid version, so it can never make a newer build
    /// look current or an older one look like an update.</summary>
    internal static void BoundProductExtras(CatalogProduct p, List<string> problems)
    {
        foreach (var r in p.Releases)
        {
            r.Notes = CleanNotes(r.Notes);
            if (r.EquivalentTo is { } eq)
            {
                var ok = eq.Count <= 8 && eq.All(v => SemVersion.TryParse(v, out var x) && x < r.SemVer);
                if (!ok) { problems.Add($"{p.ProductId} {r.Version}: equivalence ignored"); r.EquivalentTo = null; r.EquivalenceBasis = null; }
                else if (eq.Count == 0) r.EquivalentTo = null;
            }
            if (r.EquivalenceBasis is { Length: > 400 }) r.EquivalenceBasis = r.EquivalenceBasis[..400];
            if (r.PublishedVersion is { } pv && !SemVersion.TryParse(pv, out _)) { r.PublishedVersion = null; r.CorrectionBasis = null; }
            if (r.CorrectionBasis is { Length: > 400 }) r.CorrectionBasis = r.CorrectionBasis[..400];
            if (r.VersionReview is { Length: > 400 }) r.VersionReview = r.VersionReview[..400];
        }
        if (p.History is { } h)
        {
            var published = p.Releases.Select(r => r.SemVer).ToHashSet();
            p.History = h.Where(x => SemVersion.TryParse(x.Version, out var v) && !published.Contains(v) && x.Channel is "stable" or "beta" && x.Source.Length <= 200)
                         .Take(MaxHistory).ToList();
            foreach (var x in p.History) x.Notes = CleanNotes(x.Notes) ?? [];
            p.History.Sort((a, b) => SemVersion.Parse(b.Version).CompareTo(SemVersion.Parse(a.Version)));
        }
        if (p.Delivery is { Length: > 400 }) p.Delivery = p.Delivery[..400];
        if (p.Screenshots is { } sc)
            p.Screenshots = sc.Where(x => IsAllowedUrl(x.Url, false) && IsSha(x.Sha256) && x.Size is > 0 and <= MaxArtwork && x.Title.Length <= 80 && (x.Caption?.Length ?? 0) <= 300)
                              .Take(MaxScreenshots).ToList();
    }

    private static List<string>? CleanNotes(List<string>? notes) =>
        notes?.Select(n => n.Trim()).Where(n => n.Length > 0 && !n.Any(char.IsControl))
              .Select(n => n.Length > MaxNoteLength ? n[..MaxNoteLength] : n).Take(MaxNotes).ToList();

    private static string? CheckProduct(CatalogProduct p)
    {
        if (!ProductIdRx().IsMatch(p.ProductId) || p.ProductId.Length > 64) return "bad product id";
        if (string.IsNullOrWhiteSpace(p.DisplayName) || p.DisplayName.Length > 64) return "bad display name";
        if (p.Description.Length > 400 || p.Category.Length > 32) return "description or category too long";
        return null;
    }

    private static string? CheckRelease(CatalogRelease r)
    {
        if (!SemVersion.TryParse(r.Version, out _)) return "bad version";
        if (r.Channel is not ("stable" or "beta")) return "bad channel";
        if (!SemVersion.TryParse(r.MinLauncherVersion, out _)) return "bad minimum launcher version";
        if (r.BuildId.Length is 0 or > 200) return "bad build id";
        if (r.ReleaseNotes.Length > 20000) r.ReleaseNotes = r.ReleaseNotes[..20000];
        var i = r.Installer;
        if (!Families.Contains(i.Family)) return $"installer family '{i.Family}' is not supported";
        if (!IsUninstallKey(i.UninstallKey)) return "bad uninstall key";
        if (i.Scope != "machine") return "unsupported install scope";
        if (!IsAllowedUrl(i.Url, allowCdn: false) || !IsSha(i.Sha256) || i.Size is <= 0 or > MaxInstaller || !i.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            return "installer download invalid";
        if (!IsBundleName(r.Bundle.Name) || r.Bundle.Root != "vst3") return "bad bundle";
        if (r.Files.Count is 0 or > MaxFiles) return "file list empty or too long";
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in r.Files)
        {
            if (f.Root != "vst3" || !IsSafeBundlePath(f.Path, r.Bundle.Name) || !IsSha(f.Sha256) || f.Size < 0) return $"unsafe or invalid file entry '{f.Path}'";
            if (!paths.Add(f.Path.Normalize())) return $"duplicate path '{f.Path}'";
        }
        if (r.Portable is { } pz && !(IsAllowedUrl(pz.Url, false) && IsSha(pz.Sha256) && pz.Size > 0)) r.Portable = null;
        if (r.Previews is { } pv)
            r.Previews = pv.Where(x => IsAllowedUrl(x.Url, false) && IsSha(x.Sha256) && x.Size is > 0 and <= MaxPreview && x.Title.Length <= 80)
                           .Take(MaxPreviews).ToList();
        return null;
    }
}
