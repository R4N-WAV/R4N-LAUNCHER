using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using R4N.Launcher.Services;
using R4N.Launcher.ViewModels;

namespace R4N.Launcher.Views;

/// <summary>The Library: one left-aligned workspace (heading, tools and first card share the left edge), two equal
/// columns whenever two 288 DIP cards fit, one otherwise; cards switch to a stacked composition when narrow.
/// Proportions come from the logical width actually available (Data Pack §6).</summary>
public partial class PluginsView : UserControl
{
    public const double MinCard = 288, WideCard = 440;

    public static readonly DependencyProperty ColumnsProperty = DependencyProperty.Register(nameof(Columns), typeof(int), typeof(PluginsView), new PropertyMetadata(2));
    public int Columns { get => (int)GetValue(ColumnsProperty); set => SetValue(ColumnsProperty, value); }
    public static readonly DependencyProperty CardWideProperty = DependencyProperty.Register(nameof(CardWide), typeof(bool), typeof(PluginsView), new PropertyMetadata(true));
    public bool CardWide { get => (bool)GetValue(CardWideProperty); set => SetValue(CardWideProperty, value); }
    public static readonly DependencyProperty ArtSizeProperty = DependencyProperty.Register(nameof(ArtSize), typeof(double), typeof(PluginsView), new PropertyMetadata(192.0));
    public double ArtSize { get => (double)GetValue(ArtSizeProperty); set => SetValue(ArtSizeProperty, value); }
    public static readonly DependencyProperty GutterProperty = DependencyProperty.Register(nameof(Gutter), typeof(Thickness), typeof(PluginsView), new PropertyMetadata(new Thickness(24, 24, 24, 8)));
    public Thickness Gutter { get => (Thickness)GetValue(GutterProperty); set => SetValue(GutterProperty, value); }
    public static readonly DependencyProperty CardsMarginProperty = DependencyProperty.Register(nameof(CardsMargin), typeof(Thickness), typeof(PluginsView), new PropertyMetadata(new Thickness(24, 4, 8, 24)));
    public Thickness CardsMargin { get => (Thickness)GetValue(CardsMarginProperty); set => SetValue(CardsMarginProperty, value); }
    public static readonly DependencyProperty CardMarginProperty = DependencyProperty.Register(nameof(CardMargin), typeof(Thickness), typeof(PluginsView), new PropertyMetadata(new Thickness(0, 0, 16, 16)));
    public Thickness CardMargin { get => (Thickness)GetValue(CardMarginProperty); set => SetValue(CardMarginProperty, value); }
    public static readonly DependencyProperty BannerMarginProperty = DependencyProperty.Register(nameof(BannerMargin), typeof(Thickness), typeof(PluginsView), new PropertyMetadata(new Thickness(24, 0, 24, 12)));
    public Thickness BannerMargin { get => (Thickness)GetValue(BannerMarginProperty); set => SetValue(BannerMarginProperty, value); }

    public ICommand FocusSearchCommand { get; }
    private double _gridOffset;
    private PluginsViewModel? _vm;
    private string? _focusedCard;

    public PluginsView()
    {
        FocusSearchCommand = new RelayCommand(() => { if (_vm?.IsGrid == true) { SearchBox.Focus(); SearchBox.SelectAll(); } });
        InitializeComponent();
        InputBindings.Add(new KeyBinding(FocusSearchCommand, Key.F, ModifierKeys.Control));
        MouseUp += (_, e) => { if (e.ChangedButton == MouseButton.XButton1) _vm?.BackCommand.Execute(null); };
        DataContextChanged += (_, e) =>
        {
            if (_vm is not null) { _vm.Navigated -= OnNavigated; _vm.PropertyChanged -= OnVmChanged; }
            _vm = e.NewValue as PluginsViewModel;
            if (_vm is not null) { _vm.Navigated += OnNavigated; _vm.PropertyChanged += OnVmChanged; }
        };
        // remember the last card that had keyboard focus, so Home can return to it
        Cards.GotKeyboardFocus += (_, e) => { if (e.NewFocus is DependencyObject d && CardIdOf(d) is { } id) _focusedCard = id; };
        DetailPage.SizeChanged += (_, e) => LayoutHero(e.NewSize.Width);
    }

    private void OnGridSize(object sender, SizeChangedEventArgs e) => Layout(e.NewSize.Width);

