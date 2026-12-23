using System.Collections.ObjectModel;
using System.Globalization;
using Saldo.Presentation.Localization;
using Saldo.Core.Dtos;
using Saldo.Core.Enums;
using Saldo.Core.Formatting;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Saldo.Presentation.ViewModels;

public enum TypeChoice { Any, Income, Expense }

public enum OneOffChoice { Any, Only, Hide }

/// <summary>
/// The Ledger's filter dialog: words, category and subcategory, type, an amount range and one-offs.
/// The date is not here — the period picker already chooses it. Edits a copy; only Apply
/// changes what the Ledger shows.
/// </summary>
public partial class EntryFilterViewModel : ObservableObject, IClosableDialog
{
    private readonly IValueFormatter _format;

    public event EventHandler<bool>? RequestClose;

    public EntryFilterViewModel(EntryFilter current, IEnumerable<CategoryNode> tree, IValueFormatter formatter)
    {
        _format = formatter;
        foreach (var node in tree)
        {
            Categories.Add(new FilterCategoryOption(
                node.Category.Id,
                node.Category.Name,
                node.Category.Color,
                current.CategoryIds.Contains(node.Category.Id),
                node.Subcategories
                    .Select(s => new FilterSubcategoryOption(s.Subcategory.Id, s.Subcategory.Name, current.SubcategoryIds.Contains(s.Subcategory.Id)))
                    .ToList()));
        }

        _typeChoice = current.Type switch
        {
            EntryType.Income => TypeChoice.Income,
            EntryType.Expense => TypeChoice.Expense,
            _ => TypeChoice.Any,
        };
        _oneOffChoice = current.OneOff switch
        {
            true => OneOffChoice.Only,
            false => OneOffChoice.Hide,
            null => OneOffChoice.Any,
        };

        _minAmountText = current.MinAmount is { } min ? formatter.FormatAmountForEditing(min) : string.Empty;
        _maxAmountText = current.MaxAmount is { } max ? formatter.FormatAmountForEditing(max) : string.Empty;
        _words = current.Text;
        Result = current;
    }

    public ObservableCollection<FilterCategoryOption> Categories { get; } = [];

    public string AmountHint => _format.FormatAmountForEditing(0m);

    /// <summary>Narrows the list of categories to those whose name, or a subcategory's, contains the text.</summary>
    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    private bool _nothingFound;

    /// <summary>
    /// Words an entry's description, subcategory or category must hold, as Analytics' search
    /// matches them: case and accents ignored, every word found.
    /// </summary>
    [ObservableProperty]
    private string _words;

    [ObservableProperty]
    private TypeChoice _typeChoice;

    [ObservableProperty]
    private OneOffChoice _oneOffChoice;

    [ObservableProperty]
    private string _minAmountText;

    [ObservableProperty]
    private string _maxAmountText;

    [ObservableProperty]
    private bool _minAmountInvalid;

    [ObservableProperty]
    private bool _maxAmountInvalid;

    [ObservableProperty]
    private string? _errorMessage;

    /// <summary>The filter chosen, once Apply succeeds.</summary>
    public EntryFilter Result { get; private set; }

    /// <summary>The filter in words, for the line above the Ledger's grid.</summary>
    public string Summary { get; private set; } = string.Empty;

    partial void OnSearchTextChanged(string value)
    {
        foreach (var category in Categories)
        {
            category.ApplySearch(value.Trim());
        }

        NothingFound = Categories.Count > 0 && Categories.All(c => !c.IsVisible);
    }

    partial void OnMinAmountTextChanged(string value) => MinAmountInvalid = false;

    partial void OnMaxAmountTextChanged(string value) => MaxAmountInvalid = false;

    [RelayCommand]
    private void ClearSearch() => SearchText = string.Empty;

    [RelayCommand]
    private void Apply()
    {
        ErrorMessage = null;
        MinAmountInvalid = MaxAmountInvalid = false;

        if (!TryReadAmount(MinAmountText, out var min))
        {
            MinAmountInvalid = true;
            ErrorMessage = Loc.T("The From amount is not an amount Saldo can read.");
            return;
        }

        if (!TryReadAmount(MaxAmountText, out var max))
        {
            MaxAmountInvalid = true;
            ErrorMessage = Loc.T("The To amount is not an amount Saldo can read.");
            return;
        }

        if (min is not null && max is not null && min > max)
        {
            MinAmountInvalid = MaxAmountInvalid = true;
            ErrorMessage = Loc.T("The From amount is more than the To amount.");
            return;
        }

        Result = new EntryFilter
        {
            CategoryIds = Categories.Where(c => c.IsSelected).Select(c => c.Id).ToHashSet(),

            // A ticked category already includes all of its subcategories.
            SubcategoryIds = Categories.Where(c => !c.IsSelected)
                .SelectMany(c => c.Subcategories.Where(s => s.IsSelected).Select(s => s.Id)).ToHashSet(),
            Type = TypeChoice switch
            {
                TypeChoice.Income => EntryType.Income,
                TypeChoice.Expense => EntryType.Expense,
                _ => null,
            },
            MinAmount = min,
            MaxAmount = max,
            Text = Words,
            OneOff = OneOffChoice switch
            {
                OneOffChoice.Only => true,
                OneOffChoice.Hide => false,
                _ => null,
            },
        };
        Summary = Describe();
        RequestClose?.Invoke(this, true);
    }

