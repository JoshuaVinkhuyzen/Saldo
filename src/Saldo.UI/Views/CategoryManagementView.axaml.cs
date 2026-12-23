using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Saldo.Presentation.ViewModels;

namespace Saldo.UI.Views;

public partial class CategoryManagementView : UserControl
{
    public CategoryManagementView()
    {
        InitializeComponent();
        NewCategoryBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && ViewModel is { } viewModel)
            {
                viewModel.AddCategoryCommand.Execute(null);
                e.Handled = true;
            }
        };
    }

    private CategoryManagementViewModel? ViewModel => DataContext as CategoryManagementViewModel;

    // The tab loads when it is first shown, and again whenever Settings is opened.
    protected override async void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        if (ViewModel is { Categories.Count: 0 } viewModel)
        {
            await viewModel.LoadAsync();
        }
    }

    // Enter in a box does what the button beside it does.
    private void CategoryName_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && ViewModel is { } viewModel && RowOf<CategoryRowViewModel>(sender) is { IsDirty: true } row)
        {
            viewModel.SaveCategoryCommand.Execute(row);
            e.Handled = true;
        }
    }

    private void ColorBox_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && ViewModel is { } viewModel && RowOf<CategoryRowViewModel>(sender) is { } row)
        {
            viewModel.ApplyColorCommand.Execute(row);
            e.Handled = true;
        }
    }

    private void SubcategoryName_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && ViewModel is { } viewModel && RowOf<SubcategoryRowViewModel>(sender) is { IsDirty: true } row)
        {
            viewModel.RenameSubcategoryCommand.Execute(row);
            e.Handled = true;
        }
    }

    private void NewSubcategoryBox_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && ViewModel is { } viewModel && RowOf<CategoryRowViewModel>(sender) is { } row)
        {
            viewModel.AddSubcategoryCommand.Execute(row);
            e.Handled = true;
        }
    }

    private static T? RowOf<T>(object? sender) where T : class => (sender as Control)?.DataContext as T;
}