    private void Layout(double width)
    {
        var gutter = width >= 1100 ? 32 : 24;
        var gap = width >= 1500 ? 20 : 16;
        var available = Math.Max(0, width - 2 * gutter);
        var cols = available >= 2 * MinCard + gap ? 2 : 1;
        var card = (available - gap * (cols - 1)) / cols;
        Columns = cols;
        CardWide = card >= WideCard;
        ArtSize = CardWide ? Math.Clamp(Math.Round(card * 0.36 / 8) * 8, 160, 240) : Math.Clamp(Math.Round(card * 0.5 / 8) * 8, 160, 208);
        Gutter = new Thickness(gutter, 24, gutter, 8);
        CardsMargin = new Thickness(gutter, 4, gutter - gap, 24);
        CardMargin = new Thickness(0, 0, gap, gap);
        BannerMargin = new Thickness(gutter, 0, gutter, 12);
    }

    /// <summary>A narrow page stacks the cover above the name and actions.</summary>
    private void LayoutHero(double width)
    {
        var narrow = width < 720;
        Grid.SetRow(HeroInfo, narrow ? 1 : 0);
        Grid.SetColumn(HeroInfo, narrow ? 0 : 1);
        Grid.SetColumnSpan(HeroInfo, narrow ? 2 : 1);
        HeroInfo.Margin = narrow ? new Thickness(0, 20, 0, 0) : new Thickness(28, 0, 0, 0);
        HeroArt.Width = HeroArt.Height = narrow ? 200 : width >= 1200 ? 280 : 240;
    }

    private void OnVmChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PluginsViewModel.ViewerOpen) && _vm is not null)
            Dispatcher.BeginInvoke(() =>
            {
                if (_vm.ViewerOpen) { FrameProbe.Measure("open-viewer"); Motion.Enter(Viewer, 0, 140); ViewerClose.Focus(); }
                else FocusFirstButton(DetailPage);
            }, DispatcherPriority.Input);
    }

    /// <summary>Into a page: remember the grid's scroll position, show the page from its top with focus on Back.
    /// Back (or Home): restore the scroll position and focus the cover of the card the page was opened from.</summary>
    private void OnNavigated(bool entered)
    {
        FrameProbe.Measure(entered ? "open-page" : "back-to-grid");
        if (entered)
        {
            _gridOffset = GridScroll.VerticalOffset;
            DetailPage.ScrollToTop();
            Motion.Enter(DetailPage);
            Dispatcher.BeginInvoke(() => BackButton.Focus(), DispatcherPriority.Input);
            return;
        }
        Motion.Enter(GridPage, 6);
        Dispatcher.BeginInvoke(() =>
        {
            GridScroll.ScrollToVerticalOffset(_gridOffset);
            if (_vm?.ReturnTo is { } id && FindCard(id) is { } card && FindOpenButton(card) is { } b) b.Focus();
        }, DispatcherPriority.Loaded);
    }

    /// <summary>Home arrived: the card that last had focus, else the page heading.</summary>
    public void FocusHome() => Dispatcher.BeginInvoke(() =>
    {
        var id = _vm?.ReturnTo ?? _focusedCard;
        if (id is not null && FindCard(id) is { } card && FindOpenButton(card) is { } b && b.IsVisible) { b.Focus(); return; }
        HomeHeading.Focus();
        Keyboard.Focus(HomeHeading);
    }, DispatcherPriority.Loaded);

    private string? CardIdOf(DependencyObject d)
    {
        for (var x = d; x is not null && x != Cards; x = VisualTreeHelper.GetParent(x))
            if (x is Border { Tag: string id } && id.StartsWith("r4n.", StringComparison.Ordinal)) return id;
        return null;
    }

    private Border? FindCard(string id)
    {
        for (var i = 0; i < Cards.Items.Count; i++)
            if (Cards.ItemContainerGenerator.ContainerFromIndex(i) is DependencyObject c && Find<Border>(c, b => b.Tag as string == id) is { } card)
                return card;
        return null;
    }

    private static Button? FindOpenButton(DependencyObject root) => Find<Button>(root, b => b.Tag as string == "open");

    private static void FocusFirstButton(DependencyObject root) => Find<Button>(root, b => b.IsVisible && b.IsEnabled)?.Focus();

    private static T? Find<T>(DependencyObject root, Func<T, bool> match) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var c = VisualTreeHelper.GetChild(root, i);
            if (c is T t && match(t)) return t;
            if (Find(c, match) is { } hit) return hit;
        }
        return null;
    }
}
