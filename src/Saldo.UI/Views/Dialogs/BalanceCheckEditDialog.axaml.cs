using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Saldo.UI.Controls;

namespace Saldo.UI.Views.Dialogs;

public partial class BalanceCheckEditDialog : UserControl
{
    public BalanceCheckEditDialog() => InitializeComponent();

    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        if (PlacesList.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(b => b.Classes.Contains("Amount")) is { } amount)
        {
            FirstField.Focus(amount);
        }
    }
}
