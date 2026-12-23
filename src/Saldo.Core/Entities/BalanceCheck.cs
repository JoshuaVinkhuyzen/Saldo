namespace Saldo.Core.Entities;

/// <summary>
/// A balance check (0.5.0): "on this date, all my money together is € X", told by the user. Saldo
/// never asks for one, and there are no accounts: it is one total across everything the running
/// total covers. The user may say which places it was in (<see cref="SavingsPlace"/>).
/// <para>
/// It works like a debt's balance update: the running total <b>on that day is the check</b> (its own
/// day included), and counts on from there with the entries dated after it. So an entry added later,
/// dated on or before a check, shows in the line before the check but changes nothing from the check
/// on: a forgotten entry is never counted twice. The latest check on or before a day decides that
/// day; before the first one the running total is what it always was (<see cref="RunningTotal"/>).
/// </para>
/// <para>
/// Like the <see cref="StartingBalance"/> it is <b>neither income nor expense</b>: not an
/// <see cref="Entry"/>, never through <see cref="Data.EntryQueries.CashFlow"/>. It counts in the
/// running total, and so in the emergency fund's guess at what is saved, and nowhere else.
/// </para>
/// </summary>
/// <remarks>
/// One per day (a unique index on <see cref="Date"/>); dated between 1900 and today, never ahead,
/// and not before the starting balance (<see cref="Services.BalanceCheckService"/>).
/// </remarks>
public class BalanceCheck : ISyncable, IConvertedAmount
{
    public int Id { get; set; }

    public Guid Uid { get; set; }

    /// <summary>The day it is for: the running total at the end of that day.</summary>
    public DateOnly Date { get; set; }

    /// <summary>All the money together that day: zero or more, whole cents, at most <see cref="Money.Largest"/>.</summary>
    public decimal Amount { get; set; }

    /// <inheritdoc cref="IConvertedAmount.OriginalAmount"/>
    public decimal? OriginalAmount { get; set; }

    /// <inheritdoc cref="IConvertedAmount.OriginalCurrency"/>
    public string? OriginalCurrency { get; set; }

    /// <summary>
    /// The places the money was in, as text (<see cref="SavingsPlaces"/> reads and writes it); null for
    /// one plain total. <see cref="Amount"/> is what they add up to, so nothing that counts needs them.
    /// </summary>
    public string? Places { get; set; }

    decimal IConvertedAmount.MainAmount
    {
        get => Amount;
        set => Amount = value;
    }

    public DateTime CreatedUtc { get; set; }

    public DateTime ModifiedUtc { get; set; }
}
