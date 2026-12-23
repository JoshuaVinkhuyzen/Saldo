using Avalonia.Controls;
using Avalonia.Interactivity;
using Saldo.Presentation.ViewModels;

namespace Saldo.UI.Views.Dialogs;

public partial class CloudRestoreDialog : UserControl
{
    public CloudRestoreDialog() => InitializeComponent();

    protected override async void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        if (DataContext is CloudRestoreViewModel viewModel)
        {
            await viewModel.LoadAsync();
        }
    }
}
