namespace Saldo.Core;

/// <summary>
/// The two rules every amount follows before it is stored or shown: whole cents, rounded the way
/// people round (a half goes away from zero — .NET's default is banker's rounding, which would
/// disagree with the formatter by a cent now and then), and no larger than <see cref="Largest"/>.
/// </summary>
public static class Money
{
    /// <summary>
    /// The largest single amount Saldo accepts. Far above any real entry in any currency, and far
    /// enough below what a decimal can hold that a lifetime of them still adds up.
    /// </summary>
    public const decimal Largest = 999_999_999_999.99m;

    /// <summary>To whole cents, a half away from zero.</summary>
    public static decimal Round(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);

    /// <summary>
    /// An amount typed by the user, ready to store: rounded to cents and checked to be above zero
    /// (or zero, when <paramref name="allowZero"/>) and no more than <see cref="Largest"/>.
    /// </summary>
    public static decimal Checked(decimal amount, bool allowZero = false)
    {
        if (amount > Largest)
        {
            throw new UserErrorException("That amount is too large. The most Saldo accepts is {0}.", Largest);
        }

        var rounded = Round(amount);
        if (rounded < 0m || (rounded == 0m && !allowZero))
        {
            throw new UserErrorException(allowZero ? "Enter an amount of zero or more." : "Enter an amount above zero.");
        }

        return rounded;
    }
}
