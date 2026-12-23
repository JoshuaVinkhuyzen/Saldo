using Avalonia.Controls;
using Avalonia.Interactivity;
using Saldo.UI.Controls;

namespace Saldo.UI.Views.Dialogs;

public partial class CloudPassphraseDialog : UserControl
{
    public CloudPassphraseDialog() => InitializeComponent();

    // Ready to type (not on a phone, where the keyboard would cover the warning: Controls/FirstField).
    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        FirstField.Focus(PassphraseBox);
    }
}
