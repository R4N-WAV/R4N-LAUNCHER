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

    private void FocusTitle() => Dispatcher.BeginInvoke(() => { TitleBox.Focus(); TitleBox.SelectAll(); }, System.Windows.Threading.DispatcherPriority.Input);
}
