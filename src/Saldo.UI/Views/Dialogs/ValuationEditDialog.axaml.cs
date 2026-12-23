using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Saldo.UI.Controls;
using Saldo.Presentation.ViewModels;

namespace Saldo.UI.Views.Dialogs;

public partial class ValuationEditDialog : UserControl
{
    public ValuationEditDialog() => InitializeComponent();

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);

        // After "Save and add another" the next keystrokes are the next holding's value.
        if (DataContext is ValuationEditViewModel viewModel)
        {
            viewModel.ReadyForNext += (_, _) => ValueBox.Focus();
        }
    }

    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        FirstField.Focus(ValueBox);
    }
}
