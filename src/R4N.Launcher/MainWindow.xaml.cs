using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Automation;
using System.Windows.Interop;
using R4N.Launcher.Services;
using R4N.Launcher.ViewModels;

namespace R4N.Launcher;

public partial class MainWindow : Window
{
    private readonly MainViewModel _vm;

    public static readonly DependencyProperty CompactRailProperty = DependencyProperty.Register(nameof(CompactRail), typeof(bool), typeof(MainWindow), new PropertyMetadata(false));
    /// <summary>Below 1040 DIP the rail shows icons only (named for screen readers), so the workspace keeps two columns longer.</summary>
    public bool CompactRail { get => (bool)GetValue(CompactRailProperty); set => SetValue(CompactRailProperty, value); }

    public MainWindow(MainViewModel vm)
    {
        _vm = vm;
        InitializeComponent();
        DataContext = vm;
        InputBindings.Add(new KeyBinding(new RelayCommand(() => _vm.Navigate(0)), Key.D1, ModifierKeys.Control));
        InputBindings.Add(new KeyBinding(new RelayCommand(() => _vm.Navigate(1)), Key.D2, ModifierKeys.Control));
        InputBindings.Add(new KeyBinding(new RelayCommand(() => _vm.Navigate(2)), Key.D3, ModifierKeys.Control));
        InputBindings.Add(new KeyBinding(vm.OpenSettingsCommand, Key.OemComma, ModifierKeys.Control));
        InputBindings.Add(new KeyBinding(vm.HomeCommand, Key.Home, ModifierKeys.Alt));
        vm.SettingsToggled += OnSettingsToggled;
        vm.HomeArrived += OnHomeArrived;
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.IsPrompts) && vm.IsPrompts) PromptsPage.FocusEntry();
            if (e.PropertyName == nameof(MainViewModel.IsManager) && vm.IsManager) ManagerPage.FocusEntry();
        };
        if (vm.Settings.WindowWidth is { } w && vm.Settings.WindowHeight is { } h && w >= MinWidth && h >= MinHeight)
        {
            Width = Math.Min(w, SystemParameters.WorkArea.Width);
            Height = Math.Min(h, SystemParameters.WorkArea.Height);
        }
        SizeChanged += (_, _) => UpdateRail();
        StateChanged += (_, _) => OnStateChanged();
        ContentRendered += async (_, _) =>
        {
            var started = System.Diagnostics.Process.GetCurrentProcess().StartTime.ToUniversalTime();
            var firstFrame = (DateTime.UtcNow - started).TotalMilliseconds;
            if (vm.IsManager) _ = vm.Manager.EnsureLoadedAsync();   // reopened on the manager page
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

    private void UpdateRail()
    {
        CompactRail = ActualWidth < 1040;
        RailColumn.Width = new GridLength(CompactRail ? 64 : 192);
    }

    // ---- caption buttons and window state ------------------------------------------------------------------------

    private void OnMinimize(object sender, RoutedEventArgs e) => SystemCommands.MinimizeWindow(this);
    private void OnMaximizeRestore(object sender, RoutedEventArgs e)
    {
        if (WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(this); else SystemCommands.MaximizeWindow(this);
    }
    private void OnCloseClick(object sender, RoutedEventArgs e) => SystemCommands.CloseWindow(this);

    /// <summary>A maximized window with an extended frame overhangs the monitor by its resize border; inset the content
    /// by that amount so nothing is cut off and the taskbar stays clear (the native frame keeps the work area).</summary>
    private void OnStateChanged()
    {
        var max = WindowState == WindowState.Maximized;
        Frame.Margin = max ? MaximizedInset() : new Thickness(0);
        MaxButton.Content = max ? "" : "";
        var name = max ? "Restore" : "Maximize";
        AutomationProperties.SetName(MaxButton, name);
        MaxButton.ToolTip = name;
    }

    private Thickness MaximizedInset()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        var dpi = hwnd == IntPtr.Zero ? 96u : GetDpiForWindow(hwnd);
        var px = GetSystemMetricsForDpi(SM_CXSIZEFRAME, dpi) + GetSystemMetricsForDpi(SM_CXPADDEDBORDER, dpi);
        var dip = px * 96.0 / Math.Max(96u, dpi);
        return new Thickness(dip);
    }

    // ---- Windows 11 snap layouts: the maximize button answers WM_NCHITTEST as HTMAXBUTTON ---------------------------

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        DarkTitleBar(this);
        if (PresentationSource.FromVisual(this) is HwndSource src) src.AddHook(WndProc);
        UpdateRail();
        OnStateChanged();
    }

    private const int WM_NCHITTEST = 0x0084, WM_NCLBUTTONDOWN = 0x00A1, WM_NCLBUTTONUP = 0x00A2, WM_NCMOUSELEAVE = 0x02A2, WM_NCMOUSEMOVE = 0x00A0;
    private const int HTMAXBUTTON = 9, SM_CXSIZEFRAME = 32, SM_CXPADDEDBORDER = 92;
    private bool _maxPressed;

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        switch (msg)
        {
            case WM_NCHITTEST when OverMaxButton(lParam):
                MaxButton.Tag = "hot";
                handled = true;
                return HTMAXBUTTON;
            case WM_NCHITTEST:
                MaxButton.Tag = null;
                break;
            case WM_NCLBUTTONDOWN when wParam.ToInt32() == HTMAXBUTTON:
                _maxPressed = true;
                handled = true;
                break;
            case WM_NCLBUTTONUP when wParam.ToInt32() == HTMAXBUTTON:
                if (_maxPressed) OnMaximizeRestore(MaxButton, new RoutedEventArgs());
                _maxPressed = false;
                handled = true;
                break;
            case WM_NCMOUSELEAVE:
            case WM_NCMOUSEMOVE when wParam.ToInt32() != HTMAXBUTTON:
                MaxButton.Tag = null;
                _maxPressed = false;
                break;
        }
        return IntPtr.Zero;
    }

    private bool OverMaxButton(IntPtr lParam)
    {
        if (!MaxButton.IsVisible) return false;
        var x = unchecked((short)(long)lParam);
        var y = unchecked((short)((long)lParam >> 16));
        try
        {
            var p = MaxButton.PointFromScreen(new Point(x, y));
            return p.X >= 0 && p.Y >= 0 && p.X < MaxButton.ActualWidth && p.Y < MaxButton.ActualHeight;
        }
        catch (InvalidOperationException) { return false; }
    }

    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern int GetSystemMetricsForDpi(int index, uint dpi);

    // ---- Home, Settings, focus ------------------------------------------------------------------------------------

    /// <summary>After Home: focus the previously focused card if there was one, else the page heading.</summary>
    private void OnHomeArrived() => LibraryView.FocusHome();

    private IInputElement? _focusBeforeSettings;

    /// <summary>Settings is modal: the page behind is inert, focus moves into the panel and comes back to where it
    /// was when the panel closes (Esc, Close, or a click on the backdrop). The Home mark is unavailable meanwhile.</summary>
    private void OnSettingsToggled(bool open)
    {
        if (open)
        {
            FrameProbe.Measure("open-settings");
            _focusBeforeSettings = Keyboard.FocusedElement;
            Workspace.IsEnabled = false;
            Rail.IsEnabled = false;
            SettingsButton.IsEnabled = false;
            Motion.Enter(SettingsPanel, 12);
            Dispatcher.BeginInvoke(() => SettingsClose.Focus(), System.Windows.Threading.DispatcherPriority.Input);
        }
        else
        {
            Workspace.IsEnabled = true;
            Rail.IsEnabled = true;
            SettingsButton.IsEnabled = true;
            var back = _focusBeforeSettings;
            Dispatcher.BeginInvoke(() => (back ?? HomeButton).Focus(), System.Windows.Threading.DispatcherPriority.Input);
        }
    }

    private void OnBackdropClick(object sender, MouseButtonEventArgs e) => _vm.CloseSettingsCommand.Execute(null);

    /// <summary>Dark native frame parts (system menu, snap flyouts) to match the window (Windows 10 20H1+ / 11).</summary>
    public static void DarkTitleBar(Window w)
    {
        var hwnd = new WindowInteropHelper(w).Handle;
        var on = 1;
        _ = DwmSetWindowAttribute(hwnd, 20, ref on, sizeof(int));   // DWMWA_USE_IMMERSIVE_DARK_MODE
    }

    [DllImport("dwmapi.dll")]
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
        if (WindowState == WindowState.Normal) _vm.SaveWindow(ActualWidth, ActualHeight);
        else _vm.SaveWindow(RestoreBounds.Width, RestoreBounds.Height);
        _vm.Plugins.Stop();
        base.OnClosing(e);
    }
}
