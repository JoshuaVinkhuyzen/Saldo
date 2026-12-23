namespace Saldo.Core.Formatting;

/// <summary>
/// The single place amounts, numbers and dates are turned into text and read back. Nothing in the
/// UI should format money or dates itself — route it through here so one setting change moves the
/// whole app. Lives in Core (no WPF) so a later Avalonia or mobile UI reuses it unchanged.
/// </summary>
public interface IValueFormatter
{
    FormatSettings Settings { get; }

    void Update(FormatSettings settings);

    /// <summary>
    /// The language month and day names are written in ("november 2026" in Dutch). Separate from
    /// <see cref="FormatSettings"/>: it follows the interface language, not a format choice.
    /// An unknown tag falls back to English.
    /// </summary>
    void SetLanguage(string cultureTag);

    /// <summary>For display: "€ 1.000.000,01", "-€ 5,00". Rounded to cents; never "-€ 0,00".</summary>
    string FormatMoney(decimal amount);

    /// <summary>As <see cref="FormatMoney"/> with a plus on a gain: "+€ 5,00", "-€ 5,00", "€ 0,00".</summary>
    string FormatSignedMoney(decimal amount);

    /// <summary>Without cents, for tables too tight for them: "€ 1.235", "-€ 5".</summary>
    string FormatWholeMoney(decimal amount);

    /// <summary>
    /// An amount in another currency than the main one, written the same way: "£ 40,00". A symbol
    /// several currencies share stands for the most used of them; the others go by their code
    /// ("CAD 40,00").
    /// </summary>
    string FormatMoneyIn(decimal amount, string currencyCode);

    /// <summary>For an editable text box: the digits only, no currency symbol.</summary>
    string FormatAmountForEditing(decimal amount);

    string FormatNumber(decimal value, int decimals);

    /// <summary>A share of a whole (0–1) as a percentage: "12 %", and "&lt;1 %" for a sliver that would round to nothing.</summary>
    string FormatShare(double fraction);

    string FormatDate(DateOnly date);

    /// <summary>A day written out, for headings: "Wednesday 13 August 2024".</summary>
    string FormatLongDate(DateOnly date);

    /// <summary>A month written out, for headings: "August 2024".</summary>
    string FormatMonth(DateOnly date);

    /// <summary>A day written out without its weekday: "13 August 2024".</summary>
    string FormatMediumDate(DateOnly date);

    /// <summary>
    /// A span written out, saying the shared month and year once: "9 – 15 November 2026",
    /// "29 September – 5 October 2026", "29 December 2025 – 4 January 2026".
    /// </summary>
    string FormatDateRange(DateOnly from, DateOnly to);

    /// <summary>
    /// Reads an amount a user typed. Tolerates the currency symbol, any whitespace (including the
    /// non-breaking kind that arrives via copy/paste) and grouping separators — and reads a lone
    /// dot or comma followed by one or two digits as the decimal point whichever is configured,
    /// so "12.50" is twelve-fifty even where the comma is the decimal separator.
    /// </summary>
    bool TryParseAmount(string? text, out decimal amount);

    /// <summary>
    /// Reads a plain number such as a percentage: digits with a dot or a comma as the decimal
    /// point, no grouping. A trailing "%" is ignored.
    /// </summary>
    bool TryParseNumber(string? text, out decimal value);

    /// <summary>
    /// Reads a date a user typed: in the configured format first, then more loosely — one-digit
    /// days and months, any of - / . as the separator, and the other common order when the
    /// configured one does not fit ("11-9-2026" with ISO dates configured is 11 September).
    /// </summary>
    bool TryParseDate(string? text, out DateOnly date);
}
