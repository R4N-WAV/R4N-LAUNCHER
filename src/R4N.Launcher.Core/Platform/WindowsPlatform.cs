using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace R4N.Launcher.Core.Platform;

[SupportedOSPlatform("windows")]
public sealed class WindowsUninstallRegistry : IUninstallRegistry
{
    private const string Uninstall = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\";

    public UninstallEntry? Find(string keyName)
    {
        foreach (var (hive, view, label) in new[]
                 {
                     (RegistryHive.LocalMachine, RegistryView.Registry64, "HKLM"),
                     (RegistryHive.LocalMachine, RegistryView.Registry32, "HKLM (32-bit)"),
                     (RegistryHive.CurrentUser, RegistryView.Default, "HKCU"),
                 })
        {
            using var root = RegistryKey.OpenBaseKey(hive, view);
            using var key = root.OpenSubKey(Uninstall + keyName);
            if (key is null) continue;
            string? S(string n) => key.GetValue(n) as string;
            return new UninstallEntry(keyName, label, S("DisplayName"), S("DisplayVersion"), S("InstallLocation"),
                                      S("UninstallString"), S("QuietUninstallString"), S("Publisher"));
        }
        return null;
    }
}

[SupportedOSPlatform("windows")]
public sealed class WindowsVst3Locations(Func<IReadOnlyList<string>> customFolders) : IVst3Locations
{
    public string SystemRoot { get; } = Path.Combine(
        Environment.GetEnvironmentVariable("CommonProgramW6432") is { Length: > 0 } c ? c : Environment.GetFolderPath(Environment.SpecialFolder.CommonProgramFiles), "VST3");

    public string UserRoot { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Common", "VST3");

    public IReadOnlyList<string> AllRoots =>
        new[] { SystemRoot, UserRoot }.Concat(customFolders()).Select(Path.GetFullPath)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
}

[SupportedOSPlatform("windows")]
public sealed class WindowsInstallerRunner : IInstallerRunner
{
    private const int ErrorCancelled = 1223;

    public async Task<int> RunElevatedAsync(string exe, IReadOnlyList<string> arguments, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute = true,     // required for the "runas" verb (UAC)
            Verb = "runas",
            WorkingDirectory = Path.GetDirectoryName(exe)!,
            WindowStyle = ProcessWindowStyle.Hidden,
            Arguments = PasteArguments(arguments),
        };
        Process? p;
        try { p = Process.Start(psi); }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ErrorCancelled) { throw new ElevationCancelledException(); }
        if (p is null) throw new InvalidOperationException("the installer did not start");
        using (p)
        {
            // an installer is never killed half-way: cancellation is honoured before it starts, not during
            await p.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
            return p.ExitCode;
        }
    }

    /// <summary>Windows command-line quoting (CommandLineToArgvW rules).</summary>
    internal static string PasteArguments(IReadOnlyList<string> args) => string.Join(' ', args.Select(Quote));

    internal static string Quote(string a)
    {
        if (a.Length > 0 && a.IndexOfAny([' ', '\t', '"']) < 0) return a;
        var sb = new System.Text.StringBuilder("\"");
        var slashes = 0;
        foreach (var ch in a)
        {
            if (ch == '\\') { slashes++; continue; }
            if (ch == '"') { sb.Append('\\', slashes * 2 + 1).Append('"'); slashes = 0; continue; }
            sb.Append('\\', slashes).Append(ch); slashes = 0;
        }
        return sb.Append('\\', slashes * 2).Append('"').ToString();
    }
}

/// <summary>Windows Restart Manager: which applications hold the plug-in files open (for example the DAW).
/// The launcher only reports them; closing the DAW stays with the producer.</summary>
[SupportedOSPlatform("windows")]
public sealed class RestartManagerLockInspector : ILockInspector
{
    public IReadOnlyList<LockingApp> FindLockers(IReadOnlyList<string> files)
    {
        var existing = files.Where(File.Exists).Take(64).ToArray();
        if (existing.Length == 0) return [];
        var key = new char[33];
        if (RmStartSession(out var session, 0, key) != 0) return [];
        try
        {
            if (RmRegisterResources(session, (uint)existing.Length, existing, 0, null, 0, null) != 0) return [];
            uint needed = 0, count = 0, reasons = 0;
            var r = RmGetList(session, out needed, ref count, null, ref reasons);
            if (r != ErrorMoreData && r != 0) return [];
            if (needed == 0) return [];
            var infos = new RM_PROCESS_INFO[needed];
            count = needed;
            if (RmGetList(session, out needed, ref count, infos, ref reasons) != 0) return [];
            return infos.Take((int)count)
                .Select(i => new LockingApp(i.Process.dwProcessId, string.IsNullOrWhiteSpace(i.strAppName) ? $"process {i.Process.dwProcessId}" : i.strAppName))
                .DistinctBy(x => x.ProcessId).ToList();
        }
        finally
        {
            RmEndSession(session);
        }
    }

    private const int ErrorMoreData = 234;

    [StructLayout(LayoutKind.Sequential)]
    private struct RM_UNIQUE_PROCESS { public int dwProcessId; public System.Runtime.InteropServices.ComTypes.FILETIME ProcessStartTime; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct RM_PROCESS_INFO
    {
        public RM_UNIQUE_PROCESS Process;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string strAppName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string strServiceShortName;
        public int ApplicationType;
        public uint AppStatus;
        public uint TSSessionId;
        [MarshalAs(UnmanagedType.Bool)] public bool bRestartable;
    }

    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    private static extern int RmStartSession(out uint pSessionHandle, int dwSessionFlags, char[] strSessionKey);
    [DllImport("rstrtmgr.dll")]
    private static extern int RmEndSession(uint pSessionHandle);
    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    private static extern int RmRegisterResources(uint pSessionHandle, uint nFiles, string[] rgsFilenames, uint nApplications,
                                                  RM_UNIQUE_PROCESS[]? rgApplications, uint nServices, string[]? rgsServiceNames);
    [DllImport("rstrtmgr.dll")]
    private static extern int RmGetList(uint dwSessionHandle, out uint pnProcInfoNeeded, ref uint pnProcInfo,
                                        [In, Out] RM_PROCESS_INFO[]? rgAffectedApps, ref uint lpdwRebootReasons);
}

[SupportedOSPlatform("windows")]
public sealed class WindowsSystemInfo : ISystemInfo
{
    public int WindowsBuild => Environment.OSVersion.Version.Build;

    public long FreeBytes(string path)
    {
        try { return new DriveInfo(Path.GetPathRoot(Path.GetFullPath(path))!).AvailableFreeSpace; }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException) { return long.MaxValue; }
    }
}
