using System.Collections.ObjectModel;
using System.IO;
using System.ComponentModel;
using System.Windows.Data;
using System.Windows.Input;
using R4N.Launcher.Core.Manager;
using R4N.Launcher.Core.Platform;
using R4N.Launcher.Core.Util;
using R4N.Launcher.Services;

namespace R4N.Launcher.ViewModels;

/// <summary>One row of the plug-in manager.</summary>
public sealed class ManagedPlugin(InstalledPlugin plugin, IReadOnlyList<FlEntry> fl) : ObservableObject
{
    public InstalledPlugin Plugin { get; } = plugin;
    public IReadOnlyList<FlEntry> FlEntries { get; } = fl;
    public string Name => Plugin.Name;
    public string Format => Plugin.FormatLabel;
    public string Path => Plugin.Path;
    public string Detail => string.Join("  ·  ", new[] { Plugin.Vendor, Plugin.Version is { } v ? $"v{v}" : null, Plugin.Is32Bit ? "32-bit" : null, Size(Plugin.SizeBytes) }
        .Where(s => !string.IsNullOrEmpty(s)));
    public bool InFl => FlEntries.Any(e => !e.IsFavorite);
    public bool IsFavorite => FlEntries.Any(e => e.IsFavorite);
    public string FlText => (InFl, IsFavorite) switch
    {
        (true, true) => "FL Studio · ★ Favorite",
        (true, false) => "FL Studio",
        (false, true) => "★ FL favorite",
        _ => "",
    };
    public string AutomationName => $"{Name}, {Format}{(Plugin.Vendor is { } v ? ", " + v : "")}{(FlText.Length > 0 ? ", " + FlText.Replace("★ ", "") : "")}";

    public bool Matches(string search) =>
        search.Length == 0 || Name.Contains(search, StringComparison.CurrentCultureIgnoreCase) || (Plugin.Vendor?.Contains(search, StringComparison.CurrentCultureIgnoreCase) ?? false)
        || Path.Contains(search, StringComparison.CurrentCultureIgnoreCase);

    internal static string Size(long bytes) => bytes switch
    {
        <= 0 => "",
        < 1024 * 1024 => $"{Math.Max(1, bytes / 1024)} KB",
        < 1024L * 1024 * 1024 => $"{bytes / (1024.0 * 1024):0.#} MB",
        _ => $"{bytes / (1024.0 * 1024 * 1024):0.##} GB",
    };
}

/// <summary>Plug-in manager: every VST2, VST3 and AAX plug-in on this PC, whoever made it, with Open folder and Delete.
/// Delete moves the plug-in to the Recycle Bin and then removes its FL Studio entries: the Installed list of FL's Plugin
/// Manager and the favorites. Nothing is scanned until the page is first opened.</summary>
public sealed class PluginManagerViewModel : ObservableObject
{
    private readonly IPluginFolders _folders;
    private readonly PluginRemovalService _removal;
    private readonly Settings _settings;
    private readonly AppPaths _paths;
    private readonly Log _log;
    private FlStudioDatabase _db = FlStudioDatabase.Empty;
    private bool _loaded, _busy;
    private string _search = "", _format = "all", _status = "", _banner = "";
    private Tone _bannerTone;
    private IReadOnlyList<ManagedPlugin> _selection = [];

    public PluginManagerViewModel(IPluginFolders folders, PluginRemovalService removal, Settings settings, AppPaths paths, Log log)
    {
        _folders = folders; _removal = removal; _settings = settings; _paths = paths; _log = log;
        View = CollectionViewSource.GetDefaultView(Items);
        View.Filter = o => o is ManagedPlugin m && m.Matches(_search.Trim()) && (_format == "all" || m.Plugin.Format.ToString().Equals(_format, StringComparison.OrdinalIgnoreCase));
    }

    public ObservableCollection<ManagedPlugin> Items { get; } = [];
    public ICollectionView View { get; }

