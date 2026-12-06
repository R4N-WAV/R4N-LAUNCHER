using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using R4N.Launcher.Services;
using R4N.Launcher.ViewModels;

namespace R4N.Launcher;

public partial class MainWindow : Window
{
    private readonly MainViewModel _vm;

    public ICommand SelectPluginsCommand { get; }
    public ICommand SelectPromptsCommand { get; }

    public MainWindow(MainViewModel vm)
    {
        _vm = vm;
        SelectPluginsCommand = new RelayCommand(() => _vm.Tab = 0);
        SelectPromptsCommand = new RelayCommand(() => _vm.Tab = 1);
        InitializeComponent();
        DataContext = vm;
        InputBindings.Add(new KeyBinding(SelectPluginsCommand, Key.D1, ModifierKeys.Control));
        InputBindings.Add(new KeyBinding(SelectPromptsCommand, Key.D2, ModifierKeys.Control));
        InputBindings.Add(new KeyBinding(vm.OpenSettingsCommand, Key.OemComma, ModifierKeys.Control));
        vm.SettingsToggled += OnSettingsToggled;
        if (vm.Settings.WindowWidth is { } w && vm.Settings.WindowHeight is { } h && w >= MinWidth && h >= MinHeight)
        {
            Width = Math.Min(w, SystemParameters.VirtualScreenWidth);
            Height = Math.Min(h, SystemParameters.VirtualScreenHeight);
        }
        ContentRendered += async (_, _) =>
        {
            var started = System.Diagnostics.Process.GetCurrentProcess().StartTime.ToUniversalTime();
            var firstFrame = (DateTime.UtcNow - started).TotalMilliseconds;
            await vm.Plugins.StartAsync();
            var ready = (DateTime.UtcNow - started).TotalMilliseconds;
            // measurement hook for the acceptance runs: process start -> first frame -> catalog painted and detected
            if (Environment.GetEnvironmentVariable("R4N_LAUNCHER_METRICS") is { Length: > 0 } metrics)
                System.IO.File.WriteAllText(metrics, System.Text.Json.JsonSerializer.Serialize(new
                {
                    firstFrameMs = Math.Round(firstFrame), catalogReadyMs = Math.Round(ready),
                    products = vm.Plugins.Products.Count, catalog = vm.Plugins.CatalogText,
                }));
        };
        Activated += (_, _) => vm.Plugins.RefreshStatusText();   // "checked 5 min ago" is recomputed on focus, not by a timer
    }

    private IInputElement? _focusBeforeSettings;

    /// <summary>Settings is modal: the page behind is inert, focus moves into the panel and comes back to where it
    /// was when the panel closes (Esc, Close, or a click on the backdrop).</summary>
    private void OnSettingsToggled(bool open)
    {
        if (open)
        {
            Services.FrameProbe.Measure("open-settings");
            _focusBeforeSettings = Keyboard.FocusedElement;
            Tabs.IsEnabled = false;
            Services.Motion.Enter(SettingsPanel, 12);
            Dispatcher.BeginInvoke(() => SettingsClose.Focus(), System.Windows.Threading.DispatcherPriority.Input);
        }
        else
        {
            Tabs.IsEnabled = true;
            var back = _focusBeforeSettings;
            Dispatcher.BeginInvoke(() => back?.Focus(), System.Windows.Threading.DispatcherPriority.Input);
        }
    }

    private void OnBackdropClick(object sender, MouseButtonEventArgs e) => _vm.CloseSettingsCommand.Execute(null);

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        DarkTitleBar(this);
    }

    /// <summary>Dark title bar to match the window (Windows 10 20H1+ / 11; ignored elsewhere).</summary>
    public static void DarkTitleBar(Window w)
    {
        var hwnd = new System.Windows.Interop.WindowInteropHelper(w).Handle;
        var on = 1;
        _ = DwmSetWindowAttribute(hwnd, 20, ref on, sizeof(int));   // DWMWA_USE_IMMERSIVE_DARK_MODE
    }

    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    protected override void OnClosing(CancelEventArgs e)
    {
        if (_vm.Prompts is not null && !_vm.Prompts.ConfirmLeave()) { e.Cancel = true; return; }
        if (_vm.Plugins.BatchRunning && !Dialogs.Confirm("Plug-ins are being installed",
                "Closing now stops the batch before the next plug-in. A running installer finishes on its own, and the launcher checks the result the next time it starts.",
                "Close anyway"))
        {
            e.Cancel = true;
            return;
        }
        if (_vm.Plugins.Busy && !Dialogs.Confirm("An installation is running",
                "Closing now stops the launcher, not the installer: Windows lets it finish, and the launcher checks the result the next time it starts.",
                "Close anyway"))
        {
            e.Cancel = true;
            return;
        }
        _vm.SaveWindow(ActualWidth, ActualHeight);
        _vm.Plugins.Stop();
        base.OnClosing(e);
    }
}
