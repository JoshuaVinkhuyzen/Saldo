using CommunityToolkit.Mvvm.ComponentModel;
using Saldo.Presentation.Localization;
using Saldo.Presentation.Services;
using Saldo.Core.Entities;
using Saldo.Core.Enums;
using Saldo.Core.Formatting;

namespace Saldo.Presentation.ViewModels;

/// <summary>
/// An entry as the Ledger's table shows it. The table used to bind straight to the database
/// entity, which is why a screen reader announced "Saldo.Core.Entities.Entry" for every cell, and
/// why the columns could not be sorted: the texts shown were made by converters in the view. Here
/// each column has the value it sorts by and the text it shows.
/// </summary>
public sealed partial class EntryRow : ObservableObject
{
    public EntryRow(Entry entry, IValueFormatter formatter)
    {
        Source = entry;
        DateText = formatter.FormatDate(entry.Date);
        CategoryName = entry.Category?.Name ?? string.Empty;
        CategoryColor = entry.Category?.Color ?? Core.Appearance.CategoryColors.Default;
        SubcategoryName = entry.Subcategory?.Name ?? string.Empty;

        // An opening balance has no text of its own in the data; it is named here, in the user's language.
        Description = entry.IsOpeningBalance && string.IsNullOrWhiteSpace(entry.Description)
            ? Loc.T("Opening balance")
            : entry.Description ?? string.Empty;

        // Signed, so income and expense can be told apart without a Type column: "+€ 2.500,00"
        // against "-€ 12,50". The colour only repeats what the sign already says.
        AmountText = formatter.FormatSignedMoney(entry.SignedAmount);
        OriginalText = formatter.OriginalText(entry);
        Summary = $"{DateText}, {CategoryName}{(SubcategoryName.Length > 0 ? " › " + SubcategoryName : string.Empty)}, {AmountText}{(OriginalText is null ? string.Empty : $" ({OriginalText})")}";
    }

    public Entry Source { get; }

    public int Id => Source.Id;

    /// <summary>What the Date column sorts by.</summary>
    public DateOnly Date => Source.Date;

    public string DateText { get; }

    public string CategoryName { get; }

    public string CategoryColor { get; }

    public string SubcategoryName { get; }

    public bool HasSubcategory => SubcategoryName.Length > 0;

    public string Description { get; }

    // What a screen reader says for a cell. An empty cell says that it is empty: with no name at
    // all, WPF falls back to "Item: ..., Column Display Index: 2".
    public string SubcategorySpoken => HasSubcategory ? SubcategoryName : Loc.T("No subcategory");

    public string DescriptionSpoken => Description.Length > 0 ? Description : Loc.T("No description");

    /// <summary>What the Amount column sorts by: income above zero, expense below.</summary>
    public decimal SignedAmount => Source.SignedAmount;

    public string AmountText { get; }

    /// <summary>What was paid, when that was in another currency: "£ 40,00", small and grey under the amount. Null otherwise.</summary>
    public string? OriginalText { get; }

    public bool IsIncome => Source.Type == EntryType.Income;

    public bool IsOneOff => Source.IsOneTimeBigExpense;

    /// <summary>Listed, but not part of any total: money that was already there.</summary>
    public bool IsOpeningBalance => Source.IsOpeningBalance;

    /// <summary>
    /// What the amount's tooltip says when the amount is marked: an opening balance, or a one-off.
    /// Null for an ordinary entry, which has no tooltip. (Said here, in the user's language: a
    /// tooltip set by a style in the view is out of the auto-translator's reach.)
    /// </summary>
    public string? AmountNote => IsOpeningBalance
        ? Loc.T("An opening balance: money that was already there. It is not counted in the totals.")
        : IsOneOff
            ? Loc.T("One-off expense: left out of the emergency fund")
            : null;

    /// <summary>
    /// Picked for an action on several entries at once (Change date). The table's own selection
    /// on a wide window, a tap in select mode on a phone; the Ledger keeps the count.
    /// </summary>
    [ObservableProperty]
    private bool _isSelected;

    /// <summary>"2026-11-05, Food › Lunch, -€ 12,50": the row in a sentence, for the Undo message and for screen readers.</summary>
    public string Summary { get; }

    public override string ToString() => Summary;
}
