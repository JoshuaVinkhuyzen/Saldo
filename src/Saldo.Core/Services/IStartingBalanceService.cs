using Saldo.Core.Entities;

namespace Saldo.Core.Services;

/// <summary>The ledger's one starting balance: what the user had saved when they began. See <see cref="StartingBalance"/>.</summary>
public interface IStartingBalanceService
{
    /// <summary>The starting balance, or null when none was given.</summary>
    Task<StartingBalance?> GetAsync(CancellationToken ct = default);

    /// <summary>
    /// The date a new starting balance is offered: the day before the first entry, so the running
    /// total starts from it, or today for an empty ledger. Never after today.
    /// </summary>
    Task<DateOnly> SuggestDateAsync(CancellationToken ct = default);

    /// <summary>
    /// Gives the ledger its starting balance, or changes the one it has: there is only ever one.
    /// Zero or more, at most <see cref="Money.Largest"/>, dated between 1900 and today, and not after
    /// the first balance check.
    /// </summary>
    Task<StartingBalance> SetAsync(decimal amount, DateOnly date, CancellationToken ct = default);

    /// <summary>Takes the starting balance away. False when there was none.</summary>
    Task<bool> RemoveAsync(CancellationToken ct = default);
}
