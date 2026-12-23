using Saldo.Core.Entities;
using Saldo.Core.Enums;

namespace Saldo.Core.Dtos;

/// <summary>Which entries the Ledger shows, apart from the date range.</summary>
/// <remarks>
/// Every part is optional; an unset part lets everything through, and set parts must all match.
/// Categories and subcategories are one choice, not two: an entry matches when its category is
/// picked <em>or</em> its subcategory is, so "Food, and Car › Fuel" reads the way it is ticked.
/// </remarks>
public sealed record EntryFilter
{
    public static EntryFilter None { get; } = new();

    public IReadOnlySet<int> CategoryIds { get; init; } = new HashSet<int>();

    public IReadOnlySet<int> SubcategoryIds { get; init; } = new HashSet<int>();

    public EntryType? Type { get; init; }

    /// <summary>Inclusive lower bound on the (always positive) amount.</summary>
    public decimal? MinAmount { get; init; }

    /// <summary>Inclusive upper bound on the amount.</summary>
    public decimal? MaxAmount { get; init; }

    /// <summary>True: one-offs only. False: everything but one-offs. Null: either.</summary>
    public bool? OneOff { get; init; }

    /// <summary>
    /// Words the description, subcategory or category must hold (<see cref="TextQuery"/>): what
    /// Analytics' search carries into the Ledger. Empty: any text.
    /// </summary>
    public string Text
    {
        get => _query.Text;
        init => _query = TextQuery.Parse(value);
    }

    private readonly TextQuery _query = TextQuery.None;

    public bool IsEmpty => CategoryIds.Count == 0 && SubcategoryIds.Count == 0 && Type is null
        && MinAmount is null && MaxAmount is null && OneOff is null && _query.IsEmpty;

    /// <summary>How many separate parts are set: categories and subcategories count as one.</summary>
    public int ActiveCount =>
        (CategoryIds.Count + SubcategoryIds.Count > 0 ? 1 : 0)
        + (Type is null ? 0 : 1)
        + (MinAmount is null && MaxAmount is null ? 0 : 1)
        + (OneOff is null ? 0 : 1)
        + (_query.IsEmpty ? 0 : 1);

    public bool Matches(Entry entry)
    {
        if ((CategoryIds.Count > 0 || SubcategoryIds.Count > 0)
            && !CategoryIds.Contains(entry.CategoryId)
            && !(entry.SubcategoryId is { } sub && SubcategoryIds.Contains(sub)))
        {
            return false;
        }

        return (Type is null || entry.Type == Type)
            && (MinAmount is null || entry.Amount >= MinAmount)
            && (MaxAmount is null || entry.Amount <= MaxAmount)
            && (OneOff is null || entry.IsOneTimeBigExpense == OneOff)
            && _query.Matches(entry);
    }

    public IEnumerable<Entry> Apply(IEnumerable<Entry> entries) => IsEmpty ? entries : entries.Where(Matches);
}
