using R4N.Launcher.Core.Library;
using R4N.Launcher.Core.Util;
using R4N.Launcher.Core.Versioning;

namespace R4N.Launcher.ViewModels;

public sealed class MainViewModel : ObservableObject
{
    private int _tab;

    public MainViewModel(PluginsViewModel plugins, PromptsViewModel? prompts, string? promptsError, Settings settings, AppPaths paths, SemVersion version)
    {
        Plugins = plugins; Prompts = prompts; PromptsError = promptsError; Settings = settings; Paths = paths;
        _tab = settings.LastTab == "prompts" ? 1 : 0;
        Version = $"4 Audio Launcher {version}";
        VersionShort = $"Launcher {version}";
        SemVersionText = version.ToString();
        Applications = ToolLinks.InSideMenu.Select(id => plugins.Tools.FirstOrDefault(t => t.Id == id)?.Tool).ToList();
        plugins.ApplicationRequested += id => Navigate(2 + ToolLinks.InSideMenu.ToList().IndexOf(id));
        Plugins.PropertyChanged += (_, e) => { if (e.PropertyName is nameof(PluginsViewModel.PageName)) Raise(nameof(PageTitle)); };
    }

    public PluginsViewModel Plugins { get; }
    public PromptsViewModel? Prompts { get; }
    public string? PromptsError { get; }
    public bool PromptsAvailable => Prompts is not null;
    public Settings Settings { get; }
    public AppPaths Paths { get; }
    public string Version { get; }
    public string VersionShort { get; }
    public string SemVersionText { get; }
    public string DataFolder => Paths.Root;
    /// <summary>Audio Gallery and SAMPLE, in the order of the side menu (routes 2 and 3); null when
    /// the packaged map is damaged, so that everything else still works.</summary>
    public IReadOnlyList<LibraryTool?> Applications { get; }
    /// <summary>Which of them is open, or null.</summary>
    public int? Application => _tab >= 2 ? _tab - 2 : null;
    public string PageTitle => Application is { } a ? Applications[a]!.Name : _tab == 1 ? "Prompts" : Plugins.PageName ?? "Library";

    // ---- navigation ---------------------------------------------------------------------------------------------

    public bool IsLibrary { get => _tab == 0; set { if (value) Navigate(0); } }
    public bool IsPrompts { get => _tab == 1; set { if (value) Navigate(1); } }

    public bool IsGallery { get => _tab == 2; set { if (value) Navigate(2); } }
    public bool IsSample { get => _tab == 3; set { if (value) Navigate(3); } }

    /// <summary>The route (0 Library, 1 Prompts, 2 Audio Gallery, 3 SAMPLE). Leaving Prompts with unsaved text asks first
    /// (Save / Discard / Keep editing); staying puts the rail back on Prompts.</summary>
    public int Tab { get => _tab; set => Navigate(value); }

    public bool Navigate(int tab)
    {
        if (_tab == tab) return true;
        if (tab >= 2 && Applications[tab - 2] is not { Destination: not null }) return false;
        if (_tab == 1 && Prompts is not null && !Prompts.ConfirmLeave())
        {
            System.Windows.Application.Current.Dispatcher.BeginInvoke(RaiseRoute);
            return false;
        }
        _tab = tab;
        if (tab < 2) Settings.LastTab = tab == 1 ? "prompts" : "plugins";       // the launcher never starts by loading a web page
        Raise(nameof(Tab)); RaiseRoute(); Raise(nameof(PageTitle));
        return true;
    }

    private void RaiseRoute() { Raise(nameof(IsLibrary)); Raise(nameof(IsPrompts)); Raise(nameof(IsGallery)); Raise(nameof(IsSample)); }

    /// <summary>The 4 Audio mark: one activation returns to the Library home from a plug-in page, the viewer or Prompts.
    /// Idempotent on Home; filters, selection and scroll are kept; running installs and repairs carry on; no
    /// history entry is added (Back from Home has nothing to undo). Unavailable while Settings is open.</summary>
    public System.Windows.Input.ICommand HomeCommand => new RelayCommand(GoHome, () => !SettingsOpen);
    public event Action? HomeArrived;

    public void GoHome()
    {
        if (SettingsOpen) return;
        if (!Navigate(0)) return;
        Plugins.GoHome();
        Raise(nameof(PageTitle));
        HomeArrived?.Invoke();
    }

    // ---- Settings: a modal over the window (Esc or Close returns focus to where it was) ----------------------

    private bool _settingsOpen;
    public bool SettingsOpen { get => _settingsOpen; private set => Set(ref _settingsOpen, value); }
    public event Action<bool>? SettingsToggled;
    public System.Windows.Input.ICommand OpenSettingsCommand => new RelayCommand(() =>
    {
        if (SettingsOpen) return;
        Plugins.LoadSettingsView();
        SettingsOpen = true;
        SettingsToggled?.Invoke(true);
    });
    public System.Windows.Input.ICommand CloseSettingsCommand => new RelayCommand(() =>
    {
        if (!SettingsOpen) return;
        SettingsOpen = false;
        SettingsToggled?.Invoke(false);
    });
    public System.Windows.Input.ICommand OpenDataFolderCommand => new RelayCommand(() => Services.ShellFolder.Reveal(Paths.SettingsFile));

    /// <summary>A size the producer gave the window by hand. It goes to the Library's own file; the size 1.x kept in
    /// settings.json stays there untouched.</summary>
    public void SaveWindow(double width, double height)
    {
        Plugins.Prefs.NormalWidth = width;
        Plugins.Prefs.NormalHeight = height;
        Plugins.SavePrefs();
    }

    public void SaveSettings()
    {
        try { Settings.Save(Paths.SettingsFile); } catch (System.IO.IOException) { }
    }
}
