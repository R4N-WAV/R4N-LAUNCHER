using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace R4N.Launcher.Core.Catalog;

/// <summary>Publisher-authored product page for one release (Data Pack §5): what the product is for, what its
/// features do, its cover and mark, captioned screenshots, listening examples and verified facts. Authored and
/// reviewed in the publishing process (catalog/presentation/&lt;productId&gt;.json), carried by the signed catalog
/// and packaged with the launcher as the offline baseline. The launcher never infers any of it from a binary.
/// A complete descriptor replaces the previous one as a whole: absence from its lists means removal. A partial one
/// (Complete = false, legacy feeds) never removes anything and is not shown as current.</summary>
public sealed class ProductPresentation
{
    public int Schema { get; set; } = 1;
    public string ProductId { get; set; } = "";
    /// <summary>The buildId of the release this page describes.</summary>
    public string ReleaseId { get; set; } = "";
    /// <summary>The product version this page describes (display; must be the version of <see cref="ReleaseId"/>).</summary>
    public string Version { get; set; } = "";
    /// <summary>Increases with every reviewed change of the page, independently of the plug-in version, so copy
    /// and branding can be corrected without a plug-in update. A lower revision is only accepted with <see cref="Rollback"/>.</summary>
    public int Revision { get; set; }
    public bool Complete { get; set; } = true;
    /// <summary>An explicit, authoritative return to an earlier page.</summary>
    public bool Rollback { get; set; }
    /// <summary>One sentence: what the product is for, musically.</summary>
    public string Purpose { get; set; } = "";
    public List<PresentationFeature> Features { get; set; } = [];
    /// <summary>Feature ids of the previous page that this release no longer has (for review; display shows only <see cref="Features"/>).</summary>
    public List<string> FeaturesRemoved { get; set; } = [];
    public PresentationBrand Brand { get; set; } = new();
    public List<PresentationImage> Gallery { get; set; } = [];
    public List<PresentationAudio> Audio { get; set; } = [];
    /// <summary>Verified format and system facts ("VST3, Windows 10/11 64-bit").</summary>
    public List<string> Facts { get; set; } = [];
    /// <summary>What material is missing for this page, said plainly (no screenshots of a private build, no audio yet).</summary>
    public string? Missing { get; set; }
    /// <summary>Where the copy was checked: the source revision and files of the shipping controls.</summary>
    public string Source { get; set; } = "";
    public Dictionary<string, PresentationAsset> Assets { get; set; } = [];

    [JsonIgnore] public PresentationOrigin Origin { get; set; }
}

public enum PresentationOrigin { Packaged, Catalog }

public sealed class PresentationFeature
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Body { get; set; } = "";
    /// <summary>The control the feature is about, named as the plug-in labels it.</summary>
    public string? Control { get; set; }
}

public sealed class PresentationBrand
{
    /// <summary>Changes with the product's visual identity; a new brand revision needs its own reviewed cover.</summary>
    public string Revision { get; set; } = "";
    public string CoverId { get; set; } = "";
    public string? MarkId { get; set; }
    /// <summary>The product's own colour, used only inside its artwork placeholder (#RRGGBB).</summary>
    public string? Tint { get; set; }
}

public sealed class PresentationImage
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Caption { get; set; } = "";
    public string Alt { get; set; } = "";
    public string AssetId { get; set; } = "";
    /// <summary>The release whose shipping UI the capture was checked against (buildId or version).</summary>
    public string VerifiedRelease { get; set; } = "";
}

public sealed class PresentationAudio
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Caption { get; set; } = "";
    public string AssetId { get; set; } = "";
    /// <summary>Id of the matched dry/processed partner clip, only when genuinely matched.</summary>
    public string? PairId { get; set; }
}

public sealed class PresentationAsset
{
    /// <summary>A packaged resource path ("r4n.cry/cover.jpg", under catalog/presentation/assets) or an allowed https URL.</summary>
    public string Path { get; set; } = "";
    public string Sha256 { get; set; } = "";
    public long Size { get; set; }
    public string Type { get; set; } = "";
    public int Width { get; set; }
    public int Height { get; set; }
    public int DurationMs { get; set; }
    public string Provenance { get; set; } = "";
    /// <summary>For a cover or mark: the brand revision it was made and reviewed for.</summary>
    public string? BrandRevision { get; set; }

    [JsonIgnore] public bool IsRemote => Path.StartsWith("https://", StringComparison.Ordinal);
}

/// <summary>Bounds and safety for a presentation descriptor. Returns null when it is usable, else why not.</summary>
public static partial class PresentationValidator
{
    public const int MaxFeatures = 6, MaxGallery = 16, MaxAudio = 8, MaxFacts = 8, MaxAssets = 40;
    public const long MaxImageBytes = 4L << 20, MaxAudioBytes = 24L << 20;
    public static readonly string[] ImageTypes = ["image/jpeg", "image/png"];
    public static readonly string[] AudioTypes = ["audio/wav", "audio/mpeg"];

