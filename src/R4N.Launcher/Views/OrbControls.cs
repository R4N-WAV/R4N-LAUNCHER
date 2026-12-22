using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using R4N.Launcher.Core.Library;
using R4N.Launcher.Core.Operations;
using R4N.Launcher.Services;
using R4N.Launcher.ViewModels;

namespace R4N.Launcher.Views;

/// <summary>An element the scene puts a glass ball behind.</summary>
public interface IOrbHost
{
    FrameworkElement Element { get; }
    ILibraryItem? Item { get; }
    /// <summary>The square the ball belongs to, in the element's own coordinates (the ball is 0.9 of it wide).</summary>
    Rect Cell { get; }
    bool Hot { get; }
    bool Down { get; }
    bool IsHero { get; }
}

/// <summary>The grid of balls (data pack 4.2): equal cells on a centred track, incomplete rows start at its left edge.</summary>
public sealed class OrbGrid : Panel
{
    private OrbLayout _l;
    private double _row;

    protected override Size MeasureOverride(Size available)
    {
        _l = OrbLayout.For(double.IsInfinity(available.Width) ? 1000 : available.Width);
        _row = _l.Cell + OrbLayout.NameBand;
        foreach (UIElement c in InternalChildren)
        {
            c.Measure(new Size(_l.Cell, double.PositiveInfinity));
            _row = Math.Max(_row, c.DesiredSize.Height);      // long names and large text make every row equally taller
        }
        var rows = (InternalChildren.Count + _l.Columns - 1) / _l.Columns;
        return new Size(_l.Width, rows == 0 ? 0 : rows * _row + (rows - 1) * OrbLayout.RowGap);
    }

    protected override Size ArrangeOverride(Size final)
    {
        for (var i = 0; i < InternalChildren.Count; i++)
            InternalChildren[i].Arrange(new Rect(_l.Start + i % _l.Columns * (_l.Cell + _l.Gap), i / _l.Columns * (_row + OrbLayout.RowGap), _l.Cell, _row));
        return final;
    }
}

/// <summary>As tall as it is wide.</summary>
public sealed class SquarePanel : Grid
{
    protected override Size MeasureOverride(Size s)
    {
        var w = double.IsInfinity(s.Width) ? 200 : s.Width;
        base.MeasureOverride(new Size(w, w));
        return new Size(w, w);
    }
}

/// <summary>The real button over a ball: keyboard, touch, screen readers and the name all belong to it.</summary>
public sealed class OrbButton : Button, IOrbHost
{
    public static readonly DependencyProperty NameHiddenProperty = DependencyProperty.Register(nameof(NameHidden), typeof(bool), typeof(OrbButton), new PropertyMetadata(false));
    /// <summary>Esc hides the name until the pointer or the focus leaves and comes back.</summary>
    public bool NameHidden { get => (bool)GetValue(NameHiddenProperty); set => SetValue(NameHiddenProperty, value); }

    public static readonly DependencyProperty NameShownProperty = DependencyProperty.Register(nameof(NameShown), typeof(bool), typeof(OrbButton), new PropertyMetadata(false));
    public bool NameShown { get => (bool)GetValue(NameShownProperty); private set => SetValue(NameShownProperty, value); }
    public static readonly DependencyProperty KeyboardFocusShownProperty = DependencyProperty.Register(nameof(KeyboardFocusShown), typeof(bool), typeof(OrbButton), new PropertyMetadata(false));
    public bool KeyboardFocusShown { get => (bool)GetValue(KeyboardFocusShownProperty); private set => SetValue(KeyboardFocusShownProperty, value); }
    /// <summary>The name is always visible (the producer's Show names, or a ball that has no picture yet).</summary>
    public static readonly DependencyProperty AlwaysNamedProperty = DependencyProperty.Register(nameof(AlwaysNamed), typeof(bool), typeof(OrbButton), new PropertyMetadata(false));
    public bool AlwaysNamed { get => (bool)GetValue(AlwaysNamedProperty); set => SetValue(AlwaysNamedProperty, value); }
    public static readonly DependencyProperty NoPictureProperty = DependencyProperty.Register(nameof(NoPicture), typeof(bool), typeof(OrbButton), new PropertyMetadata(false));
    public bool NoPicture { get => (bool)GetValue(NoPictureProperty); set => SetValue(NoPictureProperty, value); }

    private OrbScene? _scene;

    public OrbButton()
    {
        Loaded += (_, _) => (_scene = OrbScene.For(this))?.Add(this);
        Unloaded += (_, _) => { _scene?.Remove(this); _scene = null; };
    }

