using Saldo.Core.Rates;

namespace Saldo.Core.Tests.TestSupport;

/// <summary>Rates a test sets: what one of each currency is worth in euros, the same every day unless a day has its own.</summary>
public sealed class FakeRates : IExchangeRates
{
    public Dictionary<string, decimal> InEuros { get; } = new() { ["EUR"] = 1m, ["GBP"] = 1.15m, ["USD"] = 0.9m, ["IDR"] = 0.00005m };

    public Dictionary<(string Currency, DateOnly Date), decimal> OnDay { get; } = [];

    public bool Offline { get; set; }

    public bool Old { get; set; }

    /// <summary>When set, every answer waits for it.</summary>
    public TaskCompletionSource? Gate { get; set; }

    public List<RateQuestion> Asked { get; } = [];

    public async Task<IReadOnlyDictionary<RateQuestion, RateResult>> GetManyAsync(string to, IReadOnlyCollection<RateQuestion> questions, CancellationToken ct = default)
    {
        Asked.AddRange(questions);
        if (Gate is { } gate)
        {
            await gate.Task;
        }

        return questions.ToDictionary(q => q, q =>
            Offline ? new RateResult(RateOutcome.NoConnection)
            : Euros(q.From, q.Date) is { } from && Euros(to, q.Date) is { } target ? new RateResult(RateOutcome.Found, from / target, q.Date, Old)
            : new RateResult(RateOutcome.NotPublished));
    }

    private decimal? Euros(string currency, DateOnly date) =>
        OnDay.TryGetValue((currency, date), out var own) ? own
        : InEuros.TryGetValue(currency, out var rate) ? rate
        : null;
}
