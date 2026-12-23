namespace Saldo.Core.Entities;

/// <summary>
/// A row with an amount in the main currency that may have been given in another. Every figure in
/// Saldo is worked out from <see cref="MainAmount"/>; the other two say what it was before it was
/// converted, at its own day's rate. Both are null for an amount given in the main currency.
/// </summary>
public interface IConvertedAmount
{
    DateOnly Date { get; }

    /// <summary>The amount in the main currency.</summary>
    decimal MainAmount { get; set; }

    /// <summary>The amount as it was given, in <see cref="OriginalCurrency"/>.</summary>
    decimal? OriginalAmount { get; set; }

    /// <summary>Its ISO 4217 code ("GBP"), one of <see cref="Formatting.Currencies"/>.</summary>
    string? OriginalCurrency { get; set; }
}

public static class ConvertedAmount
{
    /// <summary>Checks and sets what an amount was given as; both null, or a currency Saldo lists and a valid amount.</summary>
    public static void SetOriginal(this IConvertedAmount row, decimal? amount, string? currency, bool allowZero = false)
    {
        if (amount is not { } given || currency is null)
        {
            row.OriginalAmount = null;
            row.OriginalCurrency = null;
            return;
        }

        row.OriginalCurrency = Formatting.Currencies.FindByCode(currency)?.Code ?? throw new UserErrorException("Choose a currency from the list.");
        row.OriginalAmount = Money.Checked(given, allowZero);
    }
}
