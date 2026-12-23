using System.Globalization;

namespace Saldo.Core.Formatting;

/// <summary>
/// Builds its own <see cref="NumberFormatInfo"/> from <see cref="FormatSettings"/> rather than
/// relying on a culture, so each part (symbol, separators, date pattern) can be set independently.
/// Money is assembled by hand instead of using "C" because .NET's currency patterns are a numbered
/// enum that cannot express every symbol/position/spacing combination cleanly.
/// </summary>
public sealed class ValueFormatter : IValueFormatter
{
    private NumberFormatInfo _numberFormat = null!;

    // Month and day names: English (invariant) until a language is set.
    private CultureInfo _names = CultureInfo.InvariantCulture;

    private WrittenDates _written = WrittenDates.Plain;

    /// <summary>
    /// How a language writes a date out in words. "%d", not "d": on its own "d" is .NET's standard
    /// short-date pattern, not the day number.
    /// </summary>
    /// <param name="Long">With the day of the week.</param>
    /// <param name="DayFirst">
    /// Whether a range leaves out of its start what the end repeats ("3 – 9 May 2026"); a language that
    /// writes the year first leaves it out of the end ("2026年5月3日 – 9日").
    /// </param>
    private sealed record WrittenDates(string Long, string Medium, string MonthAndDay, string Day, string Month, bool DayFirst = true)
    {
        public static readonly WrittenDates Plain = new("dddd d MMMM yyyy", "d MMMM yyyy", "d MMMM", "%d", "MMMM yyyy");

        public static WrittenDates Of(CultureInfo language) => language.TwoLetterISOLanguageName switch
        {
            "de" => new("dddd, d. MMMM yyyy", "d. MMMM yyyy", "d. MMMM", "d.", "MMMM yyyy"),
            "es" => new("dddd, d 'de' MMMM 'de' yyyy", "d 'de' MMMM 'de' yyyy", "d 'de' MMMM", "%d", "MMMM 'de' yyyy"),
            "pt" => new("dddd, d 'de' MMMM 'de' yyyy", "d 'de' MMMM 'de' yyyy", "d 'de' MMMM", "%d", "MMMM 'de' yyyy"),
            "ru" => new("dddd, d MMMM yyyy", "d MMMM yyyy", "d MMMM", "%d", "MMMM yyyy"),
            "zh" or "ja" => new("yyyy年M月d日 dddd", "yyyy年M月d日", "M月d日", "d日", "yyyy年M月", DayFirst: false),
            "ko" => new("yyyy년 M월 d일 dddd", "yyyy년 M월 d일", "M월 d일", "d일", "yyyy년 M월", DayFirst: false),
            _ => Plain,
        };
    }

    public ValueFormatter()
        : this(FormatSettings.Default)
    {
    }

    public ValueFormatter(FormatSettings settings) => Update(settings);

    public FormatSettings Settings { get; private set; } = FormatSettings.Default;

    public void SetLanguage(string cultureTag)
    {
        try
        {
            _names = string.IsNullOrWhiteSpace(cultureTag) || cultureTag.StartsWith("en", StringComparison.OrdinalIgnoreCase)
                ? CultureInfo.InvariantCulture
                : CultureInfo.GetCultureInfo(cultureTag);
        }
        catch (CultureNotFoundException)
        {
            _names = CultureInfo.InvariantCulture;
        }

        _written = WrittenDates.Of(_names);
    }

    public void Update(FormatSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        Settings = settings;

        var format = (NumberFormatInfo)CultureInfo.InvariantCulture.NumberFormat.Clone();
        format.NumberDecimalSeparator = settings.DecimalSeparator;
        format.NumberGroupSeparator = settings.GroupSeparator;
        format.NumberGroupSizes = string.IsNullOrEmpty(settings.GroupSeparator) ? [0] : [3];
        format.NumberDecimalDigits = 2;
        format.NumberNegativePattern = 1; // -n
        _numberFormat = format;
    }

    // Rounded here, by the same rule Core stores with, before the sign is decided: -0,004 is
    // "€ 0,00", not "-€ 0,00".
    public string FormatMoney(decimal amount) => Compose(Money.Round(amount), "N2", plusSign: false);

    public string FormatSignedMoney(decimal amount) => Compose(Money.Round(amount), "N2", plusSign: true);

    public string FormatWholeMoney(decimal amount) =>
        Compose(Math.Round(amount, 0, MidpointRounding.AwayFromZero), "N0", plusSign: false);

