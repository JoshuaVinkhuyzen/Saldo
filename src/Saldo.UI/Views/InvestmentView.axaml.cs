using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Saldo.Presentation.ViewModels;

namespace Saldo.UI.Views;

public partial class InvestmentView : UserControl
{
    public InvestmentView()
    {
        InitializeComponent();
        ValuationGrid.AddHandler(KeyDownEvent, OnGridKeyDown, RoutingStrategies.Tunnel);
    }

    // A safety net: the shell activates the page it shows; a page that is up to date does nothing.
    protected override async void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        if (DataContext is InvestmentViewModel viewModel)
        {
            await viewModel.ActivateAsync();
        }
    }

    // Only a double-click on a row, not on the header or a row's own buttons.
    private void ValuationGrid_DoubleTapped(object? sender, TappedEventArgs e)
    {
        if (DataContext is InvestmentViewModel viewModel
            && e.Source is Control source
            && source.FindAncestorOfType<Button>(true) is null
            && source.FindAncestorOfType<DataGridRow>(true)?.DataContext is ValuationRow row)
        {
            viewModel.EditValuationCommand.Execute(row);
        }
    }

    // A phone: tapping a valuation's card opens it, as a double-click opens a row of the table.
    private void ValuationCard_Tapped(object? sender, TappedEventArgs e)
    {
        if (DataContext is InvestmentViewModel viewModel && sender is Control { DataContext: ValuationRow row }
            && (e.Source as Control)?.FindAncestorOfType<Button>(true) is null)
        {
            viewModel.EditValuationCommand.Execute(row);
        }
    }

    // The table is one stop for the Tab key; Enter opens the row the keyboard is on, Delete removes it (with Undo).
    private void OnGridKeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is not InvestmentViewModel viewModel || ValuationGrid.SelectedItem is not ValuationRow row)
        {
            return;
        }

        if (e.Key == Key.Enter)
        {
            viewModel.EditValuationCommand.Execute(row);
            e.Handled = true;
        }
        else if (e.Key == Key.Delete)
        {
            viewModel.DeleteValuationCommand.Execute(row);
            e.Handled = true;
        }
    }
}
