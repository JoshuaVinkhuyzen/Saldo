namespace Saldo.Core.Formatting;

/// <summary>
/// How amounts and dates are shown and read back. Every part is independent on purpose: a user
/// may want euro amounts with ISO dates, which no single CultureInfo offers. Defaults are
/// Joshua's: "€ 1.000.000,01" and "2026-11-05".
/// </summary>
public sealed record FormatSettings
{
    public string CurrencySymbol { get; init; } = "€";

    /// <summary>
    /// Which currency the symbol was picked as (ISO 4217, from <see cref="Currencies"/>), so the
    /// picker can show "Canadian dollar" rather than the first "$" it finds. Empty for a symbol
    /// typed by hand. Display only: amounts are written with <see cref="CurrencySymbol"/>.
    /// </summary>
    public string CurrencyCode { get; init; } = "EUR";

    /// <summary>
    /// The main currency, when it is one from the list; null for a symbol typed by hand. Everything
    /// is kept and added up in it, and only with it can amounts in another currency be converted.
    /// </summary>
    public Currency? ListedCurrency => Currencies.FindByCode(CurrencyCode) is { } listed && listed.Symbol == CurrencySymbol ? listed : null;

    /// <summary>True puts the symbol in front ("€ 5,00"), false after ("5,00 €").</summary>
    public bool SymbolBeforeAmount { get; init; } = true;

    public bool SpaceBetweenSymbolAndAmount { get; init; } = true;

    public string DecimalSeparator { get; init; } = ",";

    /// <summary>Thousands separator. Empty string means no grouping.</summary>
    public string GroupSeparator { get; init; } = ".";

    /// <summary>
    /// A .NET custom date format string. The user picks from <see cref="DateFormats.Supported"/>;
    /// the formatter itself accepts any pattern.
    /// </summary>
    public string DateFormat { get; init; } = "yyyy-MM-dd";

    /// <summary>
    /// The day a week starts on: the Ledger's Week, Analytics' week columns and the calendar's
    /// first column. One of <see cref="Weeks.FirstDays"/>. Monday by default, which is what every
    /// ledger had before it was a setting; a new database takes it from the region.
    /// </summary>
    public DayOfWeek FirstDayOfWeek { get; init; } = DayOfWeek.Monday;

    public static FormatSettings Default { get; } = new();

    /// <summary>
    /// A starting point taken from a device's region, for a new database: its currency, where
    /// the symbol goes, its separators, the nearest supported date format and the first day of
    /// the week. Anything the
    /// region does not settle (the invariant culture, an unusual separator) keeps the default.
    /// </summary>
    /// <param name="culture">How the device writes amounts and dates.</param>
    /// <param name="homeRegion">
    /// Where the person is, as the device keeps it apart from its formats (Windows' home location,
    /// an Android region preference), as a two-letter ISO 3166 code. When it gives a currency
    /// Saldo offers, that is the currency, and nothing else changes: a Dutch user on an en-US
    /// Windows writes amounts the American way, in euros. Null or unknown means the culture's own.
    /// </param>
    public static FormatSettings FromCulture(System.Globalization.CultureInfo culture, string? homeRegion = null)
    {
        ArgumentNullException.ThrowIfNull(culture);
        if (culture.IsNeutralCulture || string.IsNullOrEmpty(culture.Name))
        {
            return CurrencyOfRegion(homeRegion) is { } only
                ? Default with { CurrencySymbol = only.Symbol, CurrencyCode = only.Code }
                : Default;
        }

        var numbers = culture.NumberFormat;
        var decimalSeparator = numbers.NumberDecimalSeparator is "," or "." ? numbers.NumberDecimalSeparator : Default.DecimalSeparator;

        // Regions write their thousands gap as a no-break or narrow space; Saldo offers a plain one.
        var groupSeparator = numbers.NumberGroupSeparator switch
        {
            "." or "," => numbers.NumberGroupSeparator,
            " " or " " or " " or " " => " ",
            "'" or "’" => "'",
            _ => decimalSeparator == "," ? "." : ",",
        };
        if (groupSeparator == decimalSeparator)
        {
            groupSeparator = decimalSeparator == "," ? "." : ",";
        }

        Currency? currency = null;
        try
        {
            currency = Currencies.FindByCode(new System.Globalization.RegionInfo(culture.Name).ISOCurrencySymbol);
        }
        catch (ArgumentException)
        {
            // A culture without a region: keep the default currency.
        }

        currency = CurrencyOfRegion(homeRegion) ?? currency;

        // .NET's positive patterns: 0 "$n", 1 "n$", 2 "$ n", 3 "n $".
        var pattern = numbers.CurrencyPositivePattern;

        return new FormatSettings
        {
            CurrencySymbol = currency?.Symbol ?? Default.CurrencySymbol,
            CurrencyCode = currency?.Code ?? Default.CurrencyCode,
            SymbolBeforeAmount = pattern is 0 or 2,
            SpaceBetweenSymbolAndAmount = pattern is 2 or 3,
            DecimalSeparator = decimalSeparator,
            GroupSeparator = groupSeparator,
            DateFormat = DateFormats.Nearest(culture.DateTimeFormat.ShortDatePattern),
            FirstDayOfWeek = Weeks.IsOffered(culture.DateTimeFormat.FirstDayOfWeek)
                ? culture.DateTimeFormat.FirstDayOfWeek
                : Default.FirstDayOfWeek,
        };
    }

    /// <summary>The currency of a region given by its two-letter code, when Saldo offers it.</summary>
    private static Currency? CurrencyOfRegion(string? region)
    {
        if (region is not { Length: 2 })
        {
            return null;
        }

        try
        {
            return Currencies.FindByCode(new System.Globalization.RegionInfo(region).ISOCurrencySymbol);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }
}
