using Avalonia.Controls;
using Avalonia.Interactivity;
using Saldo.Presentation.ViewModels;

namespace Saldo.UI.Views.Dialogs;

public partial class SyncConflictsDialog : UserControl
{
    public SyncConflictsDialog() => InitializeComponent();

    protected override async void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        if (DataContext is SyncConflictsViewModel viewModel)
        {
            await viewModel.LoadAsync();
        }
    }
}
