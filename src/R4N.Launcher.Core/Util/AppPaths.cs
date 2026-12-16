namespace R4N.Launcher.Core.Util;

/// <summary>Where the launcher keeps its data. Everything per user lives under %LocalAppData%\4 Audio\Launcher
/// (catalog cache, packages, prompts, settings, logs); uninstalling the launcher leaves it in place. The vendor folder
/// follows 4 UI KIT tokens/brand.json; data an R4N Launcher left in %LocalAppData%\R4N\Launcher is moved over once.</summary>
public sealed class AppPaths
{
    public string Root { get; }
    public string CatalogCache => Dir("catalog");
    public string Packages => Dir("packages");
    public string Images => Dir("images");
    public string Staging => Dir("staging");
    public string Logs => Dir("logs");
    public string Receipts => Dir("receipts");
    public string PromptsDatabase => Path.Combine(Root, "prompts.db");
    public string SettingsFile => Path.Combine(Root, "settings.json");
    public string JournalFile => Path.Combine(Root, "operation.json");
    public string Preserved { get; }

    public AppPaths(string? root = null, string? preserved = null)
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        Root = root ?? MoveFromR4N(Path.Combine(local, Vendor, "Launcher"), Path.Combine(local, "R4N", "Launcher"));
        Directory.CreateDirectory(Root);
        Preserved = preserved ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), Vendor, "Launcher", "Preserved files");
    }

    /// <summary>The vendor folder name (4 UI KIT tokens/brand.json vendorFolder).</summary>
    public const string Vendor = "4 Audio";

    /// <summary>The machine-wide receipts folder, %ProgramData%\4 Audio\Launcher\receipts (moved from R4N\Launcher once).</summary>
    public static string MachineReceipts()
    {
        var common = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        return MoveFromR4N(Path.Combine(common, Vendor, "Launcher", "receipts"), Path.Combine(common, "R4N", "Launcher", "receipts"));
    }

    /// <summary>Returns the folder to use: <paramref name="current"/>, after moving <paramref name="legacy"/> there when
    /// only the legacy folder exists. If the move cannot be made (in use, no permission), the legacy folder is used
    /// unchanged, so nothing is ever lost or split. An empty legacy parent ("R4N") is removed after the move.</summary>
    public static string MoveFromR4N(string current, string legacy)
    {
        if (Directory.Exists(current) || !Directory.Exists(legacy)) return current;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(current)!);
            Directory.Move(legacy, current);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return legacy; }
        try
        {
            var parent = Path.GetDirectoryName(legacy)!;
            if (Directory.Exists(parent) && !Directory.EnumerateFileSystemEntries(parent).Any()) Directory.Delete(parent);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return current;
    }

    private string Dir(string name)
    {
        var d = Path.Combine(Root, name);
        Directory.CreateDirectory(d);
        return d;
    }
}

public static class AtomicFile
{
    /// <summary>Write to a temp file in the same folder, flush to disk, then replace: a crash leaves the old or the new file.</summary>
    public static void WriteAllBytes(string path, ReadOnlySpan<byte> data)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(path))!;
        Directory.CreateDirectory(dir);
        var tmp = Path.Combine(dir, $".{Path.GetFileName(path)}.{Guid.NewGuid():N}.tmp");
        try
        {
            using (var fs = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            {
                fs.Write(data);
                fs.Flush(true);
            }
            File.Move(tmp, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(tmp)) File.Delete(tmp);
        }
    }

    public static void WriteAllText(string path, string text) => WriteAllBytes(path, System.Text.Encoding.UTF8.GetBytes(text));
}

/// <summary>Plain text log, a few hundred KB at most (two rotating files). Never receives prompt text.</summary>
public sealed class Log
{
    private readonly string _file;
    private readonly Lock _gate = new();
    public static Log Null { get; } = new(null);

    public Log(string? folder)
    {
        _file = folder is null ? "" : Path.Combine(folder, "launcher.log");
    }

    public void Info(string message) => Write("INFO", message);
    public void Warn(string message) => Write("WARN", message);
    public void Error(string message, Exception? ex = null) => Write("ERROR", ex is null ? message : $"{message}: {ex}");

    private void Write(string level, string message)
    {
        if (_file.Length == 0) return;
        lock (_gate)
        {
            try
            {
                var fi = new FileInfo(_file);
                if (fi.Exists && fi.Length > 256 * 1024) File.Move(_file, _file + ".1", overwrite: true);
                File.AppendAllText(_file, $"{DateTimeOffset.UtcNow:yyyy-MM-dd HH:mm:ss}Z {level} {(level == "ERROR" ? message : message.ReplaceLineEndings(" "))}{Environment.NewLine}");
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
