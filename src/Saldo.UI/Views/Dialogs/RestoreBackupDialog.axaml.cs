using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Saldo.Presentation.ViewModels;

namespace Saldo.UI.Views.Dialogs;

public partial class RestoreBackupDialog : UserControl
{
    public RestoreBackupDialog()
    {
        InitializeComponent();
    }

    protected override async void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        if (DataContext is RestoreBackupViewModel viewModel)
        {
            await viewModel.LoadAsync();
        }
    }

    // Double-clicking a backup is choosing it.
    private void Backups_DoubleTapped(object? sender, TappedEventArgs e)
    {
        if (DataContext is RestoreBackupViewModel { RestoreSelectedCommand: var command } && command.CanExecute(null))
        {
            command.Execute(null);
        }
    }
}