    public string FormatMoneyIn(decimal amount, string currencyCode)
    {
        var symbol = Currencies.FindByCode(currencyCode) is { } currency && Currencies.FindBySymbol(currency.Symbol) == currency
            ? currency.Symbol
            : currencyCode;
        return Compose(Money.Round(amount), "N2", plusSign: false, symbol);
    }

    private string Compose(decimal rounded, string numberFormat, bool plusSign, string? symbol = null)
    {
        var sign = rounded < 0 ? "-" : plusSign && rounded > 0 ? "+" : string.Empty;
        var digits = Math.Abs(rounded).ToString(numberFormat, _numberFormat);
        // A code reads as a word ("CAD 40,00"), so it is always set apart from the digits.
        var isCode = symbol is { Length: 3 } && symbol.All(char.IsAsciiLetterUpper);
        symbol ??= Settings.CurrencySymbol;
        var gap = Settings.SpaceBetweenSymbolAndAmount || isCode ? " " : string.Empty;

        return Settings.SymbolBeforeAmount
            ? $"{sign}{symbol}{gap}{digits}"
            : $"{sign}{digits}{gap}{symbol}";
    }

    public string FormatAmountForEditing(decimal amount) => Money.Round(amount).ToString("N2", _numberFormat);

    public string FormatNumber(decimal value, int decimals) =>
        Math.Round(value, decimals, MidpointRounding.AwayFromZero)
            .ToString("N" + decimals.ToString(CultureInfo.InvariantCulture), _numberFormat);

    public string FormatShare(double fraction)
    {
        if (double.IsNaN(fraction) || double.IsInfinity(fraction))
        {
            return string.Empty;
        }

        return fraction > 0 && fraction < 0.005
            ? "<1 %"
            : $"{FormatNumber((decimal)(fraction * 100), 0)} %";
    }

    public string FormatDate(DateOnly date) => date.ToString(Settings.DateFormat, CultureInfo.InvariantCulture);

    // Day and month names follow the UI language, not the date-format setting, which only
    // governs the numeric date. The invariant culture's names are the English ones.
    public string FormatLongDate(DateOnly date) => date.ToString(_written.Long, _names);

    public string FormatMonth(DateOnly date) => date.ToString(_written.Month, _names);

    public string FormatMediumDate(DateOnly date) => date.ToString(_written.Medium, _names);

    public string FormatDateRange(DateOnly from, DateOnly to)
    {
        if (from == to)
        {
            return FormatMediumDate(from);
        }

        var shortened = (from.Year, from.Month) == (to.Year, to.Month) ? _written.Day
            : from.Year == to.Year ? _written.MonthAndDay
            : _written.Medium;

        // An en dash with spaces: a range, not a hyphenated word.
        return _written.DayFirst
            ? $"{from.ToString(shortened, _names)} – {FormatMediumDate(to)}"
            : $"{FormatMediumDate(from)} – {to.ToString(shortened, _names)}";
    }

    public bool TryParseAmount(string? text, out decimal amount)
    {
        amount = 0m;

        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var cleaned = text.Replace(Settings.CurrencySymbol, string.Empty, StringComparison.Ordinal);

        // Strip every flavour of whitespace, not just ' ' — non-breaking spaces arrive via copy/paste
        // from spreadsheets and bank statements — and a grouping character that is neither dot nor
        // comma (a space, an apostrophe) can only ever be grouping.
        var group = Settings.GroupSeparator;
        cleaned = new string(cleaned
            .Where(character => !char.IsWhiteSpace(character)
                && !(group.Length == 1 && group[0] is not ('.' or ',') && character == group[0]))
            .ToArray());

        var negative = false;
        if (cleaned.StartsWith('-') || cleaned.StartsWith('+'))
        {
            negative = cleaned[0] == '-';
            cleaned = cleaned[1..];
        }

        if (cleaned.Length == 0 || cleaned.Any(character => !char.IsAsciiDigit(character) && character is not ('.' or ',')))
        {
            return false;
        }

        if (!TryNormalise(cleaned, out var invariant))
        {
            return false;
        }

        if (!decimal.TryParse(invariant, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out amount))
        {
            amount = 0m;
            return false;
        }

        if (negative)
        {
            amount = -amount;
        }

        return true;
    }