    public FrameworkElement Element => this;
    public ILibraryItem? Item => DataContext as ILibraryItem;
    public Rect Cell => new(0, 0, ActualWidth, ActualWidth);
    public bool Hot => IsMouseOver || IsKeyboardFocused;
    public bool Down => IsPressed;
    public bool IsHero => false;

    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == NameShownProperty || e.Property == KeyboardFocusShownProperty) return;
        NameShown = AlwaysNamed || NoPicture || ((Hot || IsPressed) && !NameHidden);
        if (e.Property == IsKeyboardFocusedProperty) KeyboardFocusShown = IsKeyboardFocused && InputManager.Current.MostRecentInputDevice is KeyboardDevice;
        if (e.Property == IsMouseOverProperty || e.Property == IsKeyboardFocusedProperty) { if (!Hot) NameHidden = false; _scene?.Wake(); }
        else if (e.Property == IsPressedProperty || e.Property == DataContextProperty) _scene?.Wake();
    }

    protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); _scene?.Wake(); }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape && !NameHidden) { NameHidden = true; e.Handled = true; return; }
        base.OnKeyDown(e);
    }
}

/// <summary>The place of the ball on a page.</summary>
public sealed class OrbHero : FrameworkElement, IOrbHost
{
    private OrbScene? _scene;

    public OrbHero()
    {
        Loaded += (_, _) => (_scene = OrbScene.For(this))?.Add(this);
        Unloaded += (_, _) => { _scene?.Remove(this); _scene = null; };
        DataContextChanged += (_, _) => _scene?.Wake();
        MouseEnter += (_, _) => _scene?.Wake();
        MouseLeave += (_, _) => _scene?.Wake();
        MouseMove += (_, _) => _scene?.Wake();
    }

    public FrameworkElement Element => this;
    public ILibraryItem? Item => DataContext as ILibraryItem;
    public Rect Cell { get { var d = Math.Min(ActualWidth, ActualHeight); return new((ActualWidth - d) / 2, (ActualHeight - d) / 2, d, d); } }
    public bool Hot => IsMouseOver;
    public bool Down => false;
    public bool IsHero => true;
    protected override void OnRender(DrawingContext dc) => dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
}

/// <summary>What an operation is doing, as light around the ball (data pack 6). It only ever shows the ledger's
/// snapshot: a measured part of a download, a travelling reflection when nothing can be measured, and one sweep when
/// the result was verified. The frame clock runs only while something visibly moves.</summary>
public sealed class OrbRing : FrameworkElement
{
    private static readonly Color Amber = Color.FromRgb(0xF2, 0xB2, 0x4C), Pearl = Color.FromRgb(0xF3, 0xF2, 0xEE), Cool = Color.FromRgb(0xCF, 0xE0, 0xEC);
    private const double Travel = 1800, Sweep = 320, Fade = 120;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private ILibraryItem? _item;
    private OpSnapshot? _last;
    private Glide _fraction = new(0);
    private double _sweepAt = double.NegativeInfinity, _endedAt = double.NegativeInfinity, _startedAt;
    private bool _running;

    public OrbRing()
    {
        IsHitTestVisible = false;
        DataContextChanged += (_, _) => { if (IsLoaded) Attach(); };
        Loaded += (_, _) => Attach();
        Unloaded += (_, _) => Detach();
        IsVisibleChanged += (_, _) => Refresh();
    }

    private double Now => _clock.Elapsed.TotalMilliseconds;

    private void Attach()
    {
        Detach();
        _item = DataContext as ILibraryItem;
        if (_item is null) return;
        _item.PropertyChanged += OnItem;
        _item.Succeeded += OnSucceeded;
        Take(_item.Operation);
    }

    private void Detach()
    {
        if (_item is not null) { _item.PropertyChanged -= OnItem; _item.Succeeded -= OnSucceeded; }
        _item = null;
        _last = null;
        _sweepAt = _endedAt = double.NegativeInfinity;     // an outcome is not replayed when the element comes back
        Stop();
        InvalidateVisual();
    }

    private void OnItem(object? s, System.ComponentModel.PropertyChangedEventArgs e) { if (e.PropertyName == nameof(ILibraryItem.Operation)) Take(_item?.Operation); }
    private void OnSucceeded() { if (Motion.Reduced) return; _sweepAt = Now; Refresh(); }

