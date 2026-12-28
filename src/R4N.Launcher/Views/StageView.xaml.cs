using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using R4N.Launcher.Core.Library;
using R4N.Launcher.Services;
using R4N.Launcher.ViewModels;

namespace R4N.Launcher.Views;

/// <summary>The names under the picture: one line spread over the width, or rows when the window is narrow.</summary>
public sealed class SpreadPanel : Panel
{
    private const double Gap = 14, Widest = 120;

    protected override Size MeasureOverride(Size available)
    {
        foreach (UIElement c in Children) c.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var w = double.IsInfinity(available.Width) ? Children.Cast<UIElement>().Sum(c => c.DesiredSize.Width + Gap) : available.Width;
        var rows = StageRow.Place(Widths(), w, Gap, Widest).Select(s => s.Row + 1).DefaultIfEmpty(0).Max();
        return new Size(w, rows * RowHeight());
    }

    protected override Size ArrangeOverride(Size final)
    {
        var slots = StageRow.Place(Widths(), final.Width, Gap, Widest);
        var h = RowHeight();
        for (var i = 0; i < Children.Count; i++) Children[i].Arrange(new Rect(new Point(slots[i].X, slots[i].Row * h), new Size(Children[i].DesiredSize.Width, h)));
        return final;
    }

    private List<double> Widths() => Children.Cast<UIElement>().Select(c => c.DesiredSize.Width).ToList();
    private double RowHeight() => Children.Cast<UIElement>().Select(c => c.DesiredSize.Height).DefaultIfEmpty(0).Max();
}

/// <summary>The Library as pictures: one plug-in or application fills the window. Choosing one plays its short film once,
/// which ends on its still; then nothing runs. With reduced motion, or with a film missing or damaged,
/// the still simply takes its place. The words and buttons never wait for either.</summary>
public partial class StageView : UserControl
{
    public static readonly DependencyProperty NameSizeProperty = DependencyProperty.Register(nameof(NameSize), typeof(double), typeof(StageView), new PropertyMetadata(88.0));
    public double NameSize { get => (double)GetValue(NameSizeProperty); set => SetValue(NameSizeProperty, value); }
    public static readonly DependencyProperty SideProperty = DependencyProperty.Register(nameof(Side), typeof(Thickness), typeof(StageView), new PropertyMetadata(new Thickness(36, 0, 36, 0)));
    public Thickness Side { get => (Thickness)GetValue(SideProperty); set => SetValue(SideProperty, value); }

