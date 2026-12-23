using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Saldo.UI.Controls;

namespace Saldo.UI.Views.Dialogs;

public partial class DebtBalanceEditDialog : UserControl
{
    public DebtBalanceEditDialog() => InitializeComponent();

    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        FirstField.Focus(OwedBox);
    }
}
