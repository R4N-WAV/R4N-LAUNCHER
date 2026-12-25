using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using Microsoft.Win32;
using R4N.Launcher.Core.Manager;

namespace R4N.Launcher.Core.Platform;

/// <summary>The plug-in folders of a Windows PC: VST3 (system, per-user, 32-bit, and the ones added in Settings), VST2
/// (the path the VST registry key names, the folders installers commonly use, and the ones added in Settings) and AAX
/// (Avid's fixed folder). FL Studio's plug-in database: the folder set in Settings, else the default user data folder.</summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsPluginFolders(IVst3Locations vst3, Func<IReadOnlyList<string>> customVst2, Func<string?> flDatabase) : IPluginFolders
{
    public IReadOnlyList<PluginRoot> Roots
    {
        get
        {
            var pf = Env("ProgramW6432") ?? Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            var pf86 = Env("ProgramFiles(x86)") ?? Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            var cpf = Env("CommonProgramW6432") ?? Path.Combine(pf, "Common Files");
            var cpf86 = Env("CommonProgramFiles(x86)") ?? Path.Combine(pf86, "Common Files");

            var roots = new List<PluginRoot>();
            roots.AddRange(vst3.AllRoots.Select(r => new PluginRoot(r, PluginFormat.Vst3)));
            roots.Add(new PluginRoot(Path.Combine(cpf86, "VST3"), PluginFormat.Vst3));

            foreach (var reg in RegistryVst2Paths()) roots.Add(new PluginRoot(reg, PluginFormat.Vst2));
            foreach (var basePf in new[] { pf, pf86 })
            {
                roots.Add(new PluginRoot(Path.Combine(basePf, "VSTPlugins"), PluginFormat.Vst2));
                roots.Add(new PluginRoot(Path.Combine(basePf, "VstPlugins"), PluginFormat.Vst2));
                roots.Add(new PluginRoot(Path.Combine(basePf, "Steinberg", "VSTPlugins"), PluginFormat.Vst2));
                roots.Add(new PluginRoot(Path.Combine(basePf, "Common Files", "VST2"), PluginFormat.Vst2));
                roots.Add(new PluginRoot(Path.Combine(basePf, "Common Files", "Steinberg", "VST2"), PluginFormat.Vst2));
            }
            roots.AddRange(customVst2().Select(f => new PluginRoot(f, PluginFormat.Vst2)));

            roots.Add(new PluginRoot(Path.Combine(cpf, "Avid", "Audio", "Plug-Ins"), PluginFormat.Aax));
            roots.Add(new PluginRoot(Path.Combine(cpf86, "Avid", "Audio", "Plug-Ins"), PluginFormat.Aax));

            return roots.Where(r => Directory.Exists(r.Path))
                .Select(r => r with { Path = Path.GetFullPath(r.Path).TrimEnd('\\') })
                .DistinctBy(r => r.Path, StringComparer.OrdinalIgnoreCase)
                .Where(r => !IsTooBroad(r.Path))
                .ToList();
        }
    }

    public IReadOnlyList<string> FlStudioDatabases
    {
        get
        {
            var list = new List<string>();
            if (flDatabase() is { Length: > 0 } custom) list.Add(custom);
            var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            var imageLine = Path.Combine(docs, "Image-Line");
            // FL Studio 20 and later: Documents\Image-Line\FL Studio\Presets\Plugin database (some versions use "FL Studio 2x")
            if (Directory.Exists(imageLine))
            {
                try
                {
                    foreach (var d in Directory.EnumerateDirectories(imageLine, "FL Studio*"))
                        list.Add(Path.Combine(d, "Presets", "Plugin database"));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
            // FL Studio 12 and earlier kept it in the program folder
            foreach (var basePf in new[] { Env("ProgramW6432"), Env("ProgramFiles(x86)") })
            {
                if (basePf is null) continue;
                var il = Path.Combine(basePf, "Image-Line");
                if (!Directory.Exists(il)) continue;
                try
                {
                    foreach (var d in Directory.EnumerateDirectories(il, "FL Studio*"))
                        list.Add(Path.Combine(d, "Data", "Patches", "Plugin database"));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
            return list.Where(Directory.Exists).Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }
    }

    private static string? Env(string name) => Environment.GetEnvironmentVariable(name) is { Length: > 0 } v ? v : null;

    /// <summary>The VSTPluginsPath value hosts and installers share (HKLM\SOFTWARE\VST, both registry views, and HKCU).</summary>
    private static IEnumerable<string> RegistryVst2Paths()
    {
        var result = new List<string>();
        foreach (var (hive, view) in new[] { (RegistryHive.LocalMachine, RegistryView.Registry64), (RegistryHive.LocalMachine, RegistryView.Registry32), (RegistryHive.CurrentUser, RegistryView.Default) })
        {
            try
            {
                using var root = RegistryKey.OpenBaseKey(hive, view);
                using var key = root.OpenSubKey(@"SOFTWARE\VST");
                if (key?.GetValue("VSTPluginsPath") is string { Length: > 0 } p) result.Add(Environment.ExpandEnvironmentVariables(p));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        }
        return result;
    }

    /// <summary>A drive root, Program Files or Common Files itself would make every DLL on the PC a candidate.</summary>
    private static bool IsTooBroad(string path)
    {
        if (Path.GetPathRoot(path) is { } r && string.Equals(r.TrimEnd('\\'), path, StringComparison.OrdinalIgnoreCase)) return true;
        var broad = new[]
        {
            Env("ProgramW6432"), Env("ProgramFiles(x86)"), Env("CommonProgramW6432"), Env("CommonProgramFiles(x86)"),
            Environment.GetFolderPath(Environment.SpecialFolder.Windows), Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        };
        return broad.Any(b => b is { Length: > 0 } && string.Equals(Path.GetFullPath(b).TrimEnd('\\'), path, StringComparison.OrdinalIgnoreCase));
    }
}

/// <summary>Moves files and folders to the Recycle Bin (so a deletion can be undone from there). What the producer's
/// account may not delete (plug-ins in Program Files) is retried once with administrator rights: one Windows prompt
/// for the whole batch, running Windows PowerShell with the paths in the encoded command (no file another program
/// could change in between).</summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsRecycleBinRemover(IInstallerRunner elevated) : IFileRemover
{
    public async Task RemoveAsync(IReadOnlyList<string> paths, CancellationToken ct)
    {
        foreach (var p in paths) Recycle(p);
        var left = paths.Where(p => Directory.Exists(p) || File.Exists(p)).ToList();
        if (left.Count == 0) return;
        ct.ThrowIfCancellationRequested();
        var ps = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
        foreach (var chunk in Chunks(left))
            await elevated.RunElevatedAsync(ps, ["-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-EncodedCommand", Encode(Script(chunk))], ct).ConfigureAwait(false);
    }

    internal static string Script(IEnumerable<string> paths)
    {
        var list = string.Join(",", paths.Select(p => "'" + p.Replace("'", "''") + "'"));
        return "Add-Type -AssemblyName Microsoft.VisualBasic\n" +
               "foreach ($p in @(" + list + ")) { try {\n" +
               "  if (Test-Path -LiteralPath $p -PathType Container) { [Microsoft.VisualBasic.FileIO.FileSystem]::DeleteDirectory($p, 'OnlyErrorDialogs', 'SendToRecycleBin') }\n" +
               "  elseif (Test-Path -LiteralPath $p) { [Microsoft.VisualBasic.FileIO.FileSystem]::DeleteFile($p, 'OnlyErrorDialogs', 'SendToRecycleBin') }\n" +
               "} catch { } }\n";
    }

    private static string Encode(string script) => Convert.ToBase64String(Encoding.Unicode.GetBytes(script));

    /// <summary>A command line holds 32,767 characters; the encoded script is about 2.7 times its text.</summary>
    private static IEnumerable<List<string>> Chunks(List<string> paths)
    {
        var chunk = new List<string>();
        var length = 0;
        foreach (var p in paths)
        {
            if (chunk.Count > 0 && length + p.Length > 8000) { yield return chunk; chunk = []; length = 0; }
            chunk.Add(p);
            length += p.Length + 4;
        }
        if (chunk.Count > 0) yield return chunk;
    }

    /// <summary>SHFileOperation with undo (Recycle Bin), no confirmation, no progress and no error UI: an item that cannot
    /// be removed stays where it is and is retried elevated.</summary>
    private static void Recycle(string path)
    {
        if (!Directory.Exists(path) && !File.Exists(path)) return;
        var op = new SHFILEOPSTRUCT
        {
            wFunc = FO_DELETE,
            pFrom = Path.GetFullPath(path) + "\0\0",
            fFlags = FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_SILENT | FOF_NOERRORUI | FOF_NOCONFIRMMKDIR,
        };
        _ = SHFileOperation(ref op);
    }

    private const uint FO_DELETE = 3;
    private const ushort FOF_SILENT = 0x4, FOF_NOCONFIRMATION = 0x10, FOF_ALLOWUNDO = 0x40, FOF_NOCONFIRMMKDIR = 0x200, FOF_NOERRORUI = 0x400;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEOPSTRUCT
    {
        public IntPtr hwnd;
        public uint wFunc;
        public string pFrom;
        public string? pTo;
        public ushort fFlags;
        [MarshalAs(UnmanagedType.Bool)] public bool fAnyOperationsAborted;
        public IntPtr hNameMappings;
        public string? lpszProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperation(ref SHFILEOPSTRUCT op);
}
