using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using R4N.Launcher.Core.Library;
using R4N.Launcher.Services;
using R4N.Launcher.ViewModels;

namespace R4N.Launcher.Views;

/// <summary>The rows of Manage: a plug-in with its versions and action, or an application with its page.</summary>
public sealed class RowTemplates : DataTemplateSelector
{
    public DataTemplate? Product { get; set; }
    public DataTemplate? Tool { get; set; }
    public override DataTemplate? SelectTemplate(object item, DependencyObject container) => item is ToolViewModel ? Tool : Product;
}

/// <summary>The Library and the pages opened from it. Home is one picture at a time (<see cref="StageView"/>) or the list,
/// whose heading, tools and rows share one left edge (ListLayout, from the width actually available).</summary>
public partial class PluginsView : UserControl
{
    private static DependencyProperty Prop<T>(string name, T value) => DependencyProperty.Register(name, typeof(T), typeof(PluginsView), new PropertyMetadata(value));
    public static readonly DependencyProperty GutterProperty = Prop(nameof(Gutter), new Thickness(28, 24, 28, 8));
    public Thickness Gutter { get => (Thickness)GetValue(GutterProperty); set => SetValue(GutterProperty, value); }
    public static readonly DependencyProperty HeadingMarginProperty = Prop(nameof(HeadingMargin), new Thickness(28, 0, 28, 12));
    public Thickness HeadingMargin { get => (Thickness)GetValue(HeadingMarginProperty); set => SetValue(HeadingMarginProperty, value); }
    public static readonly DependencyProperty RowsMarginProperty = Prop(nameof(RowsMargin), new Thickness(28, 0, 28, 0));
    public Thickness RowsMargin { get => (Thickness)GetValue(RowsMarginProperty); set => SetValue(RowsMarginProperty, value); }
    public static readonly DependencyProperty RowsNarrowProperty = Prop(nameof(RowsNarrow), false);
    public bool RowsNarrow { get => (bool)GetValue(RowsNarrowProperty); set => SetValue(RowsNarrowProperty, value); }
    public static readonly DependencyProperty BannerMarginProperty = Prop(nameof(BannerMargin), new Thickness(28, 0, 28, 12));
    public Thickness BannerMargin { get => (Thickness)GetValue(BannerMarginProperty); set => SetValue(BannerMarginProperty, value); }

    public ICommand FocusSearchCommand { get; }
    private double _gridOffset;
    private bool _cameFromPage;
    private PluginsViewModel? _vm;
    private string? _focusedCard;

    public PluginsView()
    {
        FocusSearchCommand = new RelayCommand(() => _vm?.SearchCommand.Execute(null));
        InitializeComponent();
        InputBindings.Add(new KeyBinding(FocusSearchCommand, Key.F, ModifierKeys.Control));
        MouseUp += (_, e) => { if (e.ChangedButton == MouseButton.XButton1) _vm?.BackCommand.Execute(null); };
        DataContextChanged += (_, e) =>
        {
            if (_vm is not null) { _vm.Navigated -= OnNavigated; _vm.PropertyChanged -= OnVmChanged; _vm.SectionsChanged -= OnSections; _vm.SearchAsked -= OnSearchAsked; }
            _vm = e.NewValue as PluginsViewModel;
            if (_vm is not null) { _vm.Navigated += OnNavigated; _vm.PropertyChanged += OnVmChanged; _vm.SectionsChanged += OnSections; _vm.SearchAsked += OnSearchAsked; }
        };
        // remember the last card that had keyboard focus, so Home can return to it
        Cards.GotKeyboardFocus += (_, e) => { if (e.NewFocus is DependencyObject d && CardIdOf(d) is { } id) _focusedCard = id; };
        DetailPage.SizeChanged += (_, e) => LayoutHero(HeroArt, HeroInfo, e.NewSize.Width);
        ToolPage.SizeChanged += (_, e) => LayoutHero(ToolArt, ToolInfo, e.NewSize.Width);
    }

    private void OnSearchAsked() => Dispatcher.BeginInvoke(() => { SearchBox.Focus(); SearchBox.SelectAll(); }, DispatcherPriority.Loaded);

    private void OnGridSize(object sender, SizeChangedEventArgs e) => Layout(e.NewSize.Width);

    private void Layout(double width)
    {
        var l = ListLayout.For(width);
        Gutter = new Thickness(l.Start, 24, l.Start, 8);
        HeadingMargin = new Thickness(l.Start, 0, l.Start, ListLayout.HeadingGap);
        RowsMargin = new Thickness(l.Start, 0, l.Start, 0);
        BannerMargin = new Thickness(l.Start, 0, l.Start, 12);
        RowsNarrow = width - 2 * l.Start < 640;
    }

