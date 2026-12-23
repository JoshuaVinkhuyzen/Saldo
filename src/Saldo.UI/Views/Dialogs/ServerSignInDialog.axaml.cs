using Avalonia.Controls;
using Avalonia.Interactivity;
using Saldo.UI.Controls;

namespace Saldo.UI.Views.Dialogs;

public partial class ServerSignInDialog : UserControl
{
    public ServerSignInDialog() => InitializeComponent();

    // Connecting again: the address and name are there already, so the password is what is typed.
    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        FirstField.Focus(string.IsNullOrEmpty(AddressBox.Text) ? AddressBox : PasswordBox);
    }
}
