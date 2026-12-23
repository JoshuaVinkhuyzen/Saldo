using Avalonia.Controls;
using Avalonia.Interactivity;
using Saldo.Presentation.ViewModels;

namespace Saldo.UI.Views;

public partial class EmergencyFundView : UserControl
{
    public EmergencyFundView() => InitializeComponent();

    // A safety net: the shell activates the page it shows; a page that is up to date does nothing.
    protected override async void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        if (DataContext is EmergencyFundViewModel viewModel)
        {
            await viewModel.ActivateAsync();
        }
    }
}