    public bool Busy { get => _busy; private set { if (Set(ref _busy, value)) CommandManager.InvalidateRequerySuggested(); } }
    public string Status { get => _status; private set => Set(ref _status, value); }
    public string Banner { get => _banner; private set => Set(ref _banner, value); }
    public Tone BannerTone { get => _bannerTone; private set => Set(ref _bannerTone, value); }
    public ICommand DismissBannerCommand => new RelayCommand(() => Banner = "");
    private void SetBanner(string text, Tone tone) { BannerTone = tone; Banner = text; }

    public string Search { get => _search; set { if (Set(ref _search, value)) Refilter(); } }
    public bool FormatAll { get => _format == "all"; set { if (value) SetFormat("all"); } }
    public bool FormatVst3 { get => _format == "vst3"; set { if (value) SetFormat("vst3"); } }
    public bool FormatVst2 { get => _format == "vst2"; set { if (value) SetFormat("vst2"); } }
    public bool FormatAax { get => _format == "aax"; set { if (value) SetFormat("aax"); } }
    public string AllLabel => $"All  {Items.Count}";
    public string Vst3Label => $"VST3  {Items.Count(i => i.Plugin.Format == PluginFormat.Vst3)}";
    public string Vst2Label => $"VST2  {Items.Count(i => i.Plugin.Format == PluginFormat.Vst2)}";
    public string AaxLabel => $"AAX  {Items.Count(i => i.Plugin.Format == PluginFormat.Aax)}";
    public bool IsEmpty => _loaded && !Busy && View.IsEmpty;
    public string EmptyText => Items.Count == 0 ? "No VST2, VST3 or AAX plug-ins were found in the plug-in folders. Add the folders your DAW scans in Settings." : "No plug-in matches.";

    private void SetFormat(string f)
    {
        _format = f;
        Raise(nameof(FormatAll)); Raise(nameof(FormatVst3)); Raise(nameof(FormatVst2)); Raise(nameof(FormatAax));
        Refilter();
    }

    private void Refilter()
    {
        View.Refresh();
        Raise(nameof(IsEmpty)); Raise(nameof(EmptyText));
    }

    /// <summary>The rows selected in the list (several with Ctrl/Shift).</summary>
    public IReadOnlyList<ManagedPlugin> Selection
    {
        get => _selection;
        set { _selection = value; Raise(); Raise(nameof(DeleteSelectedText)); Raise(nameof(HasSelection)); }
    }
    public bool HasSelection => _selection.Count > 0;
    public string DeleteSelectedText => _selection.Count > 1 ? $"Delete {_selection.Count} plug-ins…" : "Delete…";

    // ---- scanning -----------------------------------------------------------------------------------------------

    /// <summary>The first visit scans; later visits keep the list (Rescan or F5 scans again).</summary>
    public async Task EnsureLoadedAsync()
    {
        if (_loaded || Busy) return;
        await ScanAsync();
    }

    public ICommand RescanCommand => new AsyncCommand(ScanAsync, () => !Busy);

    private async Task ScanAsync()
    {
        Busy = true;
        Status = "Looking for plug-ins…";
        Raise(nameof(IsEmpty));
        try
        {
            var (plugins, db, roots) = await Task.Run(() =>
            {
                var roots = _folders.Roots;
                var found = new PluginScanner(_folders).Scan();
                var database = FlStudioDatabase.Load(_folders.FlStudioDatabases);
                return (found, database, roots);
            });
            _db = db;
            Items.Clear();
            foreach (var p in plugins) Items.Add(new ManagedPlugin(p, db.For(p.Path)));
            _loaded = true;
            var fl = db.Databases.Count == 0
                ? "FL Studio's plug-in database was not found (set it in Settings if FL Studio keeps its data elsewhere)."
                : $"FL Studio: {db.Entries.Count(e => !e.IsFavorite)} listed, {db.Entries.Count(e => e.IsFavorite)} favorites.";
            Status = $"{Items.Count} plug-in{(Items.Count == 1 ? "" : "s")} in {roots.Count} folder{(roots.Count == 1 ? "" : "s")}. {fl}";
            _log.Info($"plug-in manager: {Items.Count} plug-ins in {roots.Count} folders, {db.Entries.Count} FL Studio entries in {db.Databases.Count} database(s)");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Error("plug-in manager scan", ex);
            Status = $"The plug-in folders could not be read: {ex.Message}";
        }
        finally
        {
            Busy = false;
            Raise(nameof(AllLabel)); Raise(nameof(Vst3Label)); Raise(nameof(Vst2Label)); Raise(nameof(AaxLabel));
            Refilter();
        }
    }

