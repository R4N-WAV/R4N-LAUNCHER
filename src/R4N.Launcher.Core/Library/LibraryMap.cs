using System.Text.Json;
using System.Text.Json.Serialization;
using R4N.Launcher.Core.Catalog;

namespace R4N.Launcher.Core.Library;

public sealed record LibrarySectionInfo(string Id, string Title);
public sealed record ToolCallout(string Title, string Body);
public sealed record ToolShot(string File, string Title, string Caption, string Alt);
public sealed record OrbHero(string? Asset = null, string? File = null, double[]? Focal = null, bool Inset = false, double Gain = 1);

/// <summary>A web application with a showcase page. It is never a product: no installer, versions or updates.</summary>
public sealed record LibraryTool(string Id, string Section, string Name, string Purpose, IReadOnlyList<ToolCallout> Callouts,
                                 IReadOnlyList<ToolShot> Gallery, OrbHero Hero, string? Destination);

/// <summary>library/library.json: the four sections, where each product belongs, and the applications. One file for the
/// desktop and the phone, owned by the build (never downloaded, never part of the signed catalog).</summary>
public sealed class LibraryMap
{
    public const string OtherId = "other", OtherTitle = "Other plugins", ToolPrefix = "tool.";

    public int Schema { get; init; }
    public IReadOnlyList<LibrarySectionInfo> Sections { get; init; } = [];
    public IReadOnlyDictionary<string, string> Groups { get; init; } = new Dictionary<string, string>();
    public IReadOnlyDictionary<string, OrbHero> Heroes { get; init; } = new Dictionary<string, OrbHero>();
    public IReadOnlyList<LibraryTool> Tools { get; init; } = [];
    [JsonIgnore] public IReadOnlyList<string> Problems { get; private set; } = [];

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static LibraryMap Embedded()
    {
        using var s = typeof(LibraryMap).Assembly.GetManifestResourceStream("library.json");
        if (s is null) return Broken("the library map is not packaged");
        using var r = new StreamReader(s);
        return Parse(r.ReadToEnd());
    }

    /// <summary>Never throws: a malformed map leaves plug-in management working, with everything under "Other plugins".</summary>
    public static LibraryMap Parse(string json)
    {
        LibraryMap? m;
        try { m = JsonSerializer.Deserialize<LibraryMap>(json, Json); }
        catch (JsonException ex) { return Broken($"the library map could not be read: {ex.Message}"); }
        if (m is not { Schema: 1 }) return Broken("the library map has an unsupported schema");
        var problems = new List<string>();
        var sections = (m.Sections ?? []).Where(s => s is { Id.Length: > 0, Title.Length: > 0 }).DistinctBy(s => s.Id).ToList();
        var known = sections.Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
        var groups = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (id, g) in m.Groups ?? new Dictionary<string, string>())
            if (known.Contains(g)) groups[id] = g; else problems.Add($"{id}: unknown group {g}");
        var tools = new List<LibraryTool>();
        foreach (var t in m.Tools ?? [])
        {
            if (t is null || t.Id is null || !t.Id.StartsWith(ToolPrefix, StringComparison.Ordinal) || string.IsNullOrWhiteSpace(t.Name)) { problems.Add("a tool has no valid id or name"); continue; }
            if (tools.Any(x => x.Id == t.Id) || groups.ContainsKey(t.Id)) { problems.Add($"{t.Id}: duplicate id"); continue; }
            if (!known.Contains(t.Section ?? "")) { problems.Add($"{t.Id}: unknown group {t.Section}"); continue; }
            var gallery = (t.Gallery ?? []).Where(g => g is not null && SafePath(g.File)).ToList();
            if (gallery.Count != (t.Gallery?.Count ?? 0)) problems.Add($"{t.Id}: unsafe media path");
            var link = t.Destination;
            if (link is not null && ToolLinks.Check(link) is { } why) { problems.Add($"{t.Id}: {why}"); link = null; }
            tools.Add(t with { Purpose = t.Purpose ?? "", Callouts = t.Callouts ?? [], Gallery = gallery, Hero = t.Hero ?? new OrbHero(), Destination = link });
        }
        return new LibraryMap { Schema = 1, Sections = sections, Groups = groups, Heroes = m.Heroes ?? new Dictionary<string, OrbHero>(), Tools = tools, Problems = problems };
    }

    public LibraryTool? Tool(string id) => Tools.FirstOrDefault(t => t.Id == id);
    public string SectionOf(string productId) => Groups.TryGetValue(productId, out var g) ? g : OtherId;

    /// <summary>The page image used inside the sphere: the reviewed one when this page has it, else the first gallery
    /// image. Never the cover (a logo is not the plug-in).</summary>
    public PresentationAsset? HeroAsset(string productId, ProductPresentation? page)
    {
        if (page is null || page.Gallery.Count == 0) return null;
        var want = Heroes.TryGetValue(productId, out var h) ? h.Asset : null;
        var shot = page.Gallery.FirstOrDefault(g => want is not null && g.AssetId == want) ?? page.Gallery[0];
        return page.Assets.TryGetValue(shot.AssetId, out var a) ? a : null;
    }

    private static bool SafePath(string? p) => p is { Length: > 0 } && !p.StartsWith('/') && !p.Contains("..") && !p.Contains('\\') && !p.Contains(':');
    private static LibraryMap Broken(string why) => new() { Schema = 1, Problems = [why] };
}

