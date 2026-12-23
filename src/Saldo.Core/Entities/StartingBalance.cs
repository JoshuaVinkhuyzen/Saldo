namespace Saldo.Core.Entities;

/// <summary>
/// What the user had saved when they started with Saldo: the running total's first amount. It is
/// <b>neither income nor expense</b>, so it is not an <see cref="Entry"/> and never passes through
/// <see cref="Data.EntryQueries.CashFlow"/>. It counts in the Ledger's running total, and so in the
/// emergency fund's guess at what is saved, and nowhere else: not in Income, Expense or Left over,
/// not in Analytics, not in the fund's average month, not in Investments or Debt.
/// </summary>
/// <remarks>
/// Not to be confused with <see cref="Entry.IsOpeningBalance"/>, which is money already in an
/// Investment or Pension holding: that one counts as paid in there and is left out of the running
/// total, the reverse of this. There is at most one per ledger (<see cref="Services.StartingBalanceService"/>);
/// it is its own row, with a <see cref="Uid"/>, so sync can carry it like any other.
/// </remarks>
public class StartingBalance : ISyncable, IConvertedAmount
{
    public int Id { get; set; }

    public Guid Uid { get; set; }

    /// <summary>The day the running total starts from it. Entries before it still count, as they always did.</summary>
    public DateOnly Date { get; set; }

    /// <summary>Zero or more, whole cents, at most <see cref="Money.Largest"/>.</summary>
    public decimal Amount { get; set; }

    /// <inheritdoc cref="IConvertedAmount.OriginalAmount"/>
    public decimal? OriginalAmount { get; set; }

    /// <inheritdoc cref="IConvertedAmount.OriginalCurrency"/>
    public string? OriginalCurrency { get; set; }

    decimal IConvertedAmount.MainAmount
    {
        get => Amount;
        set => Amount = value;
    }

    public DateTime ModifiedUtc { get; set; }
}
