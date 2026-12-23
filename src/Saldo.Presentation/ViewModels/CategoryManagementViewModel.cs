using System.Collections.ObjectModel;
using Saldo.Presentation.Localization;
using Saldo.Presentation.Messages;
using Saldo.Presentation.Services;
using Saldo.Core.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;

namespace Saldo.Presentation.ViewModels;

/// <summary>
/// The Categories tab of Settings: create, rename, recolour, archive, restore and delete
/// categories and their subcategories. Every change is stored at once and said back in a line
/// ("Saved “Food”."); the other pages hear of it and reload when they are next shown.
/// </summary>
public partial class CategoryManagementViewModel(ICategoryService categoryService) : ObservableObject
{
    // The "Saved" line goes away by itself.
    private readonly Debouncer _statusTimer = new(TimeSpan.FromSeconds(4));
    private int _loadVersion;

    public ObservableCollection<CategoryRowViewModel> Categories { get; } = [];

    /// <summary>Categories put away: out of every list, but their entries keep them. They can come back.</summary>
    public ObservableCollection<CategoryRowViewModel> Archived { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ArchivedHeading))]
    private bool _hasArchived;

    [ObservableProperty]
    private bool _showArchived;

    public string ArchivedHeading => Loc.Plural(Archived.Count, "{0} archived category", "{0} archived categories");

    [ObservableProperty]
    private string _newCategoryName = string.Empty;

    [ObservableProperty]
    private string? _errorMessage;

    /// <summary>What the last change did: "Saved “Food”.", "“Old” archived."</summary>
    [ObservableProperty]
    private string? _statusMessage;

    public async Task LoadAsync()
    {
        var version = ++_loadVersion;
        try
        {
            // One read: every category, its subcategories and how much each is used.
            var tree = await categoryService.GetCategoryTreeAsync(includeArchived: true);
            if (version != _loadVersion)
            {
                return;
            }

            // Keep which rows were open across a reload, or editing feels like it resets the screen.
            var expanded = Categories.Concat(Archived).Where(c => c.IsExpanded).Select(c => c.Id).ToHashSet();

            Categories.Clear();
            Archived.Clear();
            foreach (var node in tree)
            {
                var row = new CategoryRowViewModel(node) { IsExpanded = expanded.Contains(node.Category.Id) };
                (row.IsArchived ? Archived : Categories).Add(row);
            }

            HasArchived = Archived.Count > 0;
            OnPropertyChanged(nameof(ArchivedHeading));
            if (!HasArchived)
            {
                ShowArchived = false;
            }
        }
        catch (Exception ex)
        {
            ErrorMessage = Errors.Describe(ex);
        }
    }

    /// <summary>Runs a change, reloads the lists, says what happened, and lets the other pages know.</summary>
    private async Task ChangeAsync(Func<Task> change, string done)
    {
        ErrorMessage = null;
        try
        {
            await change();
        }
        catch (Exception ex)
        {
            StatusMessage = null;
            ErrorMessage = Errors.Describe(ex);
            return;
        }

        await LoadAsync();
        StatusMessage = done;
        _statusTimer.Run(() => StatusMessage = null);
        WeakReferenceMessenger.Default.Send(new DataChangedMessage(DataKind.Categories));
    }

    [RelayCommand]
    private void ToggleExpanded(CategoryRowViewModel row) => row.IsExpanded = !row.IsExpanded;

    [RelayCommand]
    private void ToggleArchived() => ShowArchived = !ShowArchived;

    [RelayCommand]
    private async Task AddCategoryAsync()
    {
        var name = NewCategoryName.Trim();
        await ChangeAsync(() => categoryService.CreateCategoryAsync(name), Loc.F("Added “{0}”.", name));
        if (ErrorMessage is null)
        {
            NewCategoryName = string.Empty;
        }
    }

    [RelayCommand]
    private Task SaveCategoryAsync(CategoryRowViewModel row) =>
        ChangeAsync(() => categoryService.UpdateCategoryAsync(row.Id, row.Name), Loc.F("Saved “{0}”.", row.Name.Trim()));

    [RelayCommand]
    private async Task SetColorAsync(ColorSwatch swatch)
    {
        if (Categories.Concat(Archived).FirstOrDefault(c => c.Id == swatch.CategoryId) is { } row)
        {
            await ChangeAsync(() => categoryService.SetCategoryColorAsync(swatch.CategoryId, swatch.Color), Loc.F("“{0}” has its new colour.", row.Name.Trim()));
        }
    }

    /// <summary>The colour typed as '#rrggbb' in the row's own box.</summary>
    [RelayCommand]
    private Task ApplyColorAsync(CategoryRowViewModel row) =>
        ChangeAsync(() => categoryService.SetCategoryColorAsync(row.Id, row.Color.Trim()), Loc.F("“{0}” has its new colour.", row.Name.Trim()));

    [RelayCommand]
    private Task ArchiveCategoryAsync(CategoryRowViewModel row) =>
        ChangeAsync(() => categoryService.ArchiveCategoryAsync(row.Id), Loc.F("“{0}” is archived. Its entries keep it; it can be restored below.", row.Name.Trim()));

    [RelayCommand]
    private Task RestoreCategoryAsync(CategoryRowViewModel row) =>
        ChangeAsync(() => categoryService.RestoreCategoryAsync(row.Id), Loc.F("“{0}” is back.", row.Name.Trim()));

    [RelayCommand]
    private Task DeleteCategoryAsync(CategoryRowViewModel row) =>
        ChangeAsync(() => categoryService.DeleteCategoryAsync(row.Id), Loc.F("“{0}” is deleted.", row.Name.Trim()));

    [RelayCommand]
    private async Task AddSubcategoryAsync(CategoryRowViewModel row)
    {
        var name = row.NewSubcategoryName.Trim();
        if (name.Length == 0)
        {
            return;
        }

        await ChangeAsync(() => categoryService.CreateSubcategoryAsync(row.Id, name), Loc.F("Added “{0}”.", name));
    }

    [RelayCommand]
    private Task RenameSubcategoryAsync(SubcategoryRowViewModel row) =>
        ChangeAsync(() => categoryService.RenameSubcategoryAsync(row.Id, row.Name), Loc.F("Saved “{0}”.", row.Name.Trim()));

    [RelayCommand]
    private Task ArchiveSubcategoryAsync(SubcategoryRowViewModel row) =>
        ChangeAsync(() => categoryService.ArchiveSubcategoryAsync(row.Id), Loc.F("“{0}” is archived. Its entries keep it; it can be restored here.", row.Name.Trim()));

    [RelayCommand]
    private Task RestoreSubcategoryAsync(SubcategoryRowViewModel row) =>
        ChangeAsync(() => categoryService.RestoreSubcategoryAsync(row.Id), Loc.F("“{0}” is back.", row.Name.Trim()));

    [RelayCommand]
    private Task DeleteSubcategoryAsync(SubcategoryRowViewModel row) =>
        ChangeAsync(() => categoryService.DeleteSubcategoryAsync(row.Id), Loc.F("“{0}” is deleted.", row.Name.Trim()));
}
