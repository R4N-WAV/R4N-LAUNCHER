using R4N.Launcher.Core.Platform;
using R4N.Launcher.Core.Util;

namespace R4N.Launcher.Core.Manager;

/// <summary>Deletes files and folders. The Windows implementation moves them to the Recycle Bin and asks for
/// administrator permission once for the ones the producer's account cannot remove (Program Files).</summary>
public interface IFileRemover
{
    /// <summary>Removes what it can; the caller checks what is gone afterwards.
    /// Throws <see cref="ElevationCancelledException"/> if administrator permission was needed and declined.</summary>
    Task RemoveAsync(IReadOnlyList<string> paths, CancellationToken ct);
}

/// <summary>What deleting a set of plug-ins will do, shown to the producer before anything changes.</summary>
public sealed record RemovalPlan(IReadOnlyList<InstalledPlugin> Plugins, IReadOnlyDictionary<string, IReadOnlyList<FlEntry>> FlEntries)
{
    public int FavoriteCount => FlEntries.Values.SelectMany(e => e).Count(e => e.IsFavorite);
    public int InstalledEntryCount => FlEntries.Values.SelectMany(e => e).Count(e => !e.IsFavorite);
}

public sealed record RemovalResult(
    IReadOnlyList<InstalledPlugin> Removed,
    IReadOnlyList<(InstalledPlugin Plugin, string Reason)> Failed,
    int FlEntriesRemoved,
    IReadOnlyList<string> FlFilesLeft,
    IReadOnlyList<LockingApp> Lockers)
{
    public bool BlockedByLockers => Lockers.Count > 0;
}

/// <summary>Deletes plug-ins and their FL Studio registrations. Order matters: the plug-in goes first, and only once it
/// is really gone are its entries removed from FL Studio's Installed list and favorites, so FL never loses the entry
/// of a plug-in that is still on disk. Only paths the scanner found inside a plug-in folder, and database files inside
/// an FL Studio plug-in database, are ever removed.</summary>
public sealed class PluginRemovalService(IFileRemover remover, ILockInspector locks, Log log)
{
    public static RemovalPlan Plan(IReadOnlyList<InstalledPlugin> plugins, FlStudioDatabase db) =>
        new(plugins, plugins.ToDictionary(p => p.Path, p => db.For(p.Path), StringComparer.OrdinalIgnoreCase));

    public async Task<RemovalResult> ExecuteAsync(RemovalPlan plan, CancellationToken ct = default)
    {
        var failed = new List<(InstalledPlugin, string)>();
        var candidates = new List<InstalledPlugin>();
        foreach (var p in plan.Plugins)
        {
            if (!IsSafePluginPath(p)) failed.Add((p, "it is not inside a plug-in folder"));
            else candidates.Add(p);
        }

        // a DAW that has the plug-in loaded keeps its files open: say which one, change nothing
        var lockers = locks.FindLockers(candidates.SelectMany(BinaryFiles).Distinct(StringComparer.OrdinalIgnoreCase).ToList());
        if (lockers.Count > 0) return new RemovalResult([], failed, 0, [], lockers);

        var existing = candidates.Where(Exists).ToList();
        if (existing.Count > 0) await remover.RemoveAsync(existing.Select(p => p.Path).ToList(), ct).ConfigureAwait(false);

        var removed = new List<InstalledPlugin>();
        foreach (var p in candidates)
        {
            if (Exists(p)) { failed.Add((p, "Windows did not let it be deleted")); log.Warn($"plug-in manager: {p.Path} is still there after deletion"); }
            else { removed.Add(p); log.Info($"plug-in manager: deleted {p.FormatLabel} {p.Path}"); }
        }

        // FL Studio: Installed list and favorites, only for plug-ins that are gone
        var flFiles = removed
            .SelectMany(p => plan.FlEntries.TryGetValue(p.Path, out var e) ? e : [])
            .Where(IsSafeFlEntry)
            .SelectMany(e => e.Files)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(File.Exists)
            .ToList();
        var entryCount = removed.Sum(p => plan.FlEntries.TryGetValue(p.Path, out var e) ? e.Count(IsSafeFlEntry) : 0);
        if (flFiles.Count > 0)
        {
            try { await remover.RemoveAsync(flFiles, ct).ConfigureAwait(false); }
            catch (ElevationCancelledException) { }
        }
        var left = flFiles.Where(File.Exists).ToList();
        if (left.Count > 0) log.Warn($"plug-in manager: {left.Count} FL Studio database file(s) could not be removed");
        else if (flFiles.Count > 0) log.Info($"plug-in manager: removed {entryCount} FL Studio database entr{(entryCount == 1 ? "y" : "ies")}");
        return new RemovalResult(removed, failed, left.Count == 0 ? entryCount : 0, left, []);
    }

    private static bool Exists(InstalledPlugin p) => p.IsBundle ? Directory.Exists(p.Path) : File.Exists(p.Path);

    /// <summary>The path is strictly inside the folder it was found in and still names a plug-in of its format.</summary>
    internal static bool IsSafePluginPath(InstalledPlugin p)
    {
        try
        {
            var path = Path.GetFullPath(p.Path).TrimEnd('\\', '/');
            var root = Path.GetFullPath(p.Root).TrimEnd('\\', '/');
            if (path.Length <= root.Length + 1 || !path.StartsWith(root, StringComparison.OrdinalIgnoreCase) || path[root.Length] is not ('\\' or '/')) return false;
            if (Path.GetPathRoot(path) is { } drive && string.Equals(drive.TrimEnd('\\', '/'), path, StringComparison.OrdinalIgnoreCase)) return false;
            var ext = p.Format switch
            {
                PluginFormat.Vst3 => ".vst3",
                PluginFormat.Aax => ".aaxplugin",
                _ => ".dll",
            };
            return path.EndsWith(ext, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return false; }
    }

    internal static bool IsSafeFlEntry(FlEntry e) =>
        e.Files.All(f =>
        {
            var full = Path.GetFullPath(f);
            var db = Path.GetFullPath(e.Database).TrimEnd('\\', '/');
            return full.StartsWith(db, StringComparison.OrdinalIgnoreCase) && full.Length > db.Length + 1 && full[db.Length] is '\\' or '/'
                   && (full.EndsWith(".nfo", StringComparison.OrdinalIgnoreCase) || full.EndsWith(".fst", StringComparison.OrdinalIgnoreCase) || full.EndsWith(".png", StringComparison.OrdinalIgnoreCase));
        });

    /// <summary>The files a host holds open while the plug-in is loaded.</summary>
    private static IEnumerable<string> BinaryFiles(InstalledPlugin p)
    {
        if (!p.IsBundle) return [p.Path];
        try
        {
            return Directory.EnumerateFiles(Path.Combine(p.Path, "Contents"), "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true })
                .Where(f => f.EndsWith(".vst3", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".aaxplugin", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                .Take(32).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
    }
}