    [RelayCommand]
    private void ClearAll()
    {
        foreach (var category in Categories)
        {
            category.IsSelected = false;
            foreach (var subcategory in category.Subcategories)
            {
                subcategory.IsSelected = false;
            }
        }

        TypeChoice = TypeChoice.Any;
        OneOffChoice = OneOffChoice.Any;
        MinAmountText = MaxAmountText = string.Empty;
        Words = string.Empty;
        SearchText = string.Empty;
        ErrorMessage = null;
    }

    [RelayCommand]
    private void Cancel() => RequestClose?.Invoke(this, false);

    /// <summary>An empty box is no limit; anything else must be an amount of zero or more.</summary>
    private bool TryReadAmount(string text, out decimal? amount)
    {
        amount = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return true;
        }

        if (_format.TryParseAmount(text, out var value) && value >= 0)
        {
            amount = value;
            return true;
        }

        return false;
    }

    /// <summary>The words of a filter, as its summary writes them: “albert heijn”.</summary>
    public static string DescribeText(string text) => $"“{text}”";

    /// <summary>"“albert heijn” · Food, Car › Fuel · Expense · € 10,00 – € 100,00 · One-offs only".</summary>
    private string Describe()
    {
        var parts = new List<string>();

        if (Result.Text.Length > 0)
        {
            parts.Add(DescribeText(Result.Text));
        }

        var names = Categories.Where(c => c.IsSelected).Select(c => c.Name)
            .Concat(Categories.Where(c => !c.IsSelected)
                .SelectMany(c => c.Subcategories.Where(s => s.IsSelected).Select(s => $"{c.Name} › {s.Name}")))
            .ToList();
        if (names.Count > 0)
        {
            parts.Add(names.Count <= 3 ? string.Join(", ", names) : Loc.F("{0} and {1} more", string.Join(", ", names.Take(2)), names.Count - 2));
        }

        if (Result.Type is { } type)
        {
            parts.Add(Loc.T(type.ToString()));
        }

        parts.Add((Result.MinAmount, Result.MaxAmount) switch
        {
            ({ } min, { } max) => $"{_format.FormatMoney(min)} – {_format.FormatMoney(max)}",
            ({ } min, null) => Loc.F("from {0}", _format.FormatMoney(min)),
            (null, { } max) => Loc.F("up to {0}", _format.FormatMoney(max)),
            _ => string.Empty,
        });

        parts.Add(Result.OneOff switch
        {
            true => Loc.T("Only one-offs"),
            false => Loc.T("Without one-offs"),
            null => string.Empty,
        });

        return string.Join(" · ", parts.Where(p => p.Length > 0));
    }
}

public partial class FilterCategoryOption(int id, string name, string color, bool isSelected, IReadOnlyList<FilterSubcategoryOption> subcategories)
    : ObservableObject
{
    public int Id { get; } = id;

    public string Name { get; } = name;

    public string Color { get; } = color;

    public IReadOnlyList<FilterSubcategoryOption> Subcategories { get; } = subcategories;

    public bool HasSubcategories => Subcategories.Count > 0;

    [ObservableProperty]
    private bool _isSelected = isSelected;

    /// <summary>False while a search is on that neither this category nor any of its subcategories matches.</summary>
    [ObservableProperty]
    private bool _isVisible = true;

    public void ApplySearch(string text)
    {
        var own = FilterSubcategoryOption.Matches(Name, text);
        foreach (var subcategory in Subcategories)
        {
            // A category that matches shows all of its subcategories; otherwise only those that match.
            subcategory.IsVisible = own || FilterSubcategoryOption.Matches(subcategory.Name, text);
        }

        IsVisible = own || Subcategories.Any(s => s.IsVisible);
    }

    public override string ToString() => Name;
}

public partial class FilterSubcategoryOption(int id, string name, bool isSelected) : ObservableObject
{
    public int Id { get; } = id;

    public string Name { get; } = name;

    [ObservableProperty]
    private bool _isSelected = isSelected;

    [ObservableProperty]
    private bool _isVisible = true;

    /// <summary>Whether a name contains what was typed, ignoring case and accents.</summary>
    public static bool Matches(string name, string text) =>
        text.Length == 0
        || CultureInfo.InvariantCulture.CompareInfo.IndexOf(name, text, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;

    public override string ToString() => Name;
}
