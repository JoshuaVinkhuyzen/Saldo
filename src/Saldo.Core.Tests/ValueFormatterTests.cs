using Saldo.Core.Formatting;

namespace Saldo.Core.Tests;

public class ValueFormatterTests
{
    private static ValueFormatter Default() => new(FormatSettings.Default);

    [Theory]
    [InlineData(1000000.01, "€ 1.000.000,01")]
    [InlineData(0, "€ 0,00")]
    [InlineData(5, "€ 5,00")]
    [InlineData(1234.5, "€ 1.234,50")]
    [InlineData(999.999, "€ 1.000,00")]
    public void FormatMoney_uses_euro_dot_thousands_comma_decimals(decimal amount, string expected) =>
        Assert.Equal(expected, Default().FormatMoney(amount));

    [Fact]
    public void FormatMoney_puts_the_sign_before_the_symbol()
    {
        Assert.Equal("-€ 5,00", Default().FormatMoney(-5m));
    }

    [Fact]
    public void FormatMoney_can_put_the_symbol_after_the_amount()
    {
        var formatter = new ValueFormatter(FormatSettings.Default with { SymbolBeforeAmount = false });

        Assert.Equal("1.234,50 €", formatter.FormatMoney(1234.5m));
    }

    [Fact]
    public void FormatMoney_honours_swapped_separators()
    {
        var formatter = new ValueFormatter(FormatSettings.Default with
        {
            CurrencySymbol = "$",
            DecimalSeparator = ".",
            GroupSeparator = ",",
        });

        Assert.Equal("$ 1,000,000.01", formatter.FormatMoney(1000000.01m));
    }

    [Fact]
    public void FormatMoney_can_drop_grouping_entirely()
    {
        var formatter = new ValueFormatter(FormatSettings.Default with { GroupSeparator = string.Empty });

        Assert.Equal("€ 1000000,01", formatter.FormatMoney(1000000.01m));
    }

    [Fact]
    public void FormatDate_is_year_month_day()
    {
        Assert.Equal("2026-11-05", Default().FormatDate(new DateOnly(2026, 11, 5)));
    }

    [Fact]
    public void FormatDate_honours_a_different_pattern()
    {
        var formatter = new ValueFormatter(FormatSettings.Default with { DateFormat = "d-M-yyyy" });

        Assert.Equal("5-11-2026", formatter.FormatDate(new DateOnly(2026, 11, 5)));
    }

    [Fact]
    public void FormatAmountForEditing_leaves_out_the_currency_symbol()
    {
        Assert.Equal("1.234,50", Default().FormatAmountForEditing(1234.5m));
    }

    [Theory]
    [InlineData("12,50", 12.5)]
    [InlineData("1.000.000,01", 1000000.01)]
    [InlineData("1000000,01", 1000000.01)]
    [InlineData("€ 12,50", 12.5)]
    [InlineData("  12,50  ", 12.5)]
    [InlineData("-5,00", -5)]
    [InlineData("7", 7)]
    [InlineData("1.000", 1000)]
    public void TryParseAmount_reads_the_configured_format(string text, decimal expected)
    {
        Assert.True(Default().TryParseAmount(text, out var amount));
        Assert.Equal(expected, amount);
    }

