namespace R4N.Launcher.Core.Util;

/// <summary>Where the launcher keeps its data. Everything per user lives under %LocalAppData%\R4N\Launcher
/// (catalog cache, packages, prompts, settings, logs); uninstalling the launcher leaves it in place.</summary>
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
        Root = root ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "R4N", "Launcher");
        Directory.CreateDirectory(Root);
        Preserved = preserved ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "4 Audio Launcher", "Preserved files");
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
