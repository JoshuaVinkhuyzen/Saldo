using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Saldo.UI.Controls;
using Saldo.Presentation.ViewModels;

namespace Saldo.UI.Views.Dialogs;

public partial class EntryEditDialog : UserControl
{
    public EntryEditDialog() => InitializeComponent();

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);

        // After "Save and add another" the next keystrokes are the next amount.
        if (DataContext is EntryEditViewModel viewModel)
        {
            viewModel.ReadyForNext += (_, _) => AmountBox.Focus();
        }
    }

    // Ctrl+Enter is "Save and add another" (0.6.0), as Enter is Save. Handled here, before the
    // window's Enter reaches Save's IsDefault.
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.Control
            && DataContext is EntryEditViewModel { CanAddAnother: true } viewModel)
        {
            e.Handled = true;
            if (viewModel.SaveAndAddAnotherCommand.CanExecute(null))
            {
                viewModel.SaveAndAddAnotherCommand.Execute(null);
            }

            return;
        }

        base.OnKeyDown(e);
    }

    // Ready to type the amount straight away (not on a phone: Controls/FirstField).
    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        FirstField.Focus(AmountBox, selectAll: true);
    }
}