    [GeneratedRegex(@"^[a-z0-9][a-z0-9-]{0,47}$")] private static partial Regex IdRx();
    [GeneratedRegex(@"^r4n\.[a-z0-9-]+/[A-Za-z0-9_-]{1,64}\.(jpg|png|wav|mp3)$")] private static partial Regex PackagedPathRx();
    [GeneratedRegex(@"^#[0-9A-Fa-f]{6}$")] private static partial Regex TintRx();

    public static string? Check(ProductPresentation p, CatalogProduct? product = null)
    {
        if (p.Schema != 1) return "unsupported schema";
        if (product is not null && p.ProductId != product.ProductId) return "names another product";
        if (p.Revision < 1) return "no revision";
        if (p.ReleaseId.Length is 0 or > 200 || p.Version.Length is 0 or > 64) return "no release";
        if (product is not null && !product.Releases.Any(r => r.BuildId == p.ReleaseId && r.Version == p.Version))
            return $"describes {p.Version}, which this catalog does not list as {p.ReleaseId}";
        if (!Text(p.Purpose, 240, required: p.Complete)) return "purpose missing or too long";
        if (p.Features.Count > MaxFeatures || p.Gallery.Count > MaxGallery || p.Audio.Count > MaxAudio || p.Facts.Count > MaxFacts || p.Assets.Count > MaxAssets)
            return "too many entries";
        if (p.Complete && p.Features.Count == 0) return "a complete page names at least one feature";
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var f in p.Features)
            if (!IdRx().IsMatch(f.Id) || !ids.Add("f:" + f.Id) || !Text(f.Title, 80, true) || !Text(f.Body, 600, true) || !Text(f.Control, 60, false))
                return $"feature '{f.Id}' invalid";
        if (p.FeaturesRemoved.Any(id => !IdRx().IsMatch(id) || ids.Contains("f:" + id))) return "a removed feature is still listed";
        foreach (var (id, a) in p.Assets)
        {
            if (!IdRx().IsMatch(id)) return $"asset id '{id}' invalid";
            if (!CatalogValidator.IsSha(a.Sha256)) return $"asset '{id}' has no digest";
            var image = ImageTypes.Contains(a.Type);
            var audio = AudioTypes.Contains(a.Type);
            if (!image && !audio) return $"asset '{id}' type {a.Type} not allowed";
            if (a.Size <= 0 || a.Size > (image ? MaxImageBytes : MaxAudioBytes)) return $"asset '{id}' size out of bounds";
            if (image && (a.Width is < 16 or > 4096 || a.Height is < 16 or > 4096)) return $"asset '{id}' dimensions out of bounds";
            if (audio && a.DurationMs is <= 0 or > 600_000) return $"asset '{id}' duration out of bounds";
            if (a.IsRemote ? !CatalogValidator.IsAllowedUrl(a.Path, false) : !PackagedPathRx().IsMatch(a.Path) || !a.Path.StartsWith(p.ProductId + "/", StringComparison.Ordinal))
                return $"asset '{id}' location not allowed";
            if (a.Provenance.Length > 300) return $"asset '{id}' provenance too long";
        }
        string? Img(string id) => p.Assets.TryGetValue(id, out var a) && ImageTypes.Contains(a.Type) ? null : $"image '{id}' is not a listed image asset";
        if (p.Brand.Revision.Length is 0 or > 64) return "brand revision missing";
        if (Img(p.Brand.CoverId) is { } c) return c;
        if (p.Brand.MarkId is { } m && Img(m) is { } mm) return mm;
        // a changed visual identity invalidates the old cover: it must have been made for this brand revision
        foreach (var id in new[] { p.Brand.CoverId, p.Brand.MarkId }.OfType<string>())
            if (p.Assets[id].BrandRevision != p.Brand.Revision) return $"'{id}' was not made for brand revision {p.Brand.Revision}";
        if (p.Brand.Tint is { } t && !TintRx().IsMatch(t)) return "brand tint invalid";
        foreach (var g in p.Gallery)
        {
            if (!IdRx().IsMatch(g.Id) || !ids.Add("g:" + g.Id) || !Text(g.Title, 80, true) || !Text(g.Caption, 300, true) || !Text(g.Alt, 300, true))
                return $"gallery item '{g.Id}' invalid";
            if (Img(g.AssetId) is { } e) return e;
            // a capture is shown as current only when it was checked against the release this page describes
            if (g.VerifiedRelease != p.Version && g.VerifiedRelease != p.ReleaseId) return $"gallery item '{g.Id}' was checked against {g.VerifiedRelease}, not {p.Version}";
        }
        foreach (var x in p.Audio)
        {
            if (!IdRx().IsMatch(x.Id) || !ids.Add("a:" + x.Id) || !Text(x.Title, 80, true) || !Text(x.Caption, 300, false)) return $"audio '{x.Id}' invalid";
            if (!p.Assets.TryGetValue(x.AssetId, out var a) || !AudioTypes.Contains(a.Type)) return $"audio '{x.Id}' is not a listed audio asset";
        }
        foreach (var x in p.Audio.Where(x => x.PairId is not null))
            if (p.Audio.All(y => y.Id != x.PairId)) return $"audio '{x.Id}' pairs with a missing clip";
        if (p.Facts.Any(f => !Text(f, 120, true))) return "fact invalid";
        if (!Text(p.Missing, 400, false) || p.Source.Length > 400) return "notes too long";
        return null;
    }

    private static bool Text(string? s, int max, bool required) =>
        s is null ? !required : (s.Length > 0 || !required) && s.Length <= max && !s.Any(ch => char.IsControl(ch) && ch != '\n') && !s.Contains('<');

    public static readonly JsonSerializerOptions Json = new(CatalogFeed.Json) { UnmappedMemberHandling = JsonUnmappedMemberHandling.Skip };

    public static ProductPresentation? Parse(Stream s)
    {
        try { return JsonSerializer.Deserialize<ProductPresentation>(s, Json); }
        catch (JsonException) { return null; }
    }
}

