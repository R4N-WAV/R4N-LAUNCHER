using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace R4N.Launcher.Core.Manager;

public enum PluginFormat { Vst2, Vst3, Aax }

/// <summary>A folder plug-ins are installed to. <see cref="Format"/> is what the folder is for; what is found in it
/// is classified by its own extension (a VST3 bundle in a VST2 folder is still VST3).</summary>
public sealed record PluginRoot(string Path, PluginFormat Format);

/// <summary>Where plug-ins and FL Studio's plug-in database live on this machine.</summary>
public interface IPluginFolders
{
    /// <summary>The VST2, VST3 and AAX folders to scan: the standard ones that exist and those the producer added.</summary>
    IReadOnlyList<PluginRoot> Roots { get; }
    /// <summary>FL Studio "Plugin database" folders (each holds Installed\..., Generators\..., Effects\...).</summary>
    IReadOnlyList<string> FlStudioDatabases { get; }
}

/// <summary>One plug-in on disk: a VST3 or AAX bundle (a folder), a legacy single-file VST3, or a VST2 DLL.</summary>
public sealed record InstalledPlugin(
    string Path,
    PluginFormat Format,
    string Name,
    string? Vendor,
    string? Version,
    bool IsBundle,
    long SizeBytes,
    string Root,
    PeMachine Machine)
{
    public string Folder => System.IO.Path.GetDirectoryName(Path) ?? Path;
    public string FormatLabel => Format switch { PluginFormat.Vst2 => "VST2", PluginFormat.Vst3 => "VST3", _ => "AAX" };
    public bool Is32Bit => Machine == PeMachine.X86;
}

/// <summary>Finds every VST2, VST3 and AAX plug-in in the plug-in folders without loading any of them. A DLL counts as
/// a VST2 plug-in only if it exports a VST entry point (VSTPluginMain or main), so support libraries that share the
/// folder are never listed (and never offered for deletion).</summary>
public sealed class PluginScanner(IPluginFolders folders)
{
    private const int MaxDepth = 8;

