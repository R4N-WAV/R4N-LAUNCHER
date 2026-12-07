using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using R4N.Launcher.ViewModels;

namespace R4N.Launcher.Views;

/// <summary>Prompts: list 29-35 % of the workspace (240-340 DIP) beside a flexible editor; when 240 + 16 + 360 DIP
/// no longer fit, one pane at a time with Back restoring the list's filter, scroll and focus.</summary>
public partial class PromptsView : UserControl
{
    public const double ListMin = 240, ListMax = 340, Gap = 16, EditorMin = 360;
    public ICommand FocusSearchCommand { get; }
    private bool _narrow, _showEditor;
    private PromptsViewModel? _vm;
    private Guid? _lastRow;

    public PromptsView()
    {
        FocusSearchCommand = new RelayCommand(() => { if (_narrow) ShowList(); SearchBox.Focus(); SearchBox.SelectAll(); });
        InitializeComponent();
        InputBindings.Add(new KeyBinding(FocusSearchCommand, Key.F, ModifierKeys.Control));
        DataContextChanged += (_, e) =>
        {
            if (_vm is not null) { _vm.FocusTitleRequested -= FocusTitle; _vm.Opened -= OnOpened; _vm.FocusRequested -= OnFocusRequested; }
            _vm = e.NewValue as PromptsViewModel;
            if (_vm is not null) { _vm.FocusTitleRequested += FocusTitle; _vm.Opened += OnOpened; _vm.FocusRequested += OnFocusRequested; }
        };
        Panes.SizeChanged += (_, e) => Layout(e.NewSize.Width);
    }

    private void Layout(double width)
    {
        _narrow = width < ListMin + Gap + EditorMin;
        if (!_narrow)
        {
            ListColumn.Width = new GridLength(Math.Clamp(Math.Round(width * 0.32), ListMin, ListMax));
            DividerColumn.Width = new GridLength(Gap + 1);
            EditorColumn.Width = new GridLength(1, GridUnitType.Star);
            ListPane.Visibility = Visibility.Visible;
            EditorPane.Visibility = Visibility.Visible;
            Divider.Visibility = Visibility.Visible;
            BackToList.Visibility = Visibility.Collapsed;
            Grid.SetColumn(EditorPane, 2);
            return;
        }
        ListColumn.Width = new GridLength(1, GridUnitType.Star);
        DividerColumn.Width = new GridLength(0);
        EditorColumn.Width = new GridLength(0);
        Divider.Visibility = Visibility.Collapsed;
        Grid.SetColumn(EditorPane, 0);
        Apply();
    }

    private void Apply()
    {
        if (!_narrow) return;
        var editor = _showEditor && _vm?.HasEditor == true;
        ListPane.Visibility = editor ? Visibility.Collapsed : Visibility.Visible;
        EditorPane.Visibility = editor ? Visibility.Visible : Visibility.Collapsed;
        BackToList.Visibility = editor ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnOpened(Guid? id)
    {
        if (id is { } g) _lastRow = g;
        _showEditor = id is not null;
        Apply();
    }

    private void ShowList()
    {
        _showEditor = false;
        Apply();
    }

    /// <summary>Back (narrow): the list as it was (filter and scroll are untouched), focus on the prompt's row.</summary>
    private void OnBackToList(object sender, RoutedEventArgs e)
    {
        ShowList();
        OnFocusRequested(_lastRow);
    }

    private void OnFocusRequested(Guid? id) => Dispatcher.BeginInvoke(() =>
    {
        if (id is { } g && _vm?.Items.FirstOrDefault(i => i.Id == g) is { } item)
        {
            PromptList.ScrollIntoView(item);
            if (PromptList.ItemContainerGenerator.ContainerFromItem(item) is ListBoxItem row) { row.Focus(); return; }
        }
        NewButton.Focus();
    }, DispatcherPriority.Loaded);

    /// <summary>Arriving on Prompts: the open prompt's row, else the first row, else New prompt.</summary>
    public void FocusEntry() => Dispatcher.BeginInvoke(() =>
    {
        if (_vm?.Selected is { } s) { OnFocusRequested(s.Id); return; }
        if (_vm?.Items.FirstOrDefault() is { } first) { OnFocusRequested(first.Id); return; }
        Heading.Focus();
    }, DispatcherPriority.Loaded);

    private void OnMenuButton(object sender, RoutedEventArgs e)
    {
        if (sender is Button { ContextMenu: { } m } b)
        {
            m.PlacementTarget = b;
            m.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            m.DataContext = DataContext;
            m.IsOpen = true;
        }
    }

    /// <summary>A click on a row opens it, also when that row is already selected (only the selection change
    /// opened a prompt in 1.0.1).</summary>
    private void OnRowClick(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is not PromptsViewModel vm || e.OriginalSource is not DependencyObject d) return;
        for (var x = d; x is not null && x != PromptList; x = System.Windows.Media.VisualTreeHelper.GetParent(x) ?? LogicalTreeHelper.GetParent(x))
        {
            if (x is System.Windows.Controls.Primitives.ButtonBase) return;
            if (x is ListBoxItem { DataContext: PromptItem item }) { vm.Activate(item); _showEditor = true; Apply(); return; }
        }
    }

    private void OnRowKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || DataContext is not PromptsViewModel vm) return;
        if ((Keyboard.FocusedElement as FrameworkElement)?.DataContext is PromptItem item)
        {
            vm.Activate(item);
            _showEditor = true;
            Apply();
            if (_narrow) Dispatcher.BeginInvoke(() => TitleBox.Focus(), DispatcherPriority.Input);
            e.Handled = true;
        }
    }

    private void FocusTitle() => Dispatcher.BeginInvoke(() => { _showEditor = true; Apply(); TitleBox.Focus(); TitleBox.SelectAll(); }, DispatcherPriority.Input);
}
