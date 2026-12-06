using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using R4N.Launcher.ViewModels;

namespace R4N.Launcher.Views;

public partial class PluginsView : UserControl
{
    public ICommand FocusSearchCommand { get; }

    public PluginsView()
    {
        FocusSearchCommand = new RelayCommand(() => { SearchBox.Focus(); SearchBox.SelectAll(); });
        InitializeComponent();
        InputBindings.Add(new KeyBinding(FocusSearchCommand, Key.F, ModifierKeys.Control));
    }

    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not PluginsViewModel vm) return;
        vm.LoadSettingsView();
        var menu = new ContextMenu { PlacementTarget = SettingsButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        var beta = new MenuItem { Header = "Offer beta versions", IsCheckable = true, IsChecked = vm.IncludeBeta, StaysOpenOnClick = true };
        beta.Click += (_, _) => vm.IncludeBeta = beta.IsChecked;
        menu.Items.Add(beta);
        menu.Items.Add(new Separator());
        menu.Items.Add(new MenuItem { Header = "Add a custom VST3 folder…", Command = vm.AddFolderCommand });
        foreach (var f in vm.CustomFolders)
            menu.Items.Add(new MenuItem { Header = $"Remove  {f}", Command = vm.RemoveFolderCommand, CommandParameter = f });
        menu.Items.Add(new Separator());
        menu.Items.Add(new MenuItem { Header = (Window.GetWindow(this)?.DataContext as MainViewModel)?.Version ?? "R4N Launcher", IsEnabled = false });
        menu.IsOpen = true;
    }
}