    [Fact]
    public void TryParseAmount_handles_a_non_breaking_space_from_copy_paste()
    {
        Assert.True(Default().TryParseAmount("€ 1.234,50", out var amount));
        Assert.Equal(1234.5m, amount);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    [InlineData("abc")]
    [InlineData("12,5,0")]
    public void TryParseAmount_rejects_what_it_cannot_read(string? text)
    {
        Assert.False(Default().TryParseAmount(text, out var amount));
        Assert.Equal(0m, amount);
    }

    [Fact]
    public void TryParseAmount_round_trips_what_FormatAmountForEditing_produced()
    {
        var formatter = Default();
        var text = formatter.FormatAmountForEditing(1000000.01m);

        Assert.True(formatter.TryParseAmount(text, out var amount));
        Assert.Equal(1000000.01m, amount);
    }

    [Fact]
    public void Update_changes_the_format_of_later_calls()
    {
        var formatter = Default();
        Assert.Equal("€ 5,00", formatter.FormatMoney(5m));

        formatter.Update(FormatSettings.Default with { CurrencySymbol = "£", DecimalSeparator = "." });

        Assert.Equal("£ 5.00", formatter.FormatMoney(5m));
    }

    [Fact]
    public void FormatNumber_respects_the_requested_decimals()
    {
        Assert.Equal("12,3", Default().FormatNumber(12.34m, 1));
        Assert.Equal("12", Default().FormatNumber(12.34m, 0));
    }

    [Fact]
    public void FormatLongDate_writes_the_day_out_for_headings()
    {
        Assert.Equal("Wednesday 13 August 2025", Default().FormatLongDate(new DateOnly(2025, 8, 13)));
    }

    [Fact]
    public void FormatLongDate_ignores_the_numeric_date_setting()
    {
        var formatter = new ValueFormatter(FormatSettings.Default with { DateFormat = "M/d/yyyy" });

        Assert.Equal("Monday 9 November 2026", formatter.FormatLongDate(new DateOnly(2026, 11, 9)));
        Assert.Equal("November 2026", formatter.FormatMonth(new DateOnly(2026, 11, 9)));
    }

    [Theory]
    [InlineData("12.50", 12.5)]      // a dot for the decimals, although the comma is configured
    [InlineData("12.5", 12.5)]
    [InlineData("0.5", 0.5)]
    [InlineData(".5", 0.5)]
    [InlineData("0.250", 0.25)]
    [InlineData("1234.56", 1234.56)]
    [InlineData("1,234.56", 1234.56)] // typed the English way: the last mark is the decimal point
    [InlineData("1.234,56", 1234.56)]
    [InlineData("1.250", 1250)]      // exactly three digits after the configured thousands mark
    [InlineData("12.500", 12500)]
    [InlineData("1.000.000", 1000000)]
    [InlineData("+7,5", 7.5)]
    public void TryParseAmount_reads_the_decimal_point_people_actually_type(string text, decimal expected)
    {
        // "12.50" used to be read as twelve hundred and fifty, silently.
        Assert.True(Default().TryParseAmount(text, out var amount));
        Assert.Equal(expected, amount);
    }

    [Theory]
    [InlineData("12,50", 12.5)]
    [InlineData("1,250", 1250)]
    [InlineData("1,250.75", 1250.75)]
    [InlineData("1.5", 1.5)]
    [InlineData("1.250", 1.25)]
    public void TryParseAmount_is_as_forgiving_with_a_dot_as_the_decimal_separator(string text, decimal expected)
    {
        var formatter = new ValueFormatter(FormatSettings.Default with { DecimalSeparator = ".", GroupSeparator = "," });

        Assert.True(formatter.TryParseAmount(text, out var amount));
        Assert.Equal(expected, amount);
    }

    [Theory]
    [InlineData("1 234,50", 1234.5)]
    [InlineData("1.5", 1.5)]
    public void TryParseAmount_takes_a_space_as_grouping_when_that_is_configured(string text, decimal expected)
    {
        var formatter = new ValueFormatter(FormatSettings.Default with { GroupSeparator = " " });

        Assert.True(formatter.TryParseAmount(text, out var amount));
        Assert.Equal(expected, amount);
    }

    [Theory]
    [InlineData("1.2.3")]
    [InlineData("12.34.56,7")]
    [InlineData("1,2,3")]
    [InlineData("1.234,56,7")]
    [InlineData("12e3")]
    [InlineData("--5")]
    [InlineData("-")]
    public void TryParseAmount_still_rejects_what_is_not_an_amount(string text)
    {
        Assert.False(Default().TryParseAmount(text, out _));
    }

    [Theory]
    [InlineData("2.5", 2.5)]
    [InlineData("2,5", 2.5)]
    [InlineData("6.5 %", 6.5)]
    [InlineData("-3", -3)]
    [InlineData("10", 10)]
    public void TryParseNumber_reads_a_rate_with_either_decimal_point(string text, decimal expected)
    {
        // "2.5" typed as a rate used to become 25 %, through the money parser.
        Assert.True(Default().TryParseNumber(text, out var value));
        Assert.Equal(expected, value);
    }

    [Theory]
    [InlineData("1.000,5")]
    [InlineData("abc")]
    [InlineData("")]
    public void TryParseNumber_rejects_grouping_and_words(string text)
    {
        Assert.False(Default().TryParseNumber(text, out _));
    }

    [Fact]
    public void FormatMoney_never_prints_a_negative_zero()
    {
        Assert.Equal("€ 0,00", Default().FormatMoney(-0.004m));
        Assert.Equal("-€ 0,01", Default().FormatMoney(-0.005m));
    }

    [Fact]
    public void FormatMoney_rounds_a_half_away_from_zero_as_Core_does()
    {
        Assert.Equal("€ 2,13", Default().FormatMoney(2.125m));
        Assert.Equal("€ 2,14", Default().FormatMoney(2.135m));
        Assert.Equal("2,13", Default().FormatAmountForEditing(2.125m));
        Assert.Equal("12,5", Default().FormatNumber(12.45m, 1));
    }

    [Fact]
    public void FormatSignedMoney_puts_a_plus_on_a_gain_only()
    {
        Assert.Equal("+€ 5,00", Default().FormatSignedMoney(5m));
        Assert.Equal("-€ 5,00", Default().FormatSignedMoney(-5m));
        Assert.Equal("€ 0,00", Default().FormatSignedMoney(0m));
    }

    [Fact]
    public void FormatWholeMoney_leaves_the_cents_out()
    {
        Assert.Equal("€ 1.235", Default().FormatWholeMoney(1234.5m));
        Assert.Equal("-€ 5", Default().FormatWholeMoney(-4.5m));
        Assert.Equal("€ 0", Default().FormatWholeMoney(-0.4m));
    }

    [Theory]
    [InlineData(0.123, "12 %")]
    [InlineData(1.0, "100 %")]
    [InlineData(0.004, "<1 %")]
    [InlineData(0.0, "0 %")]
    public void FormatShare_is_the_same_whatever_culture_the_thread_has(double fraction, string expected)
    {
        var before = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            // The thread's culture follows the date format in the app, and "P0" follows the
            // culture: "12 %" in one, "12%" in another. A share must not depend on the date format.
            System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("en-US");
            Assert.Equal(expected, Default().FormatShare(fraction));
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = before;
        }
    }

