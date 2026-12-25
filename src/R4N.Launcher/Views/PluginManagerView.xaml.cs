using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using R4N.Launcher.ViewModels;

namespace R4N.Launcher.Views;

public partial class PluginManagerView : UserControl
{
    public PluginManagerView()
    {
        InitializeComponent();
        InputBindings.Add(new KeyBinding(new RelayCommand(() => { SearchBox.Focus(); SearchBox.SelectAll(); }), Key.F, ModifierKeys.Control));
    }

    /// <summary>ListBox.SelectedItems cannot be bound; the selection is handed to the view model as it changes.</summary>
    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (DataContext is PluginManagerViewModel vm) vm.Selection = PluginList.SelectedItems.OfType<ManagedPlugin>().ToList();
    }

    /// <summary>Arriving on the page: the first row, else the heading.</summary>
    public void FocusEntry() => Dispatcher.BeginInvoke(() =>
    {
        if (PluginList.Items.Count > 0 && PluginList.ItemContainerGenerator.ContainerFromIndex(0) is ListBoxItem row) { row.Focus(); return; }
        Heading.Focus();
    }, DispatcherPriority.Loaded);
}
