using Saldo.Core.Dtos;
using Saldo.Core.Entities;

namespace Saldo.Core.Services;

/// <summary>
/// Debts: each a subcategory of the built-in Debt category. Repayments are ordinary expenses on
/// it in the Ledger, borrowing is income on it, and a <b>balance update</b> (the debt's
/// counterpart of a valuation, stored as one) says what the lender says is owed on a date.
/// Everything a user can get wrong is reported as a <see cref="UserErrorException"/>.
/// </summary>
public interface IDebtService
{
    /// <summary>Every debt, or the one with <paramref name="debtId"/>, as of today.</summary>
    Task<DebtOverview> GetOverviewAsync(int? debtId = null, CancellationToken ct = default);

    /// <summary>The balance updates of every debt, or of one, oldest first, with their debt.</summary>
    Task<List<PortfolioValuation>> GetBalancesAsync(int? debtId = null, CancellationToken ct = default);

    /// <summary>
    /// A new debt: a subcategory of Debt named <paramref name="name"/>, its rate, and its first
    /// balance update — what was owed on <paramref name="since"/>. Every debt starts with one, so
    /// a debt needs no opening balance in the Ledger.
    /// </summary>
    Task<Subcategory> AddDebtAsync(string name, decimal owed, DateOnly since, decimal? yearlyRate, CancellationToken ct = default);

    /// <summary>Takes back <see cref="AddDebtAsync"/>: removes the debt's balance updates and the debt, unless entries use it.</summary>
    Task UndoAddDebtAsync(int debtId, CancellationToken ct = default);

    /// <summary>Renames a debt and sets its yearly rate (null for none given).</summary>
    Task UpdateDebtAsync(int debtId, string name, decimal? yearlyRate, CancellationToken ct = default);

    /// <summary>What is owed on a date; replaces the debt's balance update on that date if there is one.</summary>
    Task<ValuationSaved> AddBalanceAsync(int debtId, DateOnly date, decimal owed, string? notes = null, CancellationToken ct = default);

    /// <summary>Reverts <see cref="AddBalanceAsync"/>: restores what it replaced, or removes it.</summary>
    Task UndoBalanceSaveAsync(ValuationSaved saved, CancellationToken ct = default);

    /// <summary>Changes a balance update. Refuses a date where that debt already has another.</summary>
    Task UpdateBalanceAsync(int balanceId, int debtId, DateOnly date, decimal owed, string? notes = null, CancellationToken ct = default);

    /// <summary>Removes a balance update for good and returns what it was, so it can be put back.</summary>
    /// <summary>
    /// A user error when a balance update on <paramref name="date"/> would come before the debt's
    /// first one (the first one itself may move). Asked before any question about the update.
    /// </summary>
    Task CheckBalanceDateAsync(int debtId, DateOnly date, int? balanceId = null, CancellationToken ct = default);

    /// <summary>Puts a balance update back as it was (undoing a change or a delete), whatever its date.</summary>
    Task RestoreBalanceAsync(PortfolioValuation before, CancellationToken ct = default);

    Task<PortfolioValuation> DeleteBalanceAsync(int balanceId, CancellationToken ct = default);
}