/// <summary>library/art/index.json: which packaged sphere texture was made from which screenshot (by digest).</summary>
public sealed class OrbIndex
{
    public sealed record TextureFile(string Path, string Sha256, long Size);
    public sealed record Orb(string Source, string Key, Dictionary<string, TextureFile> Files)
    {
        public TextureFile? File(int px) => Files.GetValueOrDefault(px.ToString());
    }

    public int Schema { get; init; }
    public int Recipe { get; init; }
    public Dictionary<string, Orb> Orbs { get; init; } = [];
    public Orb? Placeholder { get; init; }

    public static OrbIndex Parse(string json)
    {
        try { return JsonSerializer.Deserialize<OrbIndex>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web)) is { Schema: 1 } i ? i : new(); }
        catch (JsonException) { return new(); }
    }

    /// <summary>The packaged texture made from exactly this screenshot, or null (then it is made from the verified image).</summary>
    public Orb? For(string id, string? sourceSha) =>
        Orbs.TryGetValue(id, out var o) && (sourceSha is null || string.Equals(o.Source, sourceSha, StringComparison.OrdinalIgnoreCase)) ? o : null;
}

/// <summary>Addresses of applications: a plain https origin and path, nothing hidden in it.</summary>
public static class ToolLinks
{
    /// <summary>Null when <paramref name="text"/> may be opened, else what is wrong with it.</summary>
    public static string? Check(string? text)
    {
        if (string.IsNullOrEmpty(text) || text.Length > 512) return "the address is empty or too long";
        if (text.Any(c => c <= ' ' || c == '\\' || c > '~')) return "the address contains characters that are not allowed";
        if (!Uri.TryCreate(text, UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps) return "the address must start with https://";
        if (u.UserInfo.Length > 0 || text.Contains('@')) return "the address must not contain a user name or password";
        if (!u.IsDefaultPort) return "the address must not name a port";
        if (u.Query.Length > 0 || u.Fragment.Length > 0 || text.Contains('?') || text.Contains('#')) return "the address must not carry a query or fragment";
        if (u.HostNameType != UriHostNameType.Dns || !u.Host.Contains('.') || u.Host.EndsWith('.')) return "the address needs a full host name";
        if (!string.Equals(u.AbsoluteUri, text, StringComparison.Ordinal)) return "the address is not in its normal form";
        return null;
    }

    /// <summary>The address to open for a tool, by id only: the reviewed one, else the one saved on this PC.</summary>
    public static string? Resolve(LibraryMap map, IReadOnlyDictionary<string, string>? local, string toolId)
    {
        if (map.Tool(toolId) is not { } t) return null;
        if (t.Destination is { } d) return Check(d) is null ? d : null;
        return local is not null && local.TryGetValue(toolId, out var l) && Check(l) is null ? l : null;
    }

    /// <summary>The applications that open inside the launcher, in the order of its side menu.</summary>
    public static readonly IReadOnlyList<string> InSideMenu = ["tool.audio-gallery", "tool.sample"];

    /// <summary>Whether <paramref name="to"/> is a page of the application at <paramref name="destination"/>. Everything
    /// else belongs in the browser: the launcher is not one.</summary>
    public static bool Inside(string destination, string? to) =>
        Uri.TryCreate(to, UriKind.Absolute, out var u) && Uri.TryCreate(destination, UriKind.Absolute, out var d) &&
        u.Scheme == Uri.UriSchemeHttps && u.IsDefaultPort && u.UserInfo.Length == 0 && u.Host == d.Host &&
        u.AbsolutePath.StartsWith(d.AbsolutePath, StringComparison.Ordinal);

    public static string Host(string url) => new Uri(url).Host;
}