/// <summary>What a product page shows: the verified descriptor, which release it describes and how that relates
/// to Latest.</summary>
public sealed record PresentationView(ProductPresentation? Page, bool DescribesLatest, string? Qualifier, string? Gap)
{
    public static PresentationView None(string? gap) => new(null, false, null, gap);
}

/// <summary>Chooses the page to show for a product, as one unit (Data Pack §5): the signed catalog's descriptor
/// when it is valid, complete and not older than the last accepted revision (unless it is an explicit rollback);
/// otherwise the last accepted or packaged page, labelled with the version it describes. Lists are never merged
/// across revisions.</summary>
public static class PresentationSelector
{
    public static PresentationView Choose(CatalogProduct product, CatalogRelease? latest, ProductPresentation? packaged,
                                          int lastAcceptedRevision, List<string>? problems = null)
    {
        var candidates = new List<ProductPresentation>();
        if (product.Presentation is { } remote)
        {
            remote.Origin = PresentationOrigin.Catalog;
            if (PresentationValidator.Check(remote, product) is { } why) problems?.Add($"{product.ProductId}: page rejected ({why})");
            else if (!remote.Complete) problems?.Add($"{product.ProductId}: page for {remote.Version} is partial; not shown as current");
            else if (remote.Revision < lastAcceptedRevision && !remote.Rollback) problems?.Add($"{product.ProductId}: page revision {remote.Revision} is older than {lastAcceptedRevision}; ignored");
            else candidates.Add(remote);
        }
        if (packaged is not null && PresentationValidator.Check(packaged, product) is null && packaged.Complete)
        {
            packaged.Origin = PresentationOrigin.Packaged;
            candidates.Add(packaged);
        }
        var page = candidates.OrderByDescending(c => c.Rollback && c.Origin == PresentationOrigin.Catalog)
                             .ThenByDescending(c => c.Revision).FirstOrDefault();
        if (page is null)
            return PresentationView.None(latest is null ? null : $"Details for {product.DisplayName} {latest.Version} are not published yet.");
        var forLatest = latest is not null && page.ReleaseId == latest.BuildId;
        // a page describes an older release than Latest: say so, keep it as versioned material
        var gap = forLatest || latest is null ? null : $"Details for {latest.Version} are not published yet. This page describes {page.Version}.";
        return new PresentationView(page, forLatest, null, gap);
    }

    /// <summary>"About version 1.6.0" when the installed version differs from the one the page describes.</summary>
    public static string? Qualifier(PresentationView v, string? installed) =>
        v.Page is { } p && installed is not null && installed != p.Version ? $"About version {p.Version}" : null;
}

/// <summary>The highest page revision accepted per product (presentation-state.json), so an older descriptor
/// served later (a stale cache, a mirror) cannot silently replace a newer page. Unknown products are kept.</summary>
public sealed class PresentationState(string file)
{
    private Dictionary<string, int>? _revisions;

    private Dictionary<string, int> Revisions
    {
        get
        {
            if (_revisions is not null) return _revisions;
            try { _revisions = File.Exists(file) ? JsonSerializer.Deserialize<Dictionary<string, int>>(File.ReadAllText(file)) : null; }
            catch (Exception ex) when (ex is JsonException or IOException) { _revisions = null; }
            return _revisions ??= new(StringComparer.Ordinal);
        }
    }

    public int LastAccepted(string productId) => Revisions.GetValueOrDefault(productId);

    public void Accept(ProductPresentation p)
    {
        if (p.Origin != PresentationOrigin.Catalog) return;   // the packaged baseline never raises the bar
        if (Revisions.GetValueOrDefault(p.ProductId) == p.Revision) return;
        Revisions[p.ProductId] = p.Revision;
        try { Util.AtomicFile.WriteAllText(file, JsonSerializer.Serialize(Revisions)); }
        catch (IOException) { }
    }
}
