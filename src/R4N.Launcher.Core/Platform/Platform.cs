namespace R4N.Launcher.Core.Platform;

/// <summary>An Apps &amp; Features entry (...\CurrentVersion\Uninstall\&lt;key&gt;), written by a product's installer.</summary>
public sealed record UninstallEntry(
    string KeyName,
    string Hive,
    string? DisplayName,
    string? DisplayVersion,
    string? InstallLocation,
    string? UninstallString,
    string? QuietUninstallString,
    string? Publisher);

public interface IUninstallRegistry
{
    /// <summary>Looks the key up in HKLM (64-bit view, then 32-bit view) and HKCU.</summary>
    UninstallEntry? Find(string keyName);
}

public interface IVst3Locations
{
    /// <summary>%CommonProgramFiles%\VST3 for a 64-bit host (C:\Program Files\Common Files\VST3).</summary>
    string SystemRoot { get; }
    /// <summary>%LocalAppData%\Programs\Common\VST3 (Steinberg's per-user location).</summary>
    string UserRoot { get; }
    /// <summary>System, user and any folders the producer added in Settings.</summary>
    IReadOnlyList<string> AllRoots { get; }
}

public sealed class ElevationCancelledException() : Exception("Windows permission was not given (the administrator prompt was cancelled)");

public interface IInstallerRunner
{
    /// <summary>Starts <paramref name="exe"/> with administrator rights (UAC prompt) and waits for it.
    /// Throws <see cref="ElevationCancelledException"/> if the prompt is declined.</summary>
    Task<int> RunElevatedAsync(string exe, IReadOnlyList<string> arguments, CancellationToken ct);
}

public sealed record LockingApp(int ProcessId, string Name);

public interface ILockInspector
{
    /// <summary>Applications holding any of the files open (Windows Restart Manager). Empty if none or unknown.</summary>
    IReadOnlyList<LockingApp> FindLockers(IReadOnlyList<string> files);
}

public interface ISystemInfo
{
    int WindowsBuild { get; }
    long FreeBytes(string path);
}