    [Theory]
    [InlineData("2026-11-05", 2026, 11, 5)]
    [InlineData("2026-1-5", 2026, 1, 5)]
    [InlineData("2026/11/05", 2026, 11, 5)]
    [InlineData("11-9-2026", 2026, 9, 11)]   // day first, although ISO dates are configured
    [InlineData("31.12.2026", 2026, 12, 31)]
    [InlineData("12/31/2026", 2026, 12, 31)] // can only be month first
    public void TryParseDate_reads_more_than_the_configured_format(string text, int year, int month, int day)
    {
        // A date typed another way used to snap back to the old date without a word.
        Assert.True(Default().TryParseDate(text, out var date));
        Assert.Equal(new DateOnly(year, month, day), date);
    }

    [Fact]
    public void TryParseDate_follows_a_month_first_setting()
    {
        var american = new ValueFormatter(FormatSettings.Default with { DateFormat = "M/d/yyyy" });

        Assert.True(american.TryParseDate("11-9-2026", out var date));
        Assert.Equal(new DateOnly(2026, 11, 9), date);
    }

    [Theory]
    [InlineData("2026-13-45")]
    [InlineData("31-02-2026")]
    [InlineData("11-9")]
    [InlineData("tomorrow")]
    [InlineData("")]
    public void TryParseDate_rejects_what_is_not_a_date(string text)
    {
        Assert.False(Default().TryParseDate(text, out _));
    }

    [Theory]
    [InlineData(2026, 11, 9, 2026, 11, 15, "9 – 15 November 2026")]
    [InlineData(2026, 9, 29, 2026, 10, 5, "29 September – 5 October 2026")]
    [InlineData(2025, 12, 29, 2026, 1, 4, "29 December 2025 – 4 January 2026")]
    [InlineData(2026, 3, 1, 2026, 3, 1, "1 March 2026")]
    public void FormatDateRange_says_the_shared_month_and_year_once(int y1, int m1, int d1, int y2, int m2, int d2, string expected)
    {
        Assert.Equal(expected, Default().FormatDateRange(new DateOnly(y1, m1, d1), new DateOnly(y2, m2, d2)));
    }

    [Theory]
    [InlineData("en", "Friday 6 March 2026", "March 2026", "6 – 9 March 2026")]
    [InlineData("nl", "vrijdag 6 maart 2026", "maart 2026", "6 – 9 maart 2026")]
    [InlineData("de", "Freitag, 6. März 2026", "März 2026", "6. – 9. März 2026")]
    [InlineData("es", "viernes, 6 de marzo de 2026", "marzo de 2026", "6 – 9 de marzo de 2026")]
    [InlineData("pt-BR", "sexta-feira, 6 de março de 2026", "março de 2026", "6 – 9 de março de 2026")]
    [InlineData("ru", "пятница, 6 марта 2026", "март 2026", "6 – 9 марта 2026")]
    [InlineData("zh-Hans", "2026年3月6日 星期五", "2026年3月", "2026年3月6日 – 9日")]
    [InlineData("ja", "2026年3月6日 金曜日", "2026年3月", "2026年3月6日 – 9日")]
    [InlineData("ko", "2026년 3월 6일 금요일", "2026년 3월", "2026년 3월 6일 – 9일")]
    public void Dates_in_words_follow_the_way_the_language_writes_them(string language, string longDate, string month, string range)
    {
        var formatter = Default();
        formatter.SetLanguage(language);
        var from = new DateOnly(2026, 3, 6);

        Assert.Equal(longDate, formatter.FormatLongDate(from));
        Assert.Equal(month, formatter.FormatMonth(from), ignoreCase: true);
        Assert.Equal(range, formatter.FormatDateRange(from, new DateOnly(2026, 3, 9)));
    }
}
