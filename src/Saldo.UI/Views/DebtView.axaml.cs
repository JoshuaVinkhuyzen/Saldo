using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Saldo.Presentation.ViewModels;

namespace Saldo.UI.Views;

public partial class DebtView : UserControl
{
    public DebtView()
    {
        InitializeComponent();
        BalanceGrid.AddHandler(KeyDownEvent, OnGridKeyDown, RoutingStrategies.Tunnel);
    }

    // A safety net: the shell activates the page it shows; a page that is up to date does nothing.
    protected override async void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        if (DataContext is DebtViewModel viewModel)
        {
            await viewModel.ActivateAsync();
        }
    }

    // Only a double-click on a row, not on the header or a row's own buttons.
    private void BalanceGrid_DoubleTapped(object? sender, TappedEventArgs e)
    {
        if (DataContext is DebtViewModel viewModel
            && e.Source is Control source
            && source.FindAncestorOfType<Button>(true) is null
            && source.FindAncestorOfType<DataGridRow>(true)?.DataContext is BalanceRow row)
        {
            viewModel.EditBalanceCommand.Execute(row);
        }
    }

    // A phone: tapping a balance update's card opens it, as a double-click opens a row of the table.
    private void BalanceCard_Tapped(object? sender, TappedEventArgs e)
    {
        if (DataContext is DebtViewModel viewModel && sender is Control { DataContext: BalanceRow row }
            && (e.Source as Control)?.FindAncestorOfType<Button>(true) is null)
        {
            viewModel.EditBalanceCommand.Execute(row);
        }
    }

    // Enter opens the row the keyboard is on, Delete removes it (with Undo), as for valuations.
    private void OnGridKeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is not DebtViewModel viewModel || BalanceGrid.SelectedItem is not BalanceRow row)
        {
            return;
        }

        if (e.Key == Key.Enter)
        {
            viewModel.EditBalanceCommand.Execute(row);
            e.Handled = true;
        }
        else if (e.Key == Key.Delete)
        {
            viewModel.DeleteBalanceCommand.Execute(row);
            e.Handled = true;
        }
    }
}