    /// <summary>A narrow page stacks the picture above the name and actions.</summary>
    private static void LayoutHero(FrameworkElement art, FrameworkElement info, double width)
    {
        var narrow = width < 900;
        Grid.SetRow(info, narrow ? 1 : 0);
        Grid.SetColumn(info, narrow ? 0 : 1);
        Grid.SetColumnSpan(info, narrow ? 2 : 1);
        info.Margin = narrow ? new Thickness(0, 12, 0, 0) : new Thickness(28, 12, 0, 0);
        art.Width = narrow ? Math.Min(560, Math.Max(280, width - 60)) : 420;
        art.Height = Math.Round(art.Width / 1.6);
        art.HorizontalAlignment = HorizontalAlignment.Left;
    }

    private void OnVmChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PluginsViewModel.ShowManage)) { TellScreenReaders(); if (_vm?.StageUp == true) Stage.TakeFocus(details: false); }
        if (e.PropertyName == nameof(PluginsViewModel.ViewerOpen) && _vm is not null)
            Dispatcher.BeginInvoke(() =>
            {
                if (_vm.ViewerOpen) { FrameProbe.Measure("open-viewer"); Motion.Enter(Viewer, 0, 140); ViewerClose.Focus(); }
                else FocusFirstButton(_vm.HasTool ? ToolPage : DetailPage);
            }, DispatcherPriority.Input);
    }

    /// <summary>Into a page: remember the grid's scroll position, show the page from its top with focus on Back.
    /// Back (or Home): restore the scroll position and focus the cover of the card the page was opened from.</summary>
    private void OnNavigated(bool entered)
    {
        FrameProbe.Measure(entered ? "open-page" : "back-to-grid");
        if (entered)
        {
            _cameFromPage = true;
            _gridOffset = GridScroll.VerticalOffset;
            var (page, back) = _vm?.HasTool == true ? (ToolPage, ToolBackButton) : (DetailPage, BackButton);
            page.ScrollToTop();
            Motion.Enter(page);
            Dispatcher.BeginInvoke(() => back.Focus(), DispatcherPriority.Input);
            return;
        }
        if (_vm?.StageUp == true) { Stage.TakeFocus(details: _cameFromPage); _cameFromPage = false; return; }
        _cameFromPage = false;
        Motion.Enter(GridPage, 6);
        Dispatcher.BeginInvoke(() =>
        {
            GridScroll.ScrollToVerticalOffset(_gridOffset);
            if (_vm?.ReturnTo is { } id && FindOpen(id) is { } b) b.Focus();
        }, DispatcherPriority.Loaded);
    }

    /// <summary>Home arrived: the card that last had focus, else the page heading.</summary>
    public void FocusHome() => Dispatcher.BeginInvoke(() =>
    {
        if (_vm?.StageUp == true) { Stage.TakeFocus(details: _vm.ReturnTo is { } r && r == _vm.StageItem?.Id); return; }
        var id = _vm?.ReturnTo ?? _focusedCard;
        if (id is not null && FindOpen(id) is { IsVisible: true } b) { b.Focus(); return; }
        HomeHeading.Focus();
        Keyboard.Focus(HomeHeading);
    }, DispatcherPriority.Loaded);

    private string? _pendingFocus;

    /// <summary>The list was rebuilt (a check, a filter, an installation): the focus stays on the same product, or goes to
    /// the next one that is still there, or to the search box. Typing in the search box keeps its focus.</summary>
    private void OnSections(IReadOnlyList<string> before, IReadOnlyList<string> after)
    {
        TellScreenReaders();
        if (!Cards.IsKeyboardFocusWithin || _focusedCard is not { } id) return;
        _pendingFocus = LibraryProjection.Neighbour(before, after.ToHashSet(), id) ?? "";
        Dispatcher.BeginInvoke(() =>
        {
            if (_pendingFocus is not { } to || _vm?.IsGrid != true) return;
            _pendingFocus = null;
            if (to.Length > 0 && FindOpen(to) is { } b) b.Focus(); else SearchBox.Focus();
        }, DispatcherPriority.Loaded);
    }

    /// <summary>WPF keeps what it last told a screen reader about a list, also after the list changed its template or its
    /// entries. Once the new ones are laid out, that is forgotten; without a screen reader there is nothing to do.</summary>
    private void TellScreenReaders() => Dispatcher.BeginInvoke(() =>
    {
        if (UIElementAutomationPeer.FromElement(Cards) is not { } peer) return;
        Forget(peer);
        peer.RaiseAutomationEvent(AutomationEvents.StructureChanged);

        static void Forget(AutomationPeer p)
        {
            p.ResetChildrenCache();
            foreach (var c in p.GetChildren() ?? []) Forget(c);
        }
    }, DispatcherPriority.Loaded);

    private static string? CardIdOf(DependencyObject d)
    {
        for (var x = d; x is not null; x = VisualTreeHelper.GetParent(x)) if (x is FrameworkElement { DataContext: ILibraryItem i }) return i.Id;
        return null;
    }

    private Button? FindOpen(string id) => Find<Button>(Cards, b => b.Tag as string == "open" && b.DataContext is ILibraryItem i && i.Id == id);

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
