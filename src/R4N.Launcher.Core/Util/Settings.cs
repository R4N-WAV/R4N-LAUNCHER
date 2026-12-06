using System.Text.Json;
using System.Text.Json.Serialization;
using R4N.Launcher.Core.Catalog;

namespace R4N.Launcher.Core.Util;

public sealed class Settings
{
    /// <summary>Offer beta (pre-release) versions too. Off: only stable releases are offered as installs and updates.</summary>
    public bool IncludeBeta { get; set; }
    /// <summary>Extra VST3 folders the producer uses (scanned for existing copies only).</summary>
    public List<string> CustomVst3Folders { get; set; } = [];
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
