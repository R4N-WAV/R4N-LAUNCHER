using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using R4N.Launcher.ViewModels;

namespace R4N.Launcher.Views;

public partial class PromptsView : UserControl
{
    public ICommand FocusSearchCommand { get; }

    public PromptsView()
    {
        FocusSearchCommand = new RelayCommand(() => { SearchBox.Focus(); SearchBox.SelectAll(); });
        InitializeComponent();
        InputBindings.Add(new KeyBinding(FocusSearchCommand, Key.F, ModifierKeys.Control));
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is PromptsViewModel old) old.FocusTitleRequested -= FocusTitle;
            if (e.NewValue is PromptsViewModel vm) vm.FocusTitleRequested += FocusTitle;
        };
    }

    /// <summary>A click on a row opens it, also when that row is already selected (only the selection change
    /// opened a prompt in 1.0.1). Clicks on the row's own buttons (Copy, Pin) are theirs.</summary>
    private void OnRowClick(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is not PromptsViewModel vm || e.OriginalSource is not DependencyObject d) return;
        for (var x = d; x is not null && x != PromptList; x = System.Windows.Media.VisualTreeHelper.GetParent(x) ?? LogicalTreeHelper.GetParent(x))
        {
            if (x is System.Windows.Controls.Primitives.ButtonBase) return;
            if (x is ListBoxItem { DataContext: PromptItem item }) { vm.Activate(item); return; }
        }
    }

    private void OnRowKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || DataContext is not PromptsViewModel vm) return;
        if ((Keyboard.FocusedElement as FrameworkElement)?.DataContext is PromptItem item) { vm.Activate(item); e.Handled = true; }
    }

    private void FocusTitle() => Dispatcher.BeginInvoke(() => { TitleBox.Focus(); TitleBox.SelectAll(); }, System.Windows.Threading.DispatcherPriority.Input);
}
