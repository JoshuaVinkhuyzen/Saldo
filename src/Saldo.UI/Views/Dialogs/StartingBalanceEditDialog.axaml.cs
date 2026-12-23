using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Saldo.UI.Controls;

namespace Saldo.UI.Views.Dialogs;

public partial class StartingBalanceEditDialog : UserControl
{
    public StartingBalanceEditDialog() => InitializeComponent();

    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        FirstField.Focus(AmountBox);
    }
}