    // ---- actions ------------------------------------------------------------------------------------------------

    public ICommand OpenFolderCommand => new RelayCommand(o => { if (o is ManagedPlugin m) ShellFolder.Reveal(m.Path); });
    public ICommand DeleteCommand => new AsyncCommand(o => o is ManagedPlugin m ? DeleteAsync([m]) : Task.CompletedTask, _ => !Busy);
    public ICommand DeleteSelectedCommand => new AsyncCommand(() => DeleteAsync(_selection), () => !Busy && _selection.Count > 0);

    private async Task DeleteAsync(IReadOnlyList<ManagedPlugin> rows)
    {
        if (rows.Count == 0) return;
        var plan = PluginRemovalService.Plan(rows.Select(r => r.Plugin).ToList(), _db);
        if (!Dialogs.Confirm(rows.Count == 1 ? $"Delete {rows[0].Name} ({rows[0].Format})?" : $"Delete {rows.Count} plug-ins?", Describe(plan), "Delete", danger: true)) return;
        if (FlStudioRunning() && !Dialogs.Confirm("FL Studio is open",
                "Close FL Studio first: while it is open it can write the plug-in back to its database and keeps loaded plug-ins in use.",
                "Delete anyway"))
            return;

        Busy = true;
        Status = rows.Count == 1 ? $"Deleting {rows[0].Name}…" : $"Deleting {rows.Count} plug-ins…";
        try
        {
            RemovalResult result;
            try { result = await _removal.ExecuteAsync(plan); }
            catch (ElevationCancelledException)
            {
                SetBanner("Nothing was deleted: Windows permission was not given. Plug-ins in Program Files need administrator rights to delete.", Tone.Attention);
                return;
            }
            if (result.BlockedByLockers)
            {
                SetBanner($"Nothing was deleted: {string.Join(", ", result.Lockers.Select(l => l.Name).Distinct())} has the plug-in open. Close it and try again.", Tone.Attention);
                return;
            }
            foreach (var p in result.Removed)
                if (Items.FirstOrDefault(i => i.Plugin == p) is { } row) Items.Remove(row);
            SetBanner(Summary(result), result.Failed.Count > 0 || result.FlFilesLeft.Count > 0 ? Tone.Attention : Tone.Good);
        }
        finally
        {
            Busy = false;
            Status = $"{Items.Count} plug-in{(Items.Count == 1 ? "" : "s")}.";
            Raise(nameof(AllLabel)); Raise(nameof(Vst3Label)); Raise(nameof(Vst2Label)); Raise(nameof(AaxLabel));
            Refilter();
        }
    }

