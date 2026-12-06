using R4N.Launcher.Core.Util;
using R4N.Launcher.Core.Versioning;

namespace R4N.Launcher.ViewModels;

public sealed class MainViewModel(PluginsViewModel plugins, PromptsViewModel? prompts, string? promptsError, Settings settings, AppPaths paths, SemVersion version) : ObservableObject
{
    private int _tab = settings.LastTab == "prompts" ? 1 : 0;

    public PluginsViewModel Plugins { get; } = plugins;
    public PromptsViewModel? Prompts { get; } = prompts;
    public string? PromptsError { get; } = promptsError;
    public bool PromptsAvailable => Prompts is not null;
    public Settings Settings { get; } = settings;
    public AppPaths Paths { get; } = paths;
    public string Version { get; } = $"R4N Launcher {version}";

    public int Tab
    {
        get => _tab;
        set
        {
            if (_tab == value) return;
            if (_tab == 1 && Prompts is not null && !Prompts.ConfirmLeave())
            {
                System.Windows.Application.Current.Dispatcher.BeginInvoke(() => Raise(nameof(Tab)));   // stay on Prompts
                return;
            }
            _tab = value;
            Raise();
            Settings.LastTab = value == 1 ? "prompts" : "plugins";
        }
    }

    public void SaveWindow(double width, double height)
    {
        Settings.WindowWidth = width;
        Settings.WindowHeight = height;
        try { Settings.Save(Paths.SettingsFile); } catch (System.IO.IOException) { }
    }
}
