using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using R4N.Launcher.Services;
using R4N.Launcher.ViewModels;

namespace R4N.Launcher.Views;

public partial class PluginsView : UserControl
{
    public static readonly DependencyProperty ColumnsProperty = DependencyProperty.Register(nameof(Columns), typeof(int), typeof(PluginsView), new PropertyMetadata(2));
    /// <summary>Two columns in a centred 700-780 px gallery; one column when the window is narrow.</summary>
    public int Columns { get => (int)GetValue(ColumnsProperty); set => SetValue(ColumnsProperty, value); }

    public ICommand FocusSearchCommand { get; }
    private double _gridOffset;
    private PluginsViewModel? _vm;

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
    }

    private void OnGridSize(object sender, SizeChangedEventArgs e) => Columns = e.NewSize.Width >= 700 ? 2 : 1;

    private void OnVmChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PluginsViewModel.ViewerOpen) && _vm is not null)
            Dispatcher.BeginInvoke(() =>
            {
                if (_vm.ViewerOpen) { FrameProbe.Measure("open-viewer"); Motion.Enter(Viewer, 0, 140); ViewerClose.Focus(); }
                else FocusFirstButton(DetailPage);
            }, DispatcherPriority.Input);
    }

    /// <summary>Into a page: remember the grid's scroll position, show the page from its top. Back: restore the
    /// scroll position and put keyboard focus on the cover of the card the page was opened from.</summary>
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
