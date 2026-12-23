using Saldo.Core.Data;
using Saldo.Core.Entities;
using Saldo.Core.Enums;

namespace Saldo.Core.Dtos;

public record LedgerSummary(decimal TotalIncome, decimal TotalExpense)
{
    public decimal Net => TotalIncome - TotalExpense;

    /// <summary>
    /// What a list of entries adds up to. Opening balances are in the list but not in the sums:
    /// they are money that was already there, not money earned or spent.
    /// </summary>
    public static LedgerSummary Of(IEnumerable<Entry> entries)
    {
        decimal income = 0m, expense = 0m;
        foreach (var entry in entries.CashFlow())
        {
            if (entry.Type == EntryType.Income)
            {
                income += entry.Amount;
            }
            else
            {
                expense += entry.Amount;
            }
        }

        return new LedgerSummary(income, expense);
    }
}
