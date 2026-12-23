using Saldo.Core.Entities;

namespace Saldo.Core.Data;

public static class EntryQueries
{
    /// <summary>
    /// The entries that are cash flow: everything except opening balances, which book money that
    /// was already there and so were neither earned nor spent in their month. Every total, the
    /// running total, the pivot, the charts and the emergency fund go through here; only the
    /// Ledger's list and the Investments page look at opening balances.
    /// </summary>
    public static IQueryable<Entry> CashFlow(this IQueryable<Entry> entries) => entries.Where(e => !e.IsOpeningBalance);

    /// <inheritdoc cref="CashFlow(IQueryable{Entry})"/>
    public static IEnumerable<Entry> CashFlow(this IEnumerable<Entry> entries) => entries.Where(e => !e.IsOpeningBalance);
}
