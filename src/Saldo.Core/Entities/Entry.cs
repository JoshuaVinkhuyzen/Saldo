using Saldo.Core.Enums;

namespace Saldo.Core.Entities;

public class Entry : ISyncable, IConvertedAmount
{
    /// <summary>Longest description an entry may carry.</summary>
    public const int MaxDescriptionLength = 500;

    public int Id { get; set; }

    public Guid Uid { get; set; }

    public DateOnly Date { get; set; }

    /// <summary>Always a positive magnitude; <see cref="Type"/> determines the sign.</summary>
    public decimal Amount { get; set; }

    /// <summary>Income positive, expense negative: the amount as cash flow.</summary>
    public decimal SignedAmount => Type == EntryType.Income ? Amount : -Amount;

    /// <inheritdoc cref="IConvertedAmount.OriginalAmount"/>
    public decimal? OriginalAmount { get; set; }

    /// <inheritdoc cref="IConvertedAmount.OriginalCurrency"/>
    public string? OriginalCurrency { get; set; }

    decimal IConvertedAmount.MainAmount
    {
        get => Amount;
        set => Amount = value;
    }

    public EntryType Type { get; set; }

    public int CategoryId { get; set; }

    public Category? Category { get; set; }

    /// <summary>Optional finer label under <see cref="Category"/>; null means the category alone.</summary>
    public int? SubcategoryId { get; set; }

    public Subcategory? Subcategory { get; set; }

    public string? Description { get; set; }

    public bool IsOneTimeBigExpense { get; set; }

    /// <summary>
    /// Money a holding already held before the ledger began, booked so it counts as paid in
    /// rather than as profit. Only on Investment and Pension entries, always an expense — and
    /// <b>not cash flow</b>: nothing was spent in that month, so totals, the running total, the
    /// pivot and the charts leave it out. See <see cref="Data.EntryQueries.CashFlow"/>.
    /// </summary>
    public bool IsOpeningBalance { get; set; }

    public bool IsDeleted { get; set; }

    public DateTime? DeletedUtc { get; set; }

    public DateTime CreatedUtc { get; set; }

    public DateTime ModifiedUtc { get; set; }
}
