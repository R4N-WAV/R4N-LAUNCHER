using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Automation;
using System.Windows.Interop;
using R4N.Launcher.Core.Library;
using R4N.Launcher.Core.Util;
using R4N.Launcher.Services;
using R4N.Launcher.ViewModels;

namespace R4N.Launcher;

public partial class MainWindow : Window
{
    private readonly MainViewModel _vm;
    private readonly Log _log;

    public static readonly DependencyProperty CompactRailProperty = DependencyProperty.Register(nameof(CompactRail), typeof(bool), typeof(MainWindow), new PropertyMetadata(false));
    /// <summary>Below 1040 DIP the rail shows icons only (named for screen readers), so the workspace keeps two columns longer.</summary>
    public bool CompactRail { get => (bool)GetValue(CompactRailProperty); set => SetValue(CompactRailProperty, value); }

    private readonly Views.WebAppView?[] _apps;

    public MainWindow(MainViewModel vm, Log log)
    {
        _vm = vm;
        _log = log;
        InitializeComponent();
        DataContext = vm;
        _apps = vm.Applications.Select(t => t is { Destination: not null } ? new Views.WebAppView(t, vm.Paths, log) { Visibility = Visibility.Hidden } : null).ToArray();
        foreach (var a in _apps.OfType<Views.WebAppView>()) Workspace.Children.Add(a);
        InputBindings.Add(new KeyBinding(new RelayCommand(() => _vm.Navigate(0)), Key.D1, ModifierKeys.Control));
        InputBindings.Add(new KeyBinding(new RelayCommand(() => _vm.Navigate(1)), Key.D2, ModifierKeys.Control));
        InputBindings.Add(new KeyBinding(new RelayCommand(() => _vm.Navigate(2)), Key.D3, ModifierKeys.Control));
        InputBindings.Add(new KeyBinding(new RelayCommand(() => _vm.Navigate(3)), Key.D4, ModifierKeys.Control));
        InputBindings.Add(new KeyBinding(vm.OpenSettingsCommand, Key.OemComma, ModifierKeys.Control));
        InputBindings.Add(new KeyBinding(vm.HomeCommand, Key.Home, ModifierKeys.Alt));
        vm.SettingsToggled += OnSettingsToggled;
        vm.HomeArrived += OnHomeArrived;
        vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(MainViewModel.IsPrompts) && vm.IsPrompts) PromptsPage.FocusEntry(); if (e.PropertyName == nameof(MainViewModel.Tab)) { ShowApp(); if (vm.Application is { } n) _apps[n]?.Open(); } };
        SeedPlacement();
        SizeChanged += (_, _) => UpdateRail();
        StateChanged += (_, _) => OnStateChanged();
        ContentRendered += async (_, _) =>
        {
            var started = System.Diagnostics.Process.GetCurrentProcess().StartTime.ToUniversalTime();
            var firstFrame = (DateTime.UtcNow - started).TotalMilliseconds;
            double firstOrb = 0;
            void OnOrb() { if (firstOrb == 0) firstOrb = (DateTime.UtcNow - started).TotalMilliseconds; }
            vm.Plugins.OrbLoaded += OnOrb;
            await vm.Plugins.StartAsync();
            var ready = (DateTime.UtcNow - started).TotalMilliseconds;
            // measurement hook for the acceptance runs: process start -> first frame -> catalog painted and detected
            if (Environment.GetEnvironmentVariable("R4N_LAUNCHER_METRICS") is { Length: > 0 } metrics)
            {
                for (var i = 0; i < 200 && vm.Plugins.OrbsPending > 0; i++) await Task.Delay(50);     // measured, never waited for otherwise
                var allOrbs = (DateTime.UtcNow - started).TotalMilliseconds;
                System.IO.File.WriteAllText(metrics, System.Text.Json.JsonSerializer.Serialize(new
                {
                    firstFrameMs = Math.Round(firstFrame), catalogReadyMs = Math.Round(ready),
                    products = vm.Plugins.Products.Count, catalog = vm.Plugins.CatalogText,
                    version = vm.SemVersionText, windowState = WindowState.ToString(), normal = $"{_normal.Width}x{_normal.Height}",
                    scene = Views.OrbScene.Mode, renderTier = System.Windows.Media.RenderCapability.Tier >> 16,
                    firstOrbMs = Math.Round(firstOrb), allOrbsMs = Math.Round(allOrbs), entries = vm.Plugins.Sections.Sum(s => s.Items.Count),
                }));
            }
            vm.Plugins.OrbLoaded -= OnOrb;
        };
        Activated += (_, _) => vm.Plugins.RefreshStatusText();   // "checked 5 min ago" is recomputed on focus, not by a timer
    }

    // ---- placement (data pack 8): always opens maximized, restores to a clearly smaller window ----------------------

    /// <summary>The state to come back to when a second start activates a minimized window.</summary>
    public WindowState LastShownState { get; private set; } = WindowState.Maximized;
    private WindowSeed.Area? _area;
    private WindowPlacement.Rect _normal;

    private void SeedPlacement()
    {
        var prefs = _vm.Plugins.Prefs;
        if (prefs.Placement < LibraryPreferences.PlacementPolicy)
        {
            // the size 1.x saved may be nearly the whole screen: kept as a record, not used
            if (_vm.Settings.WindowWidth is { } ow && _vm.Settings.WindowHeight is { } oh) prefs.PreviousWindow = [ow, oh];
            prefs.Placement = LibraryPreferences.PlacementPolicy;
            prefs.NormalWidth = prefs.NormalHeight = null;
            _vm.Plugins.SavePrefs();
        }
        _area = WindowSeed.Startup();
        var wa = SystemParameters.WorkArea;
        var work = _area?.Work ?? new WindowPlacement.Rect(wa.Left, wa.Top, wa.Width, wa.Height);
        var (w, h) = WindowPlacement.Restore(prefs.NormalWidth, prefs.NormalHeight, work.Width, work.Height);
        (MinWidth, MinHeight) = WindowPlacement.Minimum(work.Width, work.Height);
        _normal = WindowPlacement.Centre(work, w, h);
        (Left, Top, Width, Height) = (_normal.Left, _normal.Top, _normal.Width, _normal.Height);
        WindowState = WindowState.Maximized;             // before the first frame, so no smaller window is seen
    }

    private const int WM_EXITSIZEMOVE = 0x0232, WM_DISPLAYCHANGE = 0x007E;

    /// <summary>The producer let go of the window's edge: that size is remembered (a snapped or maximized one is not).</summary>
    private void RememberSize()
    {
        if (WindowSeed.ChosenSize(new WindowInteropHelper(this).Handle) is not { } s || WindowSeed.Of(new WindowInteropHelper(this).Handle) is not { } a) return;
        var (w, h) = WindowPlacement.Restore(s.Width, s.Height, a.Work.Width, a.Work.Height);
        var p = _vm.Plugins.Prefs;
        if (Math.Abs((p.NormalWidth ?? _normal.Width) - w) < 1 && Math.Abs((p.NormalHeight ?? _normal.Height) - h) < 1) return;   // only moved
        _vm.SaveWindow(Math.Round(w), Math.Round(h));
    }

    /// <summary>A screen went away or changed: a normal window that no longer fits is made to fit, once.</summary>
    private void FitToWorkArea()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (WindowState != WindowState.Normal || WindowSeed.Of(hwnd) is not { } a) return;
        (MinWidth, MinHeight) = WindowPlacement.Minimum(a.Work.Width, a.Work.Height);
        if (ActualWidth <= a.Work.Width && ActualHeight <= a.Work.Height) return;
        var (w, h) = WindowPlacement.Restore(ActualWidth, ActualHeight, a.Work.Width, a.Work.Height);
        (Left, Top, Width, Height) = (a.Work.Left + (a.Work.Width - w) / 2, a.Work.Top + (a.Work.Height - h) / 2, w, h);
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
        if (WindowState != WindowState.Minimized) LastShownState = WindowState;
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
        if (PresentationSource.FromVisual(this) is HwndSource src)
        {
            src.AddHook(WndProc);
            if (_area is { } a) WindowSeed.SetNormal(src.Handle, a, _normal);
        }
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
            case WM_EXITSIZEMOVE:
                RememberSize();
                break;
            case WM_DISPLAYCHANGE:
                Dispatcher.BeginInvoke(FitToWorkArea, System.Windows.Threading.DispatcherPriority.Background);
                break;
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

    /// <summary>The web view is a window of its own and covers whatever WPF draws at its place, so it makes way for Settings.</summary>
    private void ShowApp()
    {
        for (var i = 0; i < _apps.Length; i++) if (_apps[i] is { } a) a.Visibility = _vm.Application == i && !_vm.SettingsOpen ? Visibility.Visible : Visibility.Hidden;
    }

    // ---- Home, Settings, focus ------------------------------------------------------------------------------------

    /// <summary>After Home: focus the previously focused card if there was one, else the page heading.</summary>
    private void OnHomeArrived() => LibraryView.FocusHome();

    private IInputElement? _focusBeforeSettings;

    /// <summary>Settings is modal: the page behind is inert, focus moves into the panel and comes back to where it
    /// was when the panel closes (Esc, Close, or a click on the backdrop). The Home mark is unavailable meanwhile.</summary>
    private void OnSettingsToggled(bool open)
    {
        ShowApp();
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

    private bool _leaving;

    protected override void OnClosing(CancelEventArgs e)
    {
        if (_leaving) { _vm.Plugins.Stop(); base.OnClosing(e); return; }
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
        _vm.SaveSettings();
        if (_apps.Any(a => a?.IsOpen == true)) { e.Cancel = true; _ = LeaveAsync(); return; }
        _vm.Plugins.Stop();
        base.OnClosing(e);
    }

    /// <summary>The applications save first; one that is in the middle of an upload is asked about.</summary>
    private async Task LeaveAsync()
    {
        if (!IsEnabled) return;                          // already on its way
        IsEnabled = false;
        try
        {
            var open = _apps.OfType<Views.WebAppView>().Where(a => a.IsOpen).ToList();
            foreach (var a in open)
                if (await a.IsBusyAsync() && !Dialogs.Confirm($"{a.AppName} is still working", "Closing now stops what it is doing, for example an upload.", "Close anyway")) return;
            foreach (var a in open) await a.CloseAsync();
            _leaving = true;
        }
        catch (Exception ex) { _log.Error("closing an application", ex); _leaving = true; }     // it must never keep the window open
        finally { IsEnabled = true; }
        Close();
    }
}
