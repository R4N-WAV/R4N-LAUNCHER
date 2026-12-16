using System.Text.Json;
using R4N.Launcher.Core.Catalog;
using R4N.Launcher.Core.Util;

namespace R4N.Launcher.Core.Operations;

/// <summary>What the launcher installed and last verified. The product's installer stays the owner of the
/// files; the receipt records which build it put there (for repair) and when it was last checked.</summary>
public sealed record Receipt(
    string ProductId, string Version, string BuildId, string InstallerSha256, string Family, string UninstallKey,
    string BundlePath, string ManifestSha256, string Operation, DateTimeOffset InstalledUtc, DateTimeOffset? LastVerifiedUtc,
    string? PublishedVersion = null)
{
    /// <summary>Fields written by another launcher version are kept when the receipt is saved again.</summary>
    [System.Text.Json.Serialization.JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; init; }
}

public sealed class ReceiptStore
{
    private readonly string _dir;

    /// <summary>Machine-wide receipts under %ProgramData%\4 Audio\Launcher\receipts when that folder is writable
    /// (the plug-ins are installed for all users), otherwise under the user's launcher folder.</summary>
    public ReceiptStore(string fallbackDir, string? machineDir = null)
    {
        _dir = fallbackDir;
        if (machineDir is not null)
        {
            try
            {
                Directory.CreateDirectory(machineDir);
                var probe = Path.Combine(machineDir, $".probe-{Environment.ProcessId}");
                File.WriteAllText(probe, "");
                File.Delete(probe);
                _dir = machineDir;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        Directory.CreateDirectory(_dir);
    }

    public string Folder => _dir;

    private string FileFor(string productId) => Path.Combine(_dir, productId + ".json");

    public Receipt? Get(string productId)
    {
        try
        {
            var f = FileFor(productId);
            return File.Exists(f) ? JsonSerializer.Deserialize<Receipt>(File.ReadAllText(f), CatalogFeed.Json) : null;
        }
        catch (Exception ex) when (ex is JsonException or IOException) { return null; }
    }

    public IEnumerable<Receipt> All()
    {
        foreach (var f in Directory.EnumerateFiles(_dir, "*.json"))
            if (Get(Path.GetFileNameWithoutExtension(f)) is { } r && r.ProductId == Path.GetFileNameWithoutExtension(f)) yield return r;
    }

    public void Save(Receipt r) => AtomicFile.WriteAllText(FileFor(r.ProductId), JsonSerializer.Serialize(r, CatalogFeed.Json));

    public void Delete(string productId)
    {
        if (File.Exists(FileFor(productId))) File.Delete(FileFor(productId));
    }
}

/// <summary>The one operation in progress, persisted before each step so an interrupted run (crash, power
/// loss, the launcher being closed) is reconciled on the next start.</summary>
public sealed record JournalEntry(
    string OperationId, string ProductId, string DisplayName, string Kind, string? FromVersion, string? ToVersion,
    string Step, DateTimeOffset StartedUtc);

public sealed class Journal(string file)
{
    public JournalEntry? Read()
    {
        try { return File.Exists(file) ? JsonSerializer.Deserialize<JournalEntry>(File.ReadAllText(file), CatalogFeed.Json) : null; }
        catch (Exception ex) when (ex is JsonException or IOException) { return null; }
    }

    public void Write(JournalEntry e) => AtomicFile.WriteAllText(file, JsonSerializer.Serialize(e, CatalogFeed.Json));

    public void Clear()
    {
        if (File.Exists(file)) File.Delete(file);
    }
}
