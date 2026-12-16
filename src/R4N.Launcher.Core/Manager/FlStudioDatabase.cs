using System.Text;

namespace R4N.Launcher.Core.Manager;

/// <summary>One plug-in entry in FL Studio's plug-in database: the files that share a name in one folder
/// (Name.nfo, Name.fst and, when FL made one, the Name.png thumbnail).</summary>
public sealed record FlEntry(
    string Database,
    string Stem,
    IReadOnlyList<string> Files,
    bool IsFavorite,
    string? Name,
    IReadOnlyList<string> PluginPaths)
{
    /// <summary>"Installed\Effects\VST3\Foo" or "Generators\Synth\Foo": where FL Studio shows it.</summary>
    public string RelativeName => Path.GetRelativePath(Database, Stem);
}

/// <summary>FL Studio's plug-in database ("...\Image-Line\FL Studio\Presets\Plugin database").
/// <list type="bullet">
/// <item><c>Installed\{Effects|Generators}\{VST|VST3|...}\</c>: what FL's Plugin Manager found when it last scanned
/// (FL's own register of installed plug-ins).</item>
/// <item>Every other folder (<c>Effects\</c>, <c>Generators\</c> and the categories under them): the favorites the
/// producer starred, which FL shows in its plug-in picker and browser.</item>
/// </list>
/// Each entry is a <c>.nfo</c> text file (key=value lines, the plug-in's path among them) beside a <c>.fst</c> preset.
/// An entry belongs to a plug-in when a path in its <c>.nfo</c> is the plug-in or lies inside its bundle; an entry
/// without a path in its <c>.nfo</c> is matched by the plug-in's path inside its <c>.fst</c>. A name alone never matches
/// (a VST2 and a VST3 of the same plug-in share names, and only the deleted one is removed from FL Studio).</summary>
public sealed class FlStudioDatabase
{
    private static readonly string[] EntryExtensions = [".nfo", ".fst"];
    private static readonly string[] CompanionExtensions = [".nfo", ".fst", ".png"];
    private const long MaxFst = 8 * 1024 * 1024;

    private readonly Dictionary<string, byte[]?> _fstCache = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<string> Databases { get; }
    public IReadOnlyList<FlEntry> Entries { get; }

    private FlStudioDatabase(IReadOnlyList<string> databases, IReadOnlyList<FlEntry> entries)
    {
        Databases = databases;
        Entries = entries;
    }

    public static FlStudioDatabase Empty { get; } = new([], []);

    public static FlStudioDatabase Load(IEnumerable<string> databases, CancellationToken ct = default)
    {
        var roots = databases.Where(Directory.Exists).Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var entries = new List<FlEntry>();
        foreach (var db in roots)
        {
            IEnumerable<string> files;
            try
            {
                files = Directory.EnumerateFiles(db, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint })
                    .Where(f => EntryExtensions.Any(e => f.EndsWith(e, StringComparison.OrdinalIgnoreCase))).ToList();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }

            foreach (var group in files.GroupBy(f => Path.Combine(Path.GetDirectoryName(f)!, Path.GetFileNameWithoutExtension(f)), StringComparer.OrdinalIgnoreCase))
            {
                ct.ThrowIfCancellationRequested();
                var stem = group.Key;
                var members = CompanionExtensions.Select(e => stem + e).Where(File.Exists).ToList();
                var nfo = members.FirstOrDefault(m => m.EndsWith(".nfo", StringComparison.OrdinalIgnoreCase));
                var (name, paths) = nfo is null ? (null, []) : ReadNfo(nfo);
                var rel = Path.GetRelativePath(db, stem);
                var favorite = !rel.StartsWith("Installed" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                               && !rel.StartsWith("Installed/", StringComparison.OrdinalIgnoreCase);
                entries.Add(new FlEntry(db, stem, members, favorite, name, paths));
            }
        }
        return new FlStudioDatabase(roots, entries);
    }

    /// <summary>ps_name and every value that is an absolute Windows path (ps_file_name_0=C:\...\Foo.vst3 and the like).</summary>
    internal static (string? Name, IReadOnlyList<string> Paths) ReadNfo(string nfo)
    {
        string? name = null;
        var paths = new List<string>();
        try
        {
            if (new FileInfo(nfo).Length > 1024 * 1024) return (null, []);
            foreach (var line in File.ReadAllLines(nfo))
            {
                var eq = line.IndexOf('=');
                if (eq <= 0) continue;
                var key = line[..eq].Trim();
                var value = line[(eq + 1)..].Trim().Trim('"');
                if (key.Equals("ps_name", StringComparison.OrdinalIgnoreCase)) name = value;
                if (LooksLikePath(value)) paths.Add(value);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return (name, paths);
    }

    private static bool LooksLikePath(string v) =>
        (v.Length > 3 && char.IsAsciiLetter(v[0]) && v[1] == ':' && v[2] is '\\' or '/') || v.StartsWith(@"\\", StringComparison.Ordinal) || v.StartsWith('/');

    /// <summary>The entries (Installed and favorites) that belong to the plug-in at <paramref name="pluginPath"/>.</summary>
    public IReadOnlyList<FlEntry> For(string pluginPath)
    {
        var key = Normalize(pluginPath);
        var result = new List<FlEntry>();
        foreach (var e in Entries)
        {
            if (e.PluginPaths.Count > 0)
            {
                if (e.PluginPaths.Any(p => Covers(key, Normalize(p)))) result.Add(e);
            }
            else if (e.Files.FirstOrDefault(f => f.EndsWith(".fst", StringComparison.OrdinalIgnoreCase)) is { } fst && FstMentions(fst, pluginPath))
            {
                result.Add(e);
            }
        }
        return result;
    }

    /// <summary>The referenced path is the plug-in itself or a file inside its bundle.</summary>
    internal static bool Covers(string plugin, string referenced) =>
        referenced == plugin || referenced.StartsWith(plugin + "\\", StringComparison.Ordinal);

    internal static string Normalize(string p) => p.Replace('/', '\\').TrimEnd('\\').ToLowerInvariant();

    private bool FstMentions(string fst, string pluginPath)
    {
        if (!_fstCache.TryGetValue(fst, out var bytes))
        {
            try { bytes = new FileInfo(fst).Length <= MaxFst ? File.ReadAllBytes(fst) : null; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { bytes = null; }
            _fstCache[fst] = bytes;
        }
        if (bytes is null) return false;
        var target = pluginPath.TrimEnd('\\', '/');
        // FL writes paths as ANSI/UTF-8 or UTF-16LE; compare case-insensitively and with either slash
        var texts = new[] { Encoding.UTF8.GetString(bytes), Encoding.Unicode.GetString(bytes) };
        return new[] { target, target.Replace('/', '\\'), target.Replace('\\', '/') }.Distinct()
            .Any(variant => texts.Any(t => Contains(t, variant)));
    }

    private static bool Contains(string haystack, string path)
    {
        var at = 0;
        while ((at = haystack.IndexOf(path, at, StringComparison.OrdinalIgnoreCase)) >= 0)
        {
            var end = at + path.Length;
            // the whole plug-in path, not a longer name that starts the same ("Foo.dll" must not match "Foo.dll.bak")
            if (end >= haystack.Length || haystack[end] is '\\' or '/' or '\0' or '"' or '\r' or '\n' || char.IsControl(haystack[end])) return true;
            at = end;
        }
        return false;
    }
}