    public IReadOnlyList<InstalledPlugin> Scan(CancellationToken ct = default)
    {
        var found = new Dictionary<string, InstalledPlugin>(StringComparer.OrdinalIgnoreCase);
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var root in folders.Roots)
        {
            ct.ThrowIfCancellationRequested();
            string full;
            try { full = System.IO.Path.GetFullPath(root.Path); } catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { continue; }
            if (!Directory.Exists(full)) continue;
            Walk(full, full, 0, found, visited, ct);
        }
        return found.Values.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(p => p.Format).ThenBy(p => p.Path, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static void Walk(string dir, string root, int depth, Dictionary<string, InstalledPlugin> found, HashSet<string> visited, CancellationToken ct)
    {
        if (depth > MaxDepth || !visited.Add(dir)) return;
        ct.ThrowIfCancellationRequested();
        IEnumerable<string> dirs, files;
        try
        {
            dirs = Directory.EnumerateDirectories(dir).ToList();
            files = Directory.EnumerateFiles(dir).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return; }

        foreach (var d in dirs)
        {
            if (Has(d, ".vst3")) Add(found, Bundle(d, PluginFormat.Vst3, root));
            else if (Has(d, ".aaxplugin")) Add(found, Bundle(d, PluginFormat.Aax, root));
            else Walk(d, root, depth + 1, found, visited, ct);
        }
        foreach (var f in files)
        {
            if (Has(f, ".vst3")) Add(found, SingleFile(f, PluginFormat.Vst3, root, PeFile.Read(f)));
            else if (Has(f, ".dll"))
            {
                var pe = PeFile.Read(f);
                if (pe is { IsVstPlugin: true }) Add(found, SingleFile(f, PluginFormat.Vst2, root, pe));
            }
        }
    }

    private static void Add(Dictionary<string, InstalledPlugin> found, InstalledPlugin p) => found.TryAdd(p.Path, p);

    private static bool Has(string path, string ext) => path.EndsWith(ext, StringComparison.OrdinalIgnoreCase);

    private static InstalledPlugin SingleFile(string file, PluginFormat format, string root, PeFile? pe)
    {
        var (company, version) = VersionResource(file);
        long size = 0;
        try { size = new FileInfo(file).Length; } catch (IOException) { }
        return new InstalledPlugin(file, format, System.IO.Path.GetFileNameWithoutExtension(file), company, version, false, size, root, pe?.Machine ?? PeMachine.Unknown);
    }

    private static InstalledPlugin Bundle(string dir, PluginFormat format, string root)
    {
        var stem = System.IO.Path.GetFileNameWithoutExtension(dir);
        string name = stem;
        string? vendor = null, version = null;
        if (format == PluginFormat.Vst3 && ModuleInfo(dir) is { } mi)
        {
            name = mi.Name ?? stem;
            vendor = mi.Vendor;
            version = mi.Version;
        }
        // the plug-in binary inside the bundle: its architecture, and its version resource when moduleinfo.json has none
        var binary = BundleBinary(dir, format, stem);
        var pe = binary is null ? null : PeFile.Read(binary);
        if (binary is not null && (vendor is null || version is null))
        {
            var (c, v) = VersionResource(binary);
            vendor ??= c;
            version ??= v;
        }
        return new InstalledPlugin(dir, format, name, vendor, version, true, FolderSize(dir), root, pe?.Machine ?? PeMachine.Unknown);
    }

    /// <summary>Contents\x86_64-win\Name.vst3 (VST3) or Contents\x64\Name.aaxplugin (AAX); falls back to 32-bit and any binary.</summary>
    internal static string? BundleBinary(string dir, PluginFormat format, string stem)
    {
        var contents = System.IO.Path.Combine(dir, "Contents");
        var ext = format == PluginFormat.Aax ? ".aaxplugin" : ".vst3";
        var archs = format == PluginFormat.Aax ? new[] { "x64", "Win32" } : new[] { "x86_64-win", "arm64x-win", "arm64ec-win", "x86-win" };
        foreach (var a in archs)
        {
            var p = System.IO.Path.Combine(contents, a, stem + ext);
            if (File.Exists(p)) return p;
        }
        try
        {
            return Directory.Exists(contents)
                ? Directory.EnumerateFiles(contents, "*" + ext, SearchOption.AllDirectories).FirstOrDefault()
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    private sealed record ModuleInfoData(string? Name, string? Vendor, string? Version);

    /// <summary>VST3 SDK 3.7+ bundles describe themselves in Contents\Resources\moduleinfo.json (JSON5-ish).</summary>
    private static ModuleInfoData? ModuleInfo(string dir)
    {
        foreach (var rel in new[] { System.IO.Path.Combine("Contents", "Resources", "moduleinfo.json"), System.IO.Path.Combine("Contents", "moduleinfo.json") })
        {
            var f = System.IO.Path.Combine(dir, rel);
            try
            {
                if (!File.Exists(f) || new FileInfo(f).Length > 1024 * 1024) continue;
                using var doc = JsonDocument.Parse(File.ReadAllText(f), new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
                var r = doc.RootElement;
                string? S(JsonElement e, string n) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s ? s.Trim() : null;
                var vendor = r.TryGetProperty("Factory Info", out var fi) ? S(fi, "Vendor") : null;
                if (vendor is null && r.TryGetProperty("Classes", out var cls) && cls.ValueKind == JsonValueKind.Array)
                    vendor = cls.EnumerateArray().Select(c => S(c, "Vendor")).FirstOrDefault(v => v is not null);
                return new ModuleInfoData(S(r, "Name"), vendor, S(r, "Version"));
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { }
        }
        return null;
    }

    private static (string? Company, string? Version) VersionResource(string file)
    {
        if (!OperatingSystem.IsWindows()) return (null, null);
        try
        {
            var v = FileVersionInfo.GetVersionInfo(file);
            var company = string.IsNullOrWhiteSpace(v.CompanyName) ? null : v.CompanyName.Trim();
            var version = string.IsNullOrWhiteSpace(v.ProductVersion) ? (string.IsNullOrWhiteSpace(v.FileVersion) ? null : v.FileVersion) : v.ProductVersion;
            return (company, version?.Trim());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FileNotFoundException) { return (null, null); }
    }

    internal static long FolderSize(string dir)
    {
        long total = 0;
        try
        {
            foreach (var f in new DirectoryInfo(dir).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint }))
                total += f.Length;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return total;
    }
}

public enum PeMachine { Unknown, X86, X64, Arm64 }

/// <summary>The few facts the scanner needs from a Windows DLL, read from its headers and export table only
/// (the DLL is never loaded): the CPU it is built for, and whether it exports a VST2 entry point.</summary>
public sealed record PeFile(PeMachine Machine, IReadOnlyList<string> Exports)
{
    public bool IsVstPlugin => Exports.Any(e => e is "VSTPluginMain" or "main" or "VstPluginMain" or "main_plugin");

    public static PeFile? Read(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var r = new BinaryReader(fs);
            if (fs.Length < 0x40 || r.ReadUInt16() != 0x5A4D) return null;            // "MZ"
            fs.Position = 0x3C;
            var peOffset = r.ReadInt32();
            if (peOffset <= 0 || peOffset > fs.Length - 24) return null;
            fs.Position = peOffset;
            if (r.ReadUInt32() != 0x00004550) return null;                              // "PE\0\0"
            var machine = r.ReadUInt16() switch { 0x14c => PeMachine.X86, 0x8664 => PeMachine.X64, 0xAA64 => PeMachine.Arm64, _ => PeMachine.Unknown };
            var sections = r.ReadUInt16();
            fs.Position += 12;
            var optSize = r.ReadUInt16();
            fs.Position += 2;
            var optStart = fs.Position;
            var magic = r.ReadUInt16();
            var dirOffset = magic switch { 0x10b => 96, 0x20b => 112, _ => -1 };
            if (dirOffset < 0 || optSize < dirOffset + 8) return new PeFile(machine, []);
            fs.Position = optStart + dirOffset;
            var exportRva = r.ReadUInt32();
            var exportSize = r.ReadUInt32();
            fs.Position = optStart + optSize;
            var table = new List<(uint Va, uint VSize, uint Raw, uint RawSize)>();
            for (var i = 0; i < sections && i < 96; i++)
            {
                fs.Position += 8;                                                       // name
                var vsize = r.ReadUInt32();
                var va = r.ReadUInt32();
                var rawSize = r.ReadUInt32();
                var raw = r.ReadUInt32();
                fs.Position += 16;
                table.Add((va, vsize, raw, rawSize));
            }
            long Offset(uint rva)
            {
                foreach (var s in table)
                    if (rva >= s.Va && rva < s.Va + Math.Max(s.VSize, s.RawSize)) return (long)rva - s.Va + s.Raw;
                return -1;
            }
            if (exportRva == 0 || exportSize == 0) return new PeFile(machine, []);
            var exp = Offset(exportRva);
            if (exp < 0 || exp + 40 > fs.Length) return new PeFile(machine, []);
            fs.Position = exp + 24;
            var count = r.ReadUInt32();
            fs.Position = exp + 32;
            var namesOffset = Offset(r.ReadUInt32());
            if (namesOffset < 0) return new PeFile(machine, []);
            var names = new List<string>();
            for (var i = 0u; i < count && i < 8192; i++)
            {
                fs.Position = namesOffset + i * 4;
                var at = Offset(r.ReadUInt32());
                if (at < 0 || at >= fs.Length) continue;
                fs.Position = at;
                var sb = new StringBuilder();
                for (int b; (b = fs.ReadByte()) > 0 && sb.Length < 256;) sb.Append((char)b);
                names.Add(sb.ToString());
            }
            return new PeFile(machine, names);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or EndOfStreamException) { return null; }
    }
}
