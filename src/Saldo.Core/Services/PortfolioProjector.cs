using Saldo.Core.Dtos;

namespace Saldo.Core.Services;

/// <summary>
/// Grows a portfolio forward month by month at a chosen yearly rate, with a fixed amount paid in
/// each month. Pure arithmetic, so the page can redraw three scenarios as a slider moves.
/// An estimate, not a promise: real returns arrive unevenly and can be negative.
/// </summary>
public static class PortfolioProjector
{
    /// <summary>The fewest years of valuations a past growth rate is taken from.</summary>
    public const int MinimumHistoryYears = 2;

    public const int MinimumYears = 1;

    public const int MaximumYears = 50;

    /// <summary>The lowest and highest yearly rate, in percent, a scenario may use.</summary>
    public const decimal LowestRate = -20m;

    public const decimal HighestRate = 30m;

    /// <summary>
    /// Three rates, in percent a year, read from a portfolio's own past: expected is its past
    /// growth rate; conservative and aggressive sit one typical year's swing (one standard
    /// deviation of yearly returns) below and above it. With no measured swing, ±3 points — a
    /// common planner's spread. The swing is kept between 1 and 8 points so a very calm or very
    /// wild history still gives a usable fan, every rate is rounded to half a point, and all
    /// three stay inside what a scenario accepts.
    /// </summary>
    public static (decimal Conservative, decimal Expected, decimal Aggressive) SuggestRates(double pastRate, double? yearlyVolatility)
    {
        static decimal Half(double percent) => Math.Round((decimal)percent * 2, MidpointRounding.AwayFromZero) / 2;

        var spread = Half(Math.Clamp((yearlyVolatility ?? 0.03) * 100, 1, 8));
        var expected = Math.Clamp(Half(Math.Clamp(pastRate, -1, 10) * 100), LowestRate + spread, HighestRate - spread);
        return (expected - spread, expected, expected + spread);
    }

    /// <summary>
    /// Null when the three rates can be used; otherwise an English sentence (a translation key)
    /// saying what is wrong: one out of range, or the three not in order. Conservative must not be
    /// above expected, nor expected above aggressive — otherwise the names would lie.
    /// </summary>
    public static string? ValidateRates(decimal conservative, decimal expected, decimal aggressive)
    {
        if (new[] { conservative, expected, aggressive }.Any(r => r is < LowestRate or > HighestRate))
        {
            return "Enter each rate as a percentage between {0} and {1}.";
        }

        return conservative > expected || expected > aggressive
            ? "Put the rates in order: conservative lowest, aggressive highest."
            : null;
    }

    /// <summary>
    /// Monthly points from <paramref name="start"/> (the starting point itself first) to
    /// <paramref name="years"/> later. The rate compounds monthly at (1 + rate)^(1/12), so a full
    /// year with nothing paid in grows by exactly <paramref name="annualRate"/>; each month's
    /// contribution is added at the month's end. <paramref name="start"/> is today — the
    /// projection looks ahead from now, not from whenever the portfolio was last valued.
    /// </summary>
    public static IReadOnlyList<PortfolioPoint> Project(
        DateOnly start,
        decimal value,
        decimal paidIn,
        decimal monthlyContribution,
        double annualRate,
        int years)
    {
        if (years < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(years), "Years cannot be negative.");
        }

        var monthly = YearlyRate.MonthlyOf(annualRate);
        var points = new List<PortfolioPoint>(years * 12 + 1) { new(start, paidIn, value) };

        // Growth runs in double (a rate), and money is rounded back to cents at each step.
        var current = (double)value;
        for (var month = 1; month <= years * 12; month++)
        {
            current = current * (1 + monthly) + (double)monthlyContribution;
            paidIn += monthlyContribution;
            points.Add(new PortfolioPoint(start.AddMonths(month), paidIn, Money.Round((decimal)Math.Min(current, (double)decimal.MaxValue / 2))));
        }

        return points;
    }
}
