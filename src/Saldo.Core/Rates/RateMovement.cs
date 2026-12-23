using Saldo.Core.Entities;

namespace Saldo.Core.Rates;

/// <summary>
/// What money kept in other currencies gained or lost in the main one since it was counted. A
/// stored amount never moves with the rates; this says how far today's worth is from it.
/// </summary>
public static class RateMovement
{
    public static bool Applies(IEnumerable<IConvertedAmount> amounts, string mainCurrency) => Foreign(amounts, mainCurrency).Any();

    /// <summary>
    /// The change up to <paramref name="today"/>, in whole cents. It follows the published rates of both
    /// days, so an amount saved with the user's own rate moves from there. An amount whose
    /// currency has no rate stays as it was saved.
    /// </summary>
    public static async Task<decimal> SinceAsync(
        IExchangeRates rates, IEnumerable<IConvertedAmount> amounts, string mainCurrency, DateOnly today, CancellationToken ct = default)
    {
        var foreign = Foreign(amounts, mainCurrency).ToList();
        if (foreign.Count == 0)
        {
            return 0m;
        }

        var questions = foreign
            .SelectMany(a => new[] { new RateQuestion(a.OriginalCurrency!, a.Date), new RateQuestion(a.OriginalCurrency!, today) })
            .ToHashSet();
        var answers = await rates.GetManyAsync(mainCurrency, questions, ct);

        var moved = 0m;
        foreach (var amount in foreign)
        {
            var then = answers[new RateQuestion(amount.OriginalCurrency!, amount.Date)];
            var now = answers[new RateQuestion(amount.OriginalCurrency!, today)];
            if (then.Outcome == RateOutcome.Found && now.Outcome == RateOutcome.Found)
            {
                moved += Money.Round(amount.MainAmount * now.Rate / then.Rate) - amount.MainAmount;
            }
        }

        return moved;
    }

    private static IEnumerable<IConvertedAmount> Foreign(IEnumerable<IConvertedAmount> amounts, string mainCurrency) =>
        amounts.Where(a => a.OriginalCurrency is { } currency && currency != mainCurrency && a.MainAmount > 0m);
}