    private PluginsViewModel? _vm;
    private string? _shown;                      // whose picture is up, or on its way
    private int _turn;                           // counts the choices: whatever an older one still brings is dropped
    private FilmPlayer? _film;
    private readonly DispatcherTimer _settle = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(70) };
    private int _wheelAt;

    public StageView()
    {
        InitializeComponent();
        _settle.Tick += (_, _) => { _settle.Stop(); Change(); };
        DataContextChanged += (_, e) =>
        {
            if (_vm is not null) _vm.PropertyChanged -= OnVmChanged;
            _vm = e.NewValue as PluginsViewModel;
            if (_vm is not null) { _vm.PropertyChanged += OnVmChanged; Want(); }
        };
        IsVisibleChanged += (_, _) => { if (IsVisible) Want(); else Rest(); };
        SizeChanged += (_, e) =>
        {
            NameSize = e.NewSize.Width < 900 || e.NewSize.Height < 620 ? 60 : 88;
            Side = e.NewSize.Width < 900 ? new Thickness(20, 0, 20, 0) : new Thickness(36, 0, 36, 0);
            CornerShade.Width = e.NewSize.Width < 1000 ? e.NewSize.Width * 1.45 : double.NaN;       // the words take more of a small window
            CornerShade.HorizontalAlignment = e.NewSize.Width < 1000 ? HorizontalAlignment.Left : HorizontalAlignment.Stretch;
        };
        PreviewMouseWheel += OnWheel;
        Shade(10, 10, 11);
    }

    private void OnVmChanged(object? s, System.ComponentModel.PropertyChangedEventArgs e) { if (e.PropertyName == nameof(PluginsViewModel.StageItem)) Want(); }

    // ---- choosing -------------------------------------------------------------------------------------------------

    /// <summary>Holding an arrow key passes many names; only where it stops is a picture fetched.</summary>
    private void Want()
    {
        if (!IsVisible || _vm?.StageItem is not { } item) return;
        Names.ScrollIntoView(item);
        if (item.Id == _shown) return;
        _settle.Stop();
        if (_shown is null) Change(); else _settle.Start();
    }

    private void OnWheel(object sender, MouseWheelEventArgs e)
    {
        if (_vm is null) return;
        e.Handled = true;
        if (Environment.TickCount - _wheelAt < 260) return;     // a touchpad sends dozens of small turns
        _wheelAt = Environment.TickCount;
        _vm.StepStage(e.Delta < 0 ? 1 : -1);
    }

    private void OnNamesDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject d && ItemsControl.ContainerFromElement(Names, d) is ListBoxItem) _vm?.StageItem?.OpenCommand.Execute(null);
    }

    /// <summary>Focus on the chosen name, or on Details when the producer comes back from its page.</summary>
    public void TakeFocus(bool details) => Dispatcher.BeginInvoke(() =>
    {
        if (!IsVisible) return;
        if (details && FindOpen(Words) is { } b) { b.Focus(); return; }
        if (_vm?.StageItem is { } i && Names.ItemContainerGenerator.ContainerFromItem(i) is ListBoxItem c) c.Focus(); else Names.Focus();
    }, DispatcherPriority.Loaded);

    private static Button? FindOpen(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var c = VisualTreeHelper.GetChild(root, i);
            if (c is Button { Tag: "open" } b) return b;
            if (FindOpen(c) is { } hit) return hit;
        }
        return null;
    }

    // ---- the picture ------------------------------------------------------------------------------------------------

    private int PixelWidth => (int)Math.Ceiling(Math.Max(ActualWidth, ActualHeight * 1.6) * VisualTreeHelper.GetDpi(this).PixelsPerDip);

    private void Change()
    {
        if (!IsVisible || _vm?.StageItem is not { } item) return;
        FrameProbe.Measure("change-picture");
        var turn = ++_turn;
        _shown = item.Id;
        StopFilm();
        Motion.Enter(Words, 10, 220);
        var p = _vm.Art.Picture(item.Id);
        if (p is null) Shade(10, 10, 11); else Shade(p.R, p.G, p.B);
        if (!Motion.Reduced && _vm.Art.Film(item.Id) is { } film)
        {
            _film = new FilmPlayer(film, () => OnFilmStarted(turn), complete => OnFilmEnded(turn, complete));
            _ = _vm.Art.StillAsync(item.Id, PixelWidth);   // ready behind the film before it ends
            return;
        }
        ShowStill(turn, 260);
    }

    private async void ShowStill(int turn, int ms)
    {
        if (_vm is null || _shown is not { } id) return;
        var img = await _vm.Art.StillAsync(id, PixelWidth);
        if (turn != _turn) return;
        Next.BeginAnimation(OpacityProperty, null);
        if (ms == 0 || Motion.Reduced) { Still.Source = img; Next.Source = null; Next.Opacity = 0; }
        else
        {
            Next.Source = img;
            var a = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(ms));
            a.Completed += (_, _) =>
            {
                if (turn != _turn) return;
                Still.Source = img;
                Next.BeginAnimation(OpacityProperty, null);
                Next.Opacity = 0;
                Next.Source = null;
            };
            if (img is null) Still.Source = null; else Next.BeginAnimation(OpacityProperty, a);
        }
        _vm.StageShown();
    }

    private void OnFilmStarted(int turn)
    {
        if (turn != _turn) return;
        Film.Source = _film!.Picture;
        var a = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160));
        a.Completed += (_, _) => { if (turn == _turn) ShowStill(turn, 0); };     // under the film, unseen
        Film.BeginAnimation(OpacityProperty, a);
    }

    private void OnFilmEnded(int turn, bool complete)
    {
        if (turn != _turn) return;
        if (!complete) { StopFilm(); ShowStill(turn, 260); return; }
        var a = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(420));
        a.Completed += (_, _) => { if (turn == _turn) StopFilm(); };
        Film.BeginAnimation(OpacityProperty, a);
    }

    /// <summary>Between two choices no decoder, clock or timer is left running.</summary>
    private void StopFilm()
    {
        _film?.Dispose();
        _film = null;
        Film.BeginAnimation(OpacityProperty, null);
        Film.Opacity = 0;
        Film.Source = null;
    }

    /// <summary>Out of sight: the film stops where it is, and the still is what the producer comes back to.</summary>
    private void Rest()
    {
        _settle.Stop();
        if (_film is null) return;
        StopFilm();
        ShowStill(_turn, 0);
    }

    private void Shade(byte r, byte g, byte b)
    {
        Color C(double a) => Color.FromArgb((byte)(a * 255), r, g, b);
        Brush Frozen(Brush x) { x.Freeze(); return x; }
        CornerShade.Fill = Frozen(new RadialGradientBrush
        {
            Center = new Point(0, 1), GradientOrigin = new Point(0, 1), RadiusX = 1.15, RadiusY = 1.0,
            GradientStops = [new(C(.94), .20), new(C(.58), .42), new(C(0), .64)],
        });
        TopShade.Fill = Frozen(new LinearGradientBrush([new(C(.72), 0), new(C(0), 1)], 90));
        BottomShade.Fill = Frozen(new LinearGradientBrush([new(C(0), 0), new(C(.90), .72)], 90));
    }
}
