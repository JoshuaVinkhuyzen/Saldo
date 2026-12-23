namespace Saldo.Core.Rates;

public enum RateOutcome
{
    /// <summary>There is a rate, of the day in <see cref="RateResult.Date"/>.</summary>
    Found,

    /// <summary>Offline (or no usable answer), and nothing kept on this device covers the day.</summary>
    NoConnection,

    /// <summary>The source publishes no rate between these two currencies for that day.</summary>
    NotPublished,
}

/// <summary>What was found: how much of the wanted currency one unit of the other is worth.</summary>
/// <param name="Rate">Set when <see cref="RateOutcome.Found"/>; always above zero.</param>
/// <param name="Date">The day the rate is of: the one asked for, or the last working day before it.</param>
/// <param name="IsOld">True when a newer rate should exist but could not be fetched.</param>
public sealed record RateResult(RateOutcome Outcome, decimal Rate = 0m, DateOnly Date = default, bool IsOld = false);

/// <summary>What one unit of a currency was worth on a day.</summary>
public readonly record struct RateQuestion(string From, DateOnly Date);

/// <summary>
/// Exchange rates, one a day. An amount in another currency is converted at its own day's rate when
/// it is saved, and kept beside the outcome (<see cref="Entities.IConvertedAmount"/>), so what is
/// stored doesn't move when rates do.
/// </summary>
public interface IExchangeRates
{
    /// <summary>
    /// How much one <paramref name="from"/> was worth in <paramref name="to"/> (ISO 4217 codes) on
    /// <paramref name="date"/>. Never throws for a network or an answer that goes wrong.
    /// </summary>
    async Task<RateResult> GetAsync(string from, string to, DateOnly date, CancellationToken ct = default)
    {
        var question = new RateQuestion(from, date);
        return (await GetManyAsync(to, [question], ct))[question];
    }

    /// <summary>The same for many currencies and days at once, all into <paramref name="to"/>: the table is read once.</summary>
    Task<IReadOnlyDictionary<RateQuestion, RateResult>> GetManyAsync(string to, IReadOnlyCollection<RateQuestion> questions, CancellationToken ct = default);
}
