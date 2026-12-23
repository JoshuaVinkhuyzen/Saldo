using Saldo.Core.Entities;
using Saldo.Core.Formatting;

namespace Saldo.Presentation.Services;

public static class OriginalAmounts
{
    /// <summary>What an amount was given as in another currency ("£ 40,00"); null for one given in the main currency.</summary>
    public static string? OriginalText(this IValueFormatter formatter, IConvertedAmount row) =>
        row is { OriginalAmount: { } amount, OriginalCurrency: { } currency } && currency != formatter.Settings.ListedCurrency?.Code ? formatter.FormatMoneyIn(amount, currency) : null;
}
