using System.Collections.ObjectModel;
using Saldo.Presentation.Localization;
using Saldo.Core.Dtos;
using Saldo.Core.Enums;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Saldo.Presentation.ViewModels;

/// <summary>
/// A category on the Categories tab. Closed, it is one short line — colour, name, how much it is
/// used, and the one action that applies; opened, it shows its colour choices and its
/// subcategories.
/// </summary>
public partial class CategoryRowViewModel : ObservableObject
{
    private string _savedName;

    public int Id { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDirty))]
    private string _name;

    /// <summary>The name differs from what is stored: the Save button shows.</summary>
    public bool IsDirty => !string.Equals(Name.Trim(), _savedName, StringComparison.Ordinal);

    /// <summary>Investment or Pension: built in, so it can be renamed but not archived or deleted.</summary>
    public bool IsFixed { get; }

    /// <summary>Shown beside a built-in category so the missing Archive/Delete buttons make sense.</summary>
    public string? FixedLabel { get; }

    public bool IsArchived { get; }

    /// <summary>'#rrggbb'. Decoration and recall — the name beside it is what identifies the category.</summary>
    [ObservableProperty]
    private string _color;

    [ObservableProperty]
    private bool _isExpanded;

    [ObservableProperty]
    private string _newSubcategoryName = string.Empty;

    public ObservableCollection<SubcategoryRowViewModel> Subcategories { get; } = [];

    /// <summary>Per-row so a swatch button can carry both the category and the colour in one binding.</summary>
    public IReadOnlyList<ColorSwatch> Swatches { get; }

    /// <summary>"12 entries", or "not used yet".</summary>
    public string UsageText { get; }

    /// <summary>In use, so it can only be put away; its entries keep it.</summary>
    public bool CanArchive { get; }

    /// <summary>Not in use: it can go for good.</summary>
    public bool CanDelete { get; }

    public CategoryRowViewModel(CategoryNode node)
    {
        var category = node.Category;
        Id = category.Id;
        _name = _savedName = category.Name;
        IsArchived = category.IsArchived;
        IsFixed = category.PortfolioCategory != PortfolioCategory.None;
        FixedLabel = category.PortfolioCategory switch
        {
            PortfolioCategory.Investment => Loc.T("Built in · investments"),
            PortfolioCategory.Pension => Loc.T("Built in · pension"),
            PortfolioCategory.Debt => Loc.T("Built in · debts"),
            _ => null,
        };
        _color = category.Color;
        Swatches = Enumerable.Range(0, 16)
            .Select(i => new ColorSwatch(category.Id, Saldo.Core.Appearance.CategoryColors.ForIndex(i)))
            .ToList();

        UsageText = Usage(node.EntryCount, node.ValuationCount, category.PortfolioCategory == PortfolioCategory.Debt);
        CanArchive = !IsFixed && !IsArchived && node.IsInUse;
        CanDelete = !IsFixed && !node.IsInUse;

        foreach (var subcategory in node.Subcategories)
        {
            Subcategories.Add(new SubcategoryRowViewModel(subcategory, category.PortfolioCategory == PortfolioCategory.Debt));
        }
    }

    /// <summary>Called once the name has been stored.</summary>
    public void MarkSaved()
    {
        _savedName = Name.Trim();
        OnPropertyChanged(nameof(IsDirty));
    }

    /// <summary>"12 entries, 3 valuations"; a debt's are balance updates, and called so (W-L7, 0.4.0).</summary>
    public static string Usage(int entries, int valuations, bool isDebt = false)
    {
        var dated = isDebt
            ? Loc.Plural(valuations, "{0} balance update", "{0} balance updates")
            : Loc.Plural(valuations, "{0} valuation", "{0} valuations");
        return (entries, valuations) switch
        {
            (0, 0) => Loc.T("not used yet"),
            (_, 0) => Loc.Plural(entries, "{0} entry", "{0} entries"),
            (0, _) => dated,
            _ => Loc.Plural(entries, "{0} entry", "{0} entries") + ", " + dated,
        };
    }

    public override string ToString() => Name;
}

public sealed record ColorSwatch(int CategoryId, string Color)
{
    public override string ToString() => Color;
}

public partial class SubcategoryRowViewModel : ObservableObject
{
    private string _savedName;

    public SubcategoryRowViewModel(SubcategoryNode node, bool isDebt = false)
    {
        Id = node.Subcategory.Id;
        CategoryId = node.Subcategory.CategoryId;
        _name = _savedName = node.Subcategory.Name;
        IsArchived = node.Subcategory.IsArchived;
        UsageText = CategoryRowViewModel.Usage(node.EntryCount, node.ValuationCount, isDebt);
        CanArchive = !IsArchived && node.IsInUse;
        CanDelete = !node.IsInUse;
    }

    public int Id { get; }

    public int CategoryId { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDirty))]
    private string _name;

    public bool IsDirty => !string.Equals(Name.Trim(), _savedName, StringComparison.Ordinal);

    public bool IsArchived { get; }

    public string UsageText { get; }

    public bool CanArchive { get; }

    public bool CanDelete { get; }

    public void MarkSaved()
    {
        _savedName = Name.Trim();
        OnPropertyChanged(nameof(IsDirty));
    }

    public override string ToString() => Name;
}