    internal static string Describe(RemovalPlan plan)
    {
        var lines = new List<string>();
        if (plan.Plugins.Count == 1) lines.Add(plan.Plugins[0].Path);
        else lines.AddRange(plan.Plugins.Take(8).Select(p => $"{p.Name} ({p.FormatLabel})").Append(plan.Plugins.Count > 8 ? $"and {plan.Plugins.Count - 8} more" : "").Where(s => s.Length > 0));
        lines.Add("");
        lines.Add("The plug-in files go to the Recycle Bin.");
        lines.Add(plan.InstalledEntryCount + plan.FavoriteCount == 0
            ? "FL Studio has no entry for it."
            : $"FL Studio: {Count(plan.InstalledEntryCount, "entry in its plug-in list", "entries in its plug-in list")} and {Count(plan.FavoriteCount, "favorite", "favorites")} are removed too.");
        if (plan.Plugins.Any(p => !p.Path.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), StringComparison.OrdinalIgnoreCase)))
            lines.Add("Windows asks for permission for plug-ins in Program Files.");
        return string.Join("\n", lines);
    }

    private static string Count(int n, string one, string many) => n == 1 ? $"1 {one}" : $"{n} {many}";

    internal static string Summary(RemovalResult r)
    {
        var parts = new List<string>();
        if (r.Removed.Count > 0)
            parts.Add(r.Removed.Count == 1 ? $"{r.Removed[0].Name} ({r.Removed[0].FormatLabel}) was moved to the Recycle Bin." : $"{r.Removed.Count} plug-ins were moved to the Recycle Bin.");
        if (r.FlEntriesRemoved > 0) parts.Add($"{Count(r.FlEntriesRemoved, "FL Studio entry was", "FL Studio entries were")} removed (plug-in list and favorites).");
        if (r.FlFilesLeft.Count > 0) parts.Add($"{r.FlFilesLeft.Count} FL Studio database file(s) could not be removed; rescan in FL Studio's Plugin Manager to drop them.");
        foreach (var (p, reason) in r.Failed) parts.Add($"{p.Name} ({p.FormatLabel}) was not deleted: {reason}.");
        return string.Join(" ", parts);
    }

    private static bool FlStudioRunning()
    {
        foreach (var name in new[] { "FL64", "FL", "FL Studio" })
        {
            var procs = System.Diagnostics.Process.GetProcessesByName(name);
            var any = procs.Length > 0;
            foreach (var p in procs) p.Dispose();
            if (any) return true;
        }
        return false;
    }

    // ---- settings: VST2 folders and FL Studio's database ---------------------------------------------------------

    public ObservableCollection<string> Vst2Folders { get; private set; } = [];
    public string FlDatabaseText => _settings.FlStudioDatabaseFolder is { Length: > 0 } f ? f
        : _folders.FlStudioDatabases.FirstOrDefault() is { } found ? $"{found} (found automatically)" : "Not found: choose FL Studio's Plugin database folder.";
    public bool HasCustomFlDatabase => _settings.FlStudioDatabaseFolder is { Length: > 0 };

    public void LoadSettingsView()
    {
        Vst2Folders = new ObservableCollection<string>(_settings.CustomVst2Folders);
        Raise(nameof(Vst2Folders)); Raise(nameof(FlDatabaseText)); Raise(nameof(HasCustomFlDatabase));
    }

    public ICommand AddVst2FolderCommand => new AsyncCommand(async () =>
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = "Choose a folder where your DAW looks for VST2 plug-ins" };
        if (dlg.ShowDialog() != true || _settings.CustomVst2Folders.Contains(dlg.FolderName, StringComparer.OrdinalIgnoreCase)) return;
        _settings.CustomVst2Folders.Add(dlg.FolderName);
        _settings.Save(_paths.SettingsFile);
        Vst2Folders.Add(dlg.FolderName);
        if (_loaded) await ScanAsync();
    });

    public ICommand RemoveVst2FolderCommand => new AsyncCommand(async o =>
    {
        if (o is not string f) return;
        _settings.CustomVst2Folders.RemoveAll(x => string.Equals(x, f, StringComparison.OrdinalIgnoreCase));
        _settings.Save(_paths.SettingsFile);
        Vst2Folders.Remove(f);
        if (_loaded) await ScanAsync();
    });

    public ICommand ChooseFlDatabaseCommand => new AsyncCommand(async () =>
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = "Choose FL Studio's \"Plugin database\" folder (in FL Studio's user data folder, under Presets)" };
        if (dlg.ShowDialog() != true) return;
        _settings.FlStudioDatabaseFolder = dlg.FolderName;
        _settings.Save(_paths.SettingsFile);
        Raise(nameof(FlDatabaseText)); Raise(nameof(HasCustomFlDatabase));
        if (_loaded) await ScanAsync();
    });

    public ICommand ResetFlDatabaseCommand => new AsyncCommand(async () =>
    {
        _settings.FlStudioDatabaseFolder = null;
        _settings.Save(_paths.SettingsFile);
        Raise(nameof(FlDatabaseText)); Raise(nameof(HasCustomFlDatabase));
        if (_loaded) await ScanAsync();
    });
}
