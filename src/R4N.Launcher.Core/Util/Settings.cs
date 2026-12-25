using System.Text.Json;
using System.Text.Json.Serialization;
using R4N.Launcher.Core.Catalog;

namespace R4N.Launcher.Core.Util;

public sealed class Settings
{
    /// <summary>Extra VST3 folders the producer uses (scanned for existing copies only).</summary>
    public List<string> CustomVst3Folders { get; set; } = [];
    /// <summary>Extra VST2 folders for the plug-in manager (the standard VST2 folders are always scanned).</summary>
    public List<string> CustomVst2Folders { get; set; } = [];
    /// <summary>FL Studio's "Plugin database" folder when it is not in the default place (a moved user data folder).</summary>
    public string? FlStudioDatabaseFolder { get; set; }
    public string LastTab { get; set; } = "plugins";
    public double? WindowWidth { get; set; }
    public double? WindowHeight { get; set; }
    /// <summary>"system" (follow Windows' animation setting), "reduced" or "full".</summary>
    public string Motion { get; set; } = "system";

    /// <summary>Fields this version does not know (written by a newer launcher) are kept on save, not dropped.</summary>
    [JsonExtensionData] public Dictionary<string, JsonElement>? Unknown { get; set; }

    public static Settings Load(string file)
    {
        try { return File.Exists(file) ? JsonSerializer.Deserialize<Settings>(File.ReadAllText(file), CatalogFeed.Json) ?? new() : new(); }
        catch (Exception ex) when (ex is JsonException or IOException) { return new(); }
    }

    public void Save(string file) => AtomicFile.WriteAllText(file, JsonSerializer.Serialize(this, new JsonSerializerOptions(CatalogFeed.Json) { WriteIndented = true }));
}
