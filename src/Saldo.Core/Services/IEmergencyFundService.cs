using Saldo.Core.Dtos;

namespace Saldo.Core.Services;

public interface IEmergencyFundService
{
    /// <summary>
    /// Target = what an average month cost over the last year (or over as much history as there
    /// is) × <paramref name="months"/>. Expenses only, never Investment/Pension, and one-off big
    /// expenses only when <paramref name="includeOneOffs"/>. The months chosen change the target
    /// alone — not the period the average is taken from.
    /// </summary>
    Task<EmergencyFundResult> CalculateTargetAsync(int months, bool includeOneOffs = false, CancellationToken ct = default);

    /// <summary>
    /// A guess at what the user has saved: the Ledger's running total as of today. Entries dated
    /// ahead and opening balances are left out; money paid into Investment or Pension has already
    /// left it. The ledger's starting balance is added from its date. The one place the guess is
    /// worked out. Set it against the target with <see cref="FundStanding.Of"/>.
    /// </summary>
    Task<SavedEstimate> EstimateSavedAsync(CancellationToken ct = default);

    /// <summary>
    /// The savings account's yearly rate now, or null when none was given. It is for looking ahead
    /// only (<see cref="SavingsProjector"/>): Saldo never adds interest to what is saved itself.
    /// </summary>
    Task<YearlyRate?> GetSavingsRateAsync(CancellationToken ct = default);

    /// <summary>Remembers the savings rate, or forgets it (null). Between 0 and 30 %; gives back what was stored.</summary>
    Task<YearlyRate?> SaveSavingsRateAsync(decimal? percent, CancellationToken ct = default);

    /// <summary>Whether the user counts one-offs in the target. Off by default.</summary>
    Task<bool> GetIncludeOneOffsAsync(CancellationToken ct = default);

    Task<int> GetConfiguredMonthsAsync(CancellationToken ct = default);

    /// <summary>Remembers both choices in one write.</summary>
    Task SaveChoicesAsync(int months, bool includeOneOffs, CancellationToken ct = default);
}
