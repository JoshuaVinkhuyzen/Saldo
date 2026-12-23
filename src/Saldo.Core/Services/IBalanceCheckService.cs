using Saldo.Core.Entities;

namespace Saldo.Core.Services;

/// <summary>One balance check as the list shows it: what it says, and what Saldo had counted for its day.</summary>
public sealed record BalanceCheckInfo(int Id, DateOnly Date, decimal Amount, decimal Counted)
{
    /// <summary>The places it was in; empty for one plain total.</summary>
    public IReadOnlyList<SavingsPlace> Places { get; init; } = [];

    /// <summary>What a plain total was given as in another currency, with <see cref="OriginalCurrency"/>; null otherwise.</summary>
    public decimal? OriginalAmount { get; init; }

    public string? OriginalCurrency { get; init; }

    /// <summary>How far the check moved the running total: usually an entry that was forgotten.</summary>
    public decimal Difference => Amount - Counted;
}

/// <summary>What a check on a day would meet, for the dialog to say before it is saved.</summary>
/// <param name="Counted">What Saldo counts for that day without a check on it: the latest earlier check or the starting balance, plus the entries since, that day's included.</param>
/// <param name="Existing">The check already on that day (other than the one being changed), which saving replaces.</param>
public sealed record BalanceCheckPreview(DateOnly Date, decimal Counted, BalanceCheck? Existing);

/// <summary>What saving a check did, so the page can say it and Undo can take it back.</summary>
/// <param name="Id">The check saved.</param>
/// <param name="Counted">What Saldo had counted for its day before it.</param>
/// <param name="Before">The saved row as it was, when there was one (a check changed, or the one on that day overwritten); null for a new row.</param>
/// <param name="Replaced">The check that was on that day and is replaced: the same row as <paramref name="Before"/>, or another one removed to make room for a check moved there.</param>
public sealed record BalanceCheckSaved(int Id, DateOnly Date, decimal Amount, decimal Counted, BalanceCheck? Before, BalanceCheck? Replaced)
{
    public decimal Difference => Amount - Counted;
}

/// <summary>
/// The ledger's balance checks: "on this date all my money together is € X". See
/// <see cref="BalanceCheck"/>. Saldo never asks for one; the user may tell it.
/// </summary>
public interface IBalanceCheckService
{
    /// <summary>Every check, newest first, each with what Saldo had counted for its day.</summary>
    Task<IReadOnlyList<BalanceCheckInfo>> GetAllAsync(CancellationToken ct = default);

    /// <summary>What Saldo counts for <paramref name="date"/> without a check on it, and the check that is on it.</summary>
    /// <param name="editingId">The check being changed: left out, as if it were not there.</param>
    Task<BalanceCheckPreview> PreviewAsync(DateOnly date, int? editingId = null, CancellationToken ct = default);

    /// <summary>
    /// Saves a check, or changes one (<paramref name="id"/>). One per day: a check already on that day
    /// is replaced, and kept in the result for Undo. Zero or more, at most <see cref="Money.Largest"/>,
    /// dated between 1900 and today, and not before the starting balance.
    /// </summary>
    /// <param name="places">What was in each place, already in the main currency; a single one without a name is a plain total.</param>
    Task<BalanceCheckSaved> SaveAsync(IReadOnlyList<SavingsPlace> places, DateOnly date, int? id = null, CancellationToken ct = default);

    /// <summary>The same for one plain total in the main currency.</summary>
    Task<BalanceCheckSaved> SaveAsync(decimal amount, DateOnly date, int? id = null, CancellationToken ct = default);

    /// <summary>Takes <see cref="SaveAsync"/> back: the check as it was, the one it replaced put back, or the new one gone.</summary>
    Task UndoSaveAsync(BalanceCheckSaved saved, CancellationToken ct = default);

    /// <summary>Removes a check; returns it as it was, for <see cref="RestoreAsync"/>.</summary>
    Task<BalanceCheck> DeleteAsync(int id, CancellationToken ct = default);

    /// <summary>Puts a removed check back, with the identity it had.</summary>
    Task RestoreAsync(BalanceCheck removed, CancellationToken ct = default);
}
