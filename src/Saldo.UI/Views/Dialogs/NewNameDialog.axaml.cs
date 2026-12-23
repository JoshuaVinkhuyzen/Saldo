using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace Saldo.UI.Views.Dialogs;

public partial class NewNameDialog : UserControl
{
    public NewNameDialog() => InitializeComponent();

    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        Dispatcher.UIThread.Post(() => NameBox.Focus(), DispatcherPriority.Loaded);
    }
}
