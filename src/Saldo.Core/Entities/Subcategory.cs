namespace Saldo.Core.Entities;

/// <summary>
/// A finer label under a <see cref="Category"/>: Food → Groceries, Lunch, Eating out;
/// Education → Books, Tuition fee, Laptop. Exactly two levels deep on purpose — a subcategory
/// always belongs to one category, and an entry's subcategory is optional.
/// </summary>
public class Subcategory : ISyncable
{
    public int Id { get; set; }

    public Guid Uid { get; set; }

    public required string Name { get; set; }

    public int CategoryId { get; set; }

    public Category? Category { get; set; }

    /// <summary>Archived rather than deleted once entries reference it, same rule as categories.</summary>
    public bool IsArchived { get; set; }

    /// <summary>
    /// For a debt (a subcategory of Debt): the loan's yearly interest rate in percent, as the
    /// lender states it; null when not given. Unused everywhere else. See <see cref="Saldo.Core.YearlyRate"/>.
    /// </summary>
    public decimal? YearlyRate { get; set; }

    public DateTime CreatedUtc { get; set; }

    public DateTime ModifiedUtc { get; set; }

    public List<Entry> Entries { get; set; } = [];
}
