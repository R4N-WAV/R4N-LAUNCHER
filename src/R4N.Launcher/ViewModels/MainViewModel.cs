using R4N.Launcher.Core.Util;
using R4N.Launcher.Core.Versioning;

namespace R4N.Launcher.ViewModels;

public sealed class MainViewModel : ObservableObject
{
    private int _tab;

    public MainViewModel(PluginsViewModel plugins, PromptsViewModel? prompts, string? promptsError, PluginManagerViewModel manager, Settings settings, AppPaths paths, SemVersion version)
    {
        Plugins = plugins; Prompts = prompts; PromptsError = promptsError; Manager = manager; Settings = settings; Paths = paths;
        _tab = settings.LastTab switch { "prompts" => 1, "manager" => 2, _ => 0 };
        Version = $"4 Audio Launcher {version}";
        VersionShort = $"Launcher {version}";
        SemVersionText = version.ToString();
        Plugins.PropertyChanged += (_, e) => { if (e.PropertyName is nameof(PluginsViewModel.PageName)) Raise(nameof(PageTitle)); if (e.PropertyName is nameof(PluginsViewModel.StageUp)) Raise(nameof(OnPicture)); };
    }

    public PluginsViewModel Plugins { get; }
    public PromptsViewModel? Prompts { get; }
    public PluginManagerViewModel Manager { get; }
    public string? PromptsError { get; }
    public bool PromptsAvailable => Prompts is not null;
    public Settings Settings { get; }
    public AppPaths Paths { get; }
    public string Version { get; }
    public string VersionShort { get; }
    public string SemVersionText { get; }
    public string DataFolder => Paths.Root;
    public string PageTitle => _tab switch { 1 => "Prompts", 2 => "Plug-in manager", _ => Plugins.PageName ?? "Library" };

    /// <summary>The title bar lies on the picture: the Library shows one and nothing is open over it.</summary>
    public bool OnPicture => IsLibrary && Plugins.StageUp && !SettingsOpen;

    // ---- navigation ---------------------------------------------------------------------------------------------

    public bool IsLibrary { get => _tab == 0; set { if (value) Navigate(0); } }
    public bool IsPrompts { get => _tab == 1; set { if (value) Navigate(1); } }
    public bool IsManager { get => _tab == 2; set { if (value) Navigate(2); } }

    /// <summary>The route as it was (0 Library, 1 Prompts, 2 Plug-in manager). Leaving Prompts with unsaved text asks first
    /// (Save / Discard / Keep editing); staying puts the rail back on Prompts.</summary>
    public int Tab { get => _tab; set => Navigate(value); }

    public bool Navigate(int tab)
    {
        if (_tab == tab) return true;
        if (_tab == 1 && Prompts is not null && !Prompts.ConfirmLeave())
        {
            System.Windows.Application.Current.Dispatcher.BeginInvoke(() => { Raise(nameof(IsLibrary)); Raise(nameof(IsPrompts)); Raise(nameof(IsManager)); });
            return false;
        }
        _tab = tab;
        Settings.LastTab = tab switch { 1 => "prompts", 2 => "manager", _ => "plugins" };
        Raise(nameof(Tab)); Raise(nameof(IsLibrary)); Raise(nameof(IsPrompts)); Raise(nameof(IsManager)); Raise(nameof(PageTitle)); Raise(nameof(OnPicture));
        if (tab == 2) _ = Manager.EnsureLoadedAsync();
        return true;
    }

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
    public bool SettingsOpen { get => _settingsOpen; private set { if (Set(ref _settingsOpen, value)) Raise(nameof(OnPicture)); } }
    public event Action<bool>? SettingsToggled;
    public System.Windows.Input.ICommand OpenSettingsCommand => new RelayCommand(() =>
    {
        if (SettingsOpen) return;
        Plugins.LoadSettingsView();
        Manager.LoadSettingsView();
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