    /// <summary>
    /// Decides which of the dots and commas in <paramref name="digits"/> is the decimal point and
    /// rewrites the number with a dot for it and no grouping.
    /// </summary>
    /// <remarks>
    /// People type the decimal point their keyboard or their habit gives them, whatever the
    /// setting says — and a phone's number pad often has only the dot. So:
    /// <list type="bullet">
    /// <item>both characters present: the last one is the decimal point ("1.234,56", "1,234.56");</item>
    /// <item>one character, several times: grouping ("1.000.000");</item>
    /// <item>one character, once: the configured decimal separator is the decimal point; the other
    /// character is grouping only when it looks like it ("1.250": exactly three digits after it,
    /// one to three before), and the decimal point otherwise ("12.50", "0.5").</item>
    /// </list>
    /// </remarks>
    private bool TryNormalise(string digits, out string invariant)
    {
        invariant = digits;
        var dots = digits.Count(c => c == '.');
        var commas = digits.Count(c => c == ',');

        if (dots == 0 && commas == 0)
        {
            return true;
        }

        if (dots > 0 && commas > 0)
        {
            var decimalPoint = digits.LastIndexOf('.') > digits.LastIndexOf(',') ? '.' : ',';
            var grouping = decimalPoint == '.' ? ',' : '.';
            if (digits.Count(c => c == decimalPoint) != 1)
            {
                return false;
            }

            var whole = digits[..digits.IndexOf(decimalPoint)];
            if (!IsGrouped(whole, grouping))
            {
                return false;
            }

            invariant = whole.Replace(grouping.ToString(), string.Empty, StringComparison.Ordinal)
                + "." + digits[(digits.IndexOf(decimalPoint) + 1)..];
            return true;
        }

        var mark = dots > 0 ? '.' : ',';
        if (dots + commas > 1)
        {
            if (!IsGrouped(digits, mark))
            {
                return false;
            }

            invariant = digits.Replace(mark.ToString(), string.Empty, StringComparison.Ordinal);
            return true;
        }

        var at = digits.IndexOf(mark);
        var (before, after) = (digits[..at], digits[(at + 1)..]);
        var isDecimal = mark.ToString() == Settings.DecimalSeparator
            || !(mark.ToString() == Settings.GroupSeparator && after.Length == 3 && before.Length is >= 1 and <= 3 && before != "0");

        invariant = isDecimal ? $"{(before.Length == 0 ? "0" : before)}.{after}" : before + after;
        return true;
    }

    /// <summary>"1.234.567": one to three digits, then groups of exactly three.</summary>
    private static bool IsGrouped(string digits, char mark)
    {
        var groups = digits.Split(mark);
        return groups[0].Length is >= 1 and <= 3 && groups.Skip(1).All(g => g.Length == 3);
    }

    public bool TryParseNumber(string? text, out decimal value)
    {
        value = 0m;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var cleaned = new string(text.Where(c => !char.IsWhiteSpace(c) && c != '%').ToArray()).Replace(',', '.');
        return cleaned.Count(c => c == '.') <= 1
            && decimal.TryParse(
                cleaned,
                NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture,
                out value);
    }

    public bool TryParseDate(string? text, out DateOnly date)
    {
        date = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var typed = text.Trim();
        if (DateOnly.TryParseExact(typed, Settings.DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out date))
        {
            return true;
        }

        // Three numbers with any of - / . or a space between them.
        var parts = typed.Split(['-', '/', '.', ' '], StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 3 || parts.Any(p => p.Length > 4 || !p.All(char.IsAsciiDigit)))
        {
            return false;
        }

        var numbers = parts.Select(p => int.Parse(p, CultureInfo.InvariantCulture)).ToArray();

        // A four-digit number can only be the year, which settles the order at once.
        if (parts[0].Length == 4)
        {
            return TryBuild(numbers[0], numbers[1], numbers[2], out date);
        }

        if (parts[2].Length != 4)
        {
            return false;
        }

        // Year last: day-month or month-day. The configured order decides when it says; with
        // year-first dates configured it does not, and day-month — what most of the world
        // writes — is tried first.
        var monthFirst = Settings.DateFormat.StartsWith('M');
        return monthFirst
            ? TryBuild(numbers[2], numbers[0], numbers[1], out date) || TryBuild(numbers[2], numbers[1], numbers[0], out date)
            : TryBuild(numbers[2], numbers[1], numbers[0], out date) || TryBuild(numbers[2], numbers[0], numbers[1], out date);
    }

    private static bool TryBuild(int year, int month, int day, out DateOnly date)
    {
        date = default;
        if (year < 1 || year > 9999 || month is < 1 or > 12 || day < 1 || day > DateTime.DaysInMonth(year, month))
        {
            return false;
        }

        date = new DateOnly(year, month, day);
        return true;
    }
}
