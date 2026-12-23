namespace Saldo.Core;

/// <summary>
/// A yearly rate in percent, compounding monthly at (1 + r)^(1/12), so twelve months at it come
/// to exactly the yearly rate. One small type for every balance with a rate: the Investments
/// futures, a debt's interest, and the rate on what is saved (<see cref="Services.SavingsProjector"/>). A rate is a ratio, not
/// money, so the growth runs in double; money stays decimal.
/// </summary>
public readonly record struct YearlyRate(decimal Percent)
{
    /// <summary>The lowest and highest rate a debt may have, in percent.</summary>
    public const decimal LowestDebtRate = 0m;

    public const decimal HighestDebtRate = 30m;

    /// <summary>The rate as a fraction: 4,5 % is 0,045.</summary>
    public double Fraction => (double)(Percent / 100m);

    /// <summary>What one month adds, as a fraction: (1 + r)^(1/12) − 1.</summary>
    public double Monthly => MonthlyOf(Fraction);

    /// <summary>What one month adds at a yearly rate given as a fraction.</summary>
    public static double MonthlyOf(double yearlyFraction) => Math.Pow(1 + yearlyFraction, 1.0 / 12) - 1;

    /// <summary>Whether the rate lies between <paramref name="lowest"/> and <paramref name="highest"/> percent, both included.</summary>
    public bool IsWithin(decimal lowest, decimal highest) => Percent >= lowest && Percent <= highest;

    /// <summary>The lowest and highest rate on savings, in percent (0.3.0): the same bounds as a debt's.</summary>
    public const decimal LowestSavingsRate = 0m;

    public const decimal HighestSavingsRate = 30m;

    /// <summary>
    /// A debt's rate, checked: between <see cref="LowestDebtRate"/> and <see cref="HighestDebtRate"/>
    /// percent, kept to two decimals. Null stays null (no rate given).
    /// </summary>
    public static decimal? CheckedDebtRate(decimal? percent) => Checked(percent, LowestDebtRate, HighestDebtRate);

    /// <summary>
    /// The rate on savings, checked: between <see cref="LowestSavingsRate"/> and
    /// <see cref="HighestSavingsRate"/> percent, kept to two decimals. Null stays null (not used).
    /// </summary>
    public static decimal? CheckedSavingsRate(decimal? percent) => Checked(percent, LowestSavingsRate, HighestSavingsRate);

    private static decimal? Checked(decimal? percent, decimal lowest, decimal highest)
    {
        if (percent is not { } value)
        {
            return null;
        }

        if (!new YearlyRate(value).IsWithin(lowest, highest))
        {
            throw new UserErrorException("Enter the rate as a percentage between {0} and {1}.", lowest, highest);
        }

        return Math.Round(value, 2, MidpointRounding.AwayFromZero);
    }
}
