using System.Text.Json;
using R4N.Launcher.Core.Util;

namespace R4N.Launcher.Core.Library;

/// <summary>How the Library is shown on this PC (library-view.json beside settings.json): optional, versioned, and
/// separate from settings.json so an older launcher loses nothing. Never exported, never logged.</summary>
public sealed class LibraryPreferences
{
    public const int CurrentSchema = 1, PlacementPolicy = 1;
    public int Schema { get; set; } = CurrentSchema;
    /// <summary>"orbs" (the start view: glass balls in 2.0.0-beta.1, pictures since) or "manage" (the list).</summary>
    public string Mode { get; set; } = "orbs";
    /// <summary>Only 2.0.0-beta.1 had this choice; kept so that going back to it loses nothing.</summary>
    public bool ShowNames { get; set; }
    /// <summary>The plug-in or application whose picture was up last.</summary>
    public string? StageItem { get; set; }
    /// <summary>The window placement policy already applied to this profile (0: a size saved by 1.x is not used).</summary>
    public int Placement { get; set; }
    public double? NormalWidth { get; set; }
    public double? NormalHeight { get; set; }
    /// <summary>The size 1.x had saved, kept as it was.</summary>
    public double[]? PreviousWindow { get; set; }
    /// <summary>Addresses of privately hosted applications, entered on this PC.</summary>
    public Dictionary<string, string> ToolLinks { get; set; } = [];

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private bool _readOnly;

    public static LibraryPreferences Load(string file)
    {
        foreach (var f in new[] { file, file + ".bak" })
        {
            try
            {
                if (!File.Exists(f)) continue;
                var p = JsonSerializer.Deserialize<LibraryPreferences>(File.ReadAllText(f), Json);
                if (p is null) continue;
                if (p.Schema > CurrentSchema) return new LibraryPreferences { _readOnly = true };   // a newer launcher's file is left alone
                p.Mode = p.Mode == "manage" ? "manage" : "orbs";
                p.ToolLinks ??= [];
                return p;
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { }
        }
        return new LibraryPreferences();
    }

    public bool Save(string file)
    {
        if (_readOnly) return false;
        try
        {
            if (File.Exists(file) && Valid(file)) File.Copy(file, file + ".bak", overwrite: true);
            AtomicFile.WriteAllText(file, JsonSerializer.Serialize(this, Json));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    private static bool Valid(string f)
    {
        try { return JsonSerializer.Deserialize<LibraryPreferences>(File.ReadAllText(f), Json) is not null; }
        catch (JsonException) { return false; }
    }
}
