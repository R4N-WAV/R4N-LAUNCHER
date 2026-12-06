using R4N.Launcher.Core.Platform;

namespace R4N.Launcher.Core.Operations;

public enum InstallerOutcome { Success, InUse, Cancelled, Failed }

/// <summary>The launcher's fixed, tested adapters for the installer families R4N products use. The catalog
/// only selects a family by name; arguments, exit-code meanings and uninstaller rules live here.</summary>
public abstract class InstallerAdapter
{
    public abstract string Family { get; }
    public abstract IReadOnlyList<string> InstallArguments(string logFile);
    public abstract InstallerOutcome Interpret(int exitCode);
    public abstract string Describe(int exitCode);

    /// <summary>Executable and arguments to remove the product quietly. <paramref name="latestInstaller"/> is a
    /// verified installer of the product, used when the installed uninstaller has no quiet mode.</summary>
    public abstract (string Exe, IReadOnlyList<string> Args) Uninstaller(UninstallEntry record, string? latestInstaller, string logFile);

    public static InstallerAdapter For(string family) => family switch
    {
        "inno" => new InnoAdapter(),
        "nsis" => new NsisAdapter(),
        "xsetup" => new XSetupAdapter(),
        _ => throw new NotSupportedException($"installer family '{family}' is not supported by this launcher"),
    };

    /// <summary>Test hook only: extra folders accepted besides Program Files.</summary>
    internal static List<string> ExtraUninstallerRoots { get; } = [];

    /// <summary>The executable at the start of an UninstallString, accepted only inside Program Files.</summary>
    public static string UninstallerPath(string? uninstallString) => UninstallerPathFor(uninstallString, ExtraUninstallerRoots);

    internal static string UninstallerPathFor(string? uninstallString, IEnumerable<string> extraRoots)
    {
        if (string.IsNullOrWhiteSpace(uninstallString)) throw new InvalidOperationException("the product has no uninstaller registered");
        var s = uninstallString.Trim();
        string exe;
        if (s.StartsWith('"'))
        {
            var end = s.IndexOf('"', 1);
            if (end < 0) throw new InvalidOperationException("malformed uninstall command");
            exe = s[1..end];
        }
        else
        {
            var idx = s.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            if (idx < 0) throw new InvalidOperationException("malformed uninstall command");
            exe = s[..(idx + 4)];
        }
        var full = Path.GetFullPath(exe);
        var allowed = new[]
        {
            Environment.GetEnvironmentVariable("ProgramW6432"), Environment.GetEnvironmentVariable("ProgramFiles"),
            Environment.GetEnvironmentVariable("ProgramFiles(x86)"),
        }.Where(p => !string.IsNullOrEmpty(p)).Concat(extraRoots).Select(p => Path.GetFullPath(p!).TrimEnd('\\') + "\\");
        if (OperatingSystem.IsWindows() && !allowed.Any(a => full.StartsWith(a, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException($"the registered uninstaller is outside Program Files ({full}); remove the product from Windows Settings > Apps");
        if (!File.Exists(full)) throw new FileNotFoundException("the registered uninstaller is missing", full);
        return full;
    }
}

/// <summary>Inno Setup 6. Exit codes: https://jrsoftware.org/ishelp/index.php?topic=setupexitcodes</summary>
public sealed class InnoAdapter : InstallerAdapter
{
    public override string Family => "inno";
    // /NOCLOSEAPPLICATIONS: a DAW is never closed for the producer; a locked plug-in makes setup stop (code 7)
    public override IReadOnlyList<string> InstallArguments(string logFile) =>
        ["/VERYSILENT", "/SUPPRESSMSGBOXES", "/NORESTART", "/SP-", "/NOCLOSEAPPLICATIONS", "/NORESTARTAPPLICATIONS", $"/LOG={logFile}"];

    public override InstallerOutcome Interpret(int code) => code switch
    {
        0 => InstallerOutcome.Success,
        7 or 8 => InstallerOutcome.InUse,      // PrepareToInstall refused: R4N scripts do this when the plug-in is loaded
        2 or 5 => InstallerOutcome.Cancelled,
        _ => InstallerOutcome.Failed,
    };

    public override string Describe(int code) => code switch
    {
        0 => "completed",
        1 => "setup could not start (code 1)",
        2 or 5 => "setup was cancelled before it changed anything",
        3 => "setup failed while preparing (code 3)",
        4 => "setup failed during installation and rolled back (code 4)",
        6 => "setup was stopped (code 6)",
        7 or 8 => "the plug-in is in use (a DAW has it loaded)",
        _ => $"setup returned code {code}",
    };

    public override (string, IReadOnlyList<string>) Uninstaller(UninstallEntry record, string? latestInstaller, string logFile) =>
        (UninstallerPath(record.UninstallString), ["/VERYSILENT", "/SUPPRESSMSGBOXES", "/NORESTART", $"/LOG={logFile}"]);
}

/// <summary>NSIS (Cry). /S runs silently; the R4N script aborts (code 2) when the bundle is in use.</summary>
public sealed class NsisAdapter : InstallerAdapter
{
    public override string Family => "nsis";
    public override IReadOnlyList<string> InstallArguments(string logFile) => ["/S"];
    public override InstallerOutcome Interpret(int code) => code switch
    {
        0 => InstallerOutcome.Success,
        1 => InstallerOutcome.Cancelled,
        2 => InstallerOutcome.InUse,
        _ => InstallerOutcome.Failed,
    };
    public override string Describe(int code) => code switch
    {
        0 => "completed",
        1 => "setup was cancelled",
        2 => "setup stopped: the plug-in is in use or could not be replaced (the previous version was kept)",
        _ => $"setup returned code {code}",
    };
    public override (string, IReadOnlyList<string>) Uninstaller(UninstallEntry record, string? latestInstaller, string logFile) =>
        (UninstallerPath(record.QuietUninstallString ?? record.UninstallString), ["/S"]);
}

/// <summary>X Setup (JUCE). --quiet-install / --quiet-uninstall from X 1.0.0; older X uninstallers only open
/// their wizard, so removal always uses a verified current X Setup.</summary>
public sealed class XSetupAdapter : InstallerAdapter
{
    public override string Family => "xsetup";
    public override IReadOnlyList<string> InstallArguments(string logFile) => ["--quiet-install", "allusers", "--log", logFile];
    public override InstallerOutcome Interpret(int code) => code == 0 ? InstallerOutcome.Success : InstallerOutcome.Failed;
    public override string Describe(int code) => code == 0 ? "completed" : $"X Setup reported a failure (code {code}); see its log";
    public override (string, IReadOnlyList<string>) Uninstaller(UninstallEntry record, string? latestInstaller, string logFile) =>
        (latestInstaller ?? throw new InvalidOperationException("a verified X Setup is needed to remove X"),
         ["--quiet-uninstall", record.Hive.StartsWith("HKCU", StringComparison.Ordinal) ? "user" : "allusers", "--log", logFile]);
}