    private void Take(OpSnapshot? s)
    {
        if (s is null) { if (_last is not null) _endedAt = Now; }
        else
        {
            if (_last?.Ticket != s.Ticket) { _startedAt = Now; _sweepAt = double.NegativeInfinity; }
            if (_last is null || _last.Ticket != s.Ticket || _last.Stage != s.Stage || s.Fraction is null || Motion.Reduced) _fraction.Jump(s.Fraction ?? 0);
            else _fraction.To(s.Fraction.Value, Now, 100);
        }
        _last = s ?? _last;
        if (s is null && _last is null) return;
        Refresh();
    }

    private bool Active => _item?.Operation is not null;
    private bool Travelling => Active && !Motion.Reduced && _last!.Fraction is null && _last.Stage is OpStage.Downloading or OpStage.Checking or OpStage.Installing or OpStage.Verifying;

    private void Refresh()
    {
        InvalidateVisual();
        var now = Now;
        var moving = IsVisible && (Active && Travelling || _fraction.Moving(now) || now - _sweepAt < Sweep || !Active && now - _endedAt < Fade);
        if (moving && !_running) { _running = true; CompositionTarget.Rendering += OnFrame; }
        else if (!moving) Stop();
    }

    private void Stop() { if (_running) { _running = false; CompositionTarget.Rendering -= OnFrame; } }
    private void OnFrame(object? s, EventArgs e) => Refresh();

    protected override void OnRender(DrawingContext dc)
    {
        var d = Math.Min(ActualWidth, ActualHeight);
        if (d < 8) return;
        var c = new Point(ActualWidth / 2, ActualHeight / 2);
        var r = d / 2 * 0.90 - 2;
        var now = Now;
        var since = now - _sweepAt;
        if (since < Sweep)
        {
            var u = since / Sweep;
            var col = Mix(Amber, Pearl, u);
            Arc(dc, c, r, 0, 360 * Glide.EaseOut(Math.Min(1, u * 1.6)), 4, col, 1 - Glide.Settle(Math.Max(0, u * 2 - 1)));
            return;
        }
        if (_last is not { } s) return;
        var alpha = Active ? 1 : 1 - (now - _endedAt) / Fade;
        if (alpha <= 0 || (!Active && Motion.Reduced)) { _last = null; return; }
        var f = _fraction.At(now);
        switch (s.Stage)
        {
            case OpStage.Queued:
                Arc(dc, c, r, -30, 60, 2, Pearl, 0.7 * alpha);
                break;
            case OpStage.Verifying when s.Fraction is not null:
                Arc(dc, c, r, 0, 360, 2.5, Cool, 0.22 * alpha);
                Arc(dc, c, r, 0, 360 * f, 2.5, Cool, alpha);
                break;
            case OpStage.Downloading when s.Fraction is not null:
                Arc(dc, c, r, 0, 360, 4, Amber, 0.18 * alpha);
                Arc(dc, c, r, 0, 360 * f, 4, Amber, alpha);
                break;
            default:
                var col = s.Stage == OpStage.Verifying ? Cool : Amber;
                var w = s.Stage == OpStage.Verifying ? 2.5 : 5;
                Arc(dc, c, r, 0, 360, w, col, (Travelling ? 0.18 : 0.55) * alpha);
                if (Travelling)
                {
                    var at = (now - _startedAt) % Travel / Travel * 360;
                    const int parts = 14;                         // a soft-ended reflection, brightest in its middle
                    for (var i = 0; i < parts; i++) Arc(dc, c, r, at + i * 8, 9, w, col, alpha * Math.Pow(Math.Sin(Math.PI * (i + 0.5) / parts), 2));
                }
                break;
        }
    }

    private static Color Mix(Color a, Color b, double t) => Color.FromRgb((byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));

    /// <summary>Degrees clockwise from twelve o'clock.</summary>
    private static void Arc(DrawingContext dc, Point c, double r, double from, double sweep, double width, Color color, double opacity)
    {
        if (sweep <= 0.2 || opacity <= 0.01) return;
        var brush = new SolidColorBrush(Color.FromArgb((byte)(255 * Math.Clamp(opacity, 0, 1)), color.R, color.G, color.B));
        brush.Freeze();
        var pen = new Pen(brush, width);
        pen.Freeze();
        if (sweep >= 359.9) { dc.DrawEllipse(null, pen, c, r, r); return; }
        Point P(double deg) { var a = (deg - 90) * Math.PI / 180; return new(c.X + r * Math.Cos(a), c.Y + r * Math.Sin(a)); }
        var g = new StreamGeometry();
        using (var x = g.Open()) { x.BeginFigure(P(from), false, false); x.ArcTo(P(from + sweep), new Size(r, r), 0, sweep > 180, SweepDirection.Clockwise, true, false); }
        g.Freeze();
        dc.DrawGeometry(null, pen, g);
    }
}
