using System.Text.Json;
using System.Text.RegularExpressions;
using R4N.Launcher.Core.Util;
using R4N.Launcher.Core.Versioning;

namespace R4N.Launcher.Core.Catalog;

/// <summary>Short bullet notes for a release: the publisher-reviewed bullets when the catalog has them, otherwise
/// the bullets of the release notes with packaging boilerplate (asset names, SmartScreen advice, digests, build
/// commits) left out. An empty list means "Release notes unavailable for this version": nothing is invented.</summary>
public static partial class NotesExtractor
{
    [GeneratedRegex(@"(\.exe|\.zip|r4n-manifest\.json|Windows protected your PC|More info|SHA-256|code-signed|notariz|rescan plug-ins|Run anyway)", RegexOptions.IgnoreCase)]
    private static partial Regex Boilerplate();
    [GeneratedRegex(@"\*\*|__|`")]
    private static partial Regex Markup();

    public static IReadOnlyList<string> Bullets(CatalogRelease r)
    {
        if (r.Notes is { Count: > 0 } reviewed) return reviewed;
        return FromMarkdown(r.ReleaseNotes);
    }

    public static IReadOnlyList<string> FromMarkdown(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return [];
        var list = new List<string>();
        foreach (var raw in text.Replace("\r", "").Split('\n'))
        {
            var line = raw.Trim();
            if (!(line.StartsWith("- ") || line.StartsWith("* ") || line.StartsWith("• "))) continue;
            var b = Markup().Replace(line[2..].Trim(), "");
            if (b.Length == 0 || Boilerplate().IsMatch(b)) continue;
            list.Add(b.Length > CatalogValidator.MaxNoteLength ? b[..CatalogValidator.MaxNoteLength] : b);
            if (list.Count == CatalogValidator.MaxNotes) break;
        }
        return list;
    }
}

/// <summary>One changelog entry as the launcher remembers it.</summary>
public sealed class HistoryEntry
{
    public string ProductId { get; set; } = "";
    public string Version { get; set; } = "";
    /// <summary>Catalog build; "history:&lt;version&gt;" for a legacy version that was never a catalog release.</summary>
    public string BuildId { get; set; } = "";
    public string Channel { get; set; } = "stable";
    public DateTimeOffset? Date { get; set; }
    public List<string> Notes { get; set; } = [];
    public string Source { get; set; } = "";
    /// <summary>False once the catalog no longer lists the build: it stays in the changelog, marked.</summary>
    public bool Available { get; set; } = true;
    public bool Legacy { get; set; }
    public DateTimeOffset FirstSeenUtc { get; set; }
    public DateTimeOffset LastSeenUtc { get; set; }
}

/// <summary>Persistent per-version changelog (release-history.json). Merged by product and buildId on every
/// catalog: new builds are added, known ones refreshed, builds the catalog stopped listing are kept and marked
/// unavailable, never deleted. A different build of the same version is a separate entry.</summary>
public sealed class ReleaseHistoryStore
{
    private readonly string _file;
    private readonly Dictionary<string, HistoryEntry> _entries = new(StringComparer.Ordinal);
    private static string Key(string pid, string buildId) => pid + "|" + buildId;

    public ReleaseHistoryStore(string file)
    {
        _file = file;
        try
        {
            if (File.Exists(file))
                foreach (var e in JsonSerializer.Deserialize<List<HistoryEntry>>(File.ReadAllText(file), CatalogFeed.Json) ?? [])
                    if (e.ProductId.Length > 0 && e.BuildId.Length > 0) _entries[Key(e.ProductId, e.BuildId)] = e;
        }
        catch (Exception ex) when (ex is JsonException or IOException) { /* a damaged file is rebuilt from the next catalog */ }
    }

    public void Merge(CatalogFeed feed, DateTimeOffset now)
    {
        var listed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var p in feed.Products)
        {
            foreach (var r in p.Releases)
            {
                var k = Key(p.ProductId, r.BuildId);
                listed.Add(k);
                if (!_entries.TryGetValue(k, out var e)) _entries[k] = e = new HistoryEntry { ProductId = p.ProductId, BuildId = r.BuildId, FirstSeenUtc = now };
                e.Version = r.Version; e.Channel = r.IsBeta ? "beta" : "stable"; e.Date = r.PublishedUtc; e.Available = true; e.LastSeenUtc = now;
                var bullets = NotesExtractor.Bullets(r);
                if (bullets.Count > 0) e.Notes = bullets.ToList();
                e.Source = r.ReleaseUrl;
            }
            foreach (var h in p.History ?? [])
            {
                var k = Key(p.ProductId, "history:" + h.Version);
                listed.Add(k);
                if (!_entries.TryGetValue(k, out var e)) _entries[k] = e = new HistoryEntry { ProductId = p.ProductId, BuildId = "history:" + h.Version, FirstSeenUtc = now, Legacy = true };
                e.Version = h.Version; e.Channel = h.Channel; e.Date = h.Date; e.Notes = h.Notes.ToList(); e.Source = h.Source; e.LastSeenUtc = now;
                e.Available = false;   // a legacy version is history, never an install
            }
        }
        foreach (var (k, e) in _entries)
            if (!listed.Contains(k) && !e.Legacy) e.Available = false;
    }

    /// <summary>Newest first (SemVer, then date); entries of one version from several builds stay separate.</summary>
    public IReadOnlyList<HistoryEntry> For(string productId)
    {
        var mine = _entries.Values.Where(e => e.ProductId == productId).ToList();
        // a legacy entry whose version is now a published release (a corrected renumbering, IH1 0.6.0) is the same
        // version: show it once. The stored entry is kept, never rewritten.
        var released = mine.Where(e => !e.Legacy).Select(e => e.Version).ToHashSet(StringComparer.Ordinal);
        return mine.Where(e => !e.Legacy || !released.Contains(e.Version))
            .OrderByDescending(e => SemVersion.TryParse(e.Version, out var v) ? v : SemVersion.Parse("0.0.0"))
            .ThenByDescending(e => e.Date ?? DateTimeOffset.MinValue).ToList();
    }

    public void Save()
    {
        try { AtomicFile.WriteAllText(_file, JsonSerializer.Serialize(_entries.Values.OrderBy(e => e.ProductId).ThenBy(e => e.BuildId).ToList(), new JsonSerializerOptions(CatalogFeed.Json) { WriteIndented = true })); }
        catch (IOException) { }
    }
}
