using System.Text;

namespace R4N.Launcher.Core.Library;

/// <summary>What the Library needs to know about one plug-in or application to place, filter and find it.</summary>
public sealed record LibraryEntry(string Id, string Name, string Section, bool IsTool, bool Installed, bool HasUpdate, IReadOnlyList<string> Text);

public sealed record LibraryGroup(string Id, string Title, IReadOnlyList<string> Ids);

public sealed record LibraryProjection(IReadOnlyList<LibraryGroup> Groups, IReadOnlyList<string> Problems)
{
    public int Count => Groups.Sum(g => g.Ids.Count);
    public IEnumerable<string> Order => Groups.SelectMany(g => g.Ids);

    /// <summary>Status first (applications have none, so only All shows them), then search, then the fixed section
    /// order and names. Stable: the same entries always give the same order.</summary>
    public static LibraryProjection Build(LibraryMap map, IEnumerable<LibraryEntry> entries, string filter, string? search)
    {
        var problems = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var known = map.Sections.Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
        var titles = map.Sections.ToDictionary(s => s.Id, s => s.Title, StringComparer.Ordinal);
        titles[LibraryMap.OtherId] = LibraryMap.OtherTitle;
        var q = Key(search?.Trim() ?? "");
        var kept = new List<(string Section, string Sort, string Id)>();
        foreach (var e in entries)
        {
            if (!seen.Add(e.Id)) { problems.Add($"{e.Id}: listed twice; the first is shown"); continue; }
            var section = known.Contains(e.Section) ? e.Section : LibraryMap.OtherId;
            if (section == LibraryMap.OtherId) problems.Add($"{e.Id}: not classified yet");
            if (filter switch { "installed" => e.IsTool || !e.Installed, "updates" => e.IsTool || !e.HasUpdate, _ => false }) continue;
            if (q.Length > 0 && !e.Text.Append(e.Name).Append(titles[section]).Any(t => Key(t).Contains(q, StringComparison.OrdinalIgnoreCase))) continue;
            kept.Add((section, Key(e.Name).ToLowerInvariant(), e.Id));
        }
        var groups = map.Sections.Select(s => s.Id).Append(LibraryMap.OtherId)
            .Select(id => new LibraryGroup(id, titles[id], kept.Where(k => k.Section == id)
                .OrderBy(k => k.Sort, StringComparer.Ordinal).ThenBy(k => k.Id, StringComparer.Ordinal).Select(k => k.Id).ToList()))
            .Where(g => g.Ids.Count > 0).ToList();
        return new LibraryProjection(groups, problems);
    }

    /// <summary>Where focus goes when the item it was on is gone: the next surviving neighbour in the old order, else
    /// the previous one, else null (the search box).</summary>
    public static string? Neighbour(IReadOnlyList<string> before, IReadOnlyCollection<string> after, string id)
    {
        if (after.Contains(id)) return id;
        var at = -1;
        for (var i = 0; i < before.Count; i++) if (before[i] == id) { at = i; break; }
        if (at < 0) return null;
        for (var i = at + 1; i < before.Count; i++) if (after.Contains(before[i])) return before[i];
        for (var i = at - 1; i >= 0; i--) if (after.Contains(before[i])) return before[i];
        return null;
    }

    private static string Key(string s)
    {
        try { return s.Normalize(NormalizationForm.FormC); }
        catch (ArgumentException) { return s; }          // an unpaired surrogate still searches as typed
    }
}
