using System.Globalization;
using Saldo.Core.Analytics;
using Saldo.Core.Dtos;
using Saldo.Core.Enums;
using Saldo.Core.Formatting;
using Saldo.Core.Services;
using Saldo.Core.Tests.TestSupport;

namespace Saldo.Core.Tests;

/// <summary>The first day of the week as a format setting, and the week columns it gives Analytics.</summary>
public class FirstDayOfWeekTests : IDisposable
{
    private readonly SqliteTestDatabase _db = new();
    private readonly FormatSettingsService _formats;

    public FirstDayOfWeekTests() => _formats = new FormatSettingsService(_db.Settings);

    public void Dispose()
    {
        _db.Dispose();
        GC.SuppressFinalize(this);
    }

    // ---- the setting ---------------------------------------------------------------------------

    [Fact]
    public void The_default_is_Monday()
    {
        Assert.Equal(DayOfWeek.Monday, FormatSettings.Default.FirstDayOfWeek);
    }

    [Fact]
    public async Task A_ledger_from_before_the_setting_keeps_Monday()
    {
        // What 0.4.0 stored: every part but the first day of the week.
        await _db.Settings.SetAsync(SettingKeys.CurrencySymbol, "$");
        await _db.Settings.SetAsync(SettingKeys.DateFormat, "M/d/yyyy");

        var loaded = await _formats.LoadStoredAsync();

        Assert.Equal(DayOfWeek.Monday, loaded?.FirstDayOfWeek);
        Assert.Equal(("$", "M/d/yyyy"), (loaded?.CurrencySymbol, loaded?.DateFormat));
    }

    [Theory]
    [InlineData(DayOfWeek.Sunday)]
    [InlineData(DayOfWeek.Saturday)]
    [InlineData(DayOfWeek.Friday)]
    [InlineData(DayOfWeek.Monday)]
    public async Task It_is_saved_with_the_other_formats_and_read_back(DayOfWeek day)
    {
        var settings = FormatSettings.Default with { FirstDayOfWeek = day };

        await _formats.SaveAsync(settings);

        Assert.Equal(day.ToString(), await _db.Settings.GetAsync(SettingKeys.FirstDayOfWeek));
        Assert.Equal(settings, await _formats.LoadAsync());
    }

    [Theory]
    [InlineData("Thursday")]
    [InlineData("Someday")]
    [InlineData("0")]
    [InlineData("7")]
    [InlineData("")]
    public async Task An_unusable_stored_day_falls_back_to_Monday_and_keeps_the_rest(string stored)
    {
        await _formats.SaveAsync(FormatSettings.Default with { CurrencySymbol = "$", FirstDayOfWeek = DayOfWeek.Sunday });
        await _db.Settings.SetAsync(SettingKeys.FirstDayOfWeek, stored);

        var loaded = await _formats.LoadAsync();

        Assert.Equal(DayOfWeek.Monday, loaded.FirstDayOfWeek);
        Assert.Equal("$", loaded.CurrencySymbol);
    }

    [Fact]
    public void A_stored_day_is_read_without_regard_to_case()
    {
        Assert.Equal(DayOfWeek.Sunday, FormatSettingsService.ParseFirstDay(" sunday "));
        Assert.Null(FormatSettingsService.ParseFirstDay(null));
    }

    [Theory]
    [InlineData(DayOfWeek.Tuesday)]
    [InlineData(DayOfWeek.Wednesday)]
    [InlineData(DayOfWeek.Thursday)]
    [InlineData((DayOfWeek)9)]
    public async Task A_day_no_region_starts_on_is_refused(DayOfWeek day)
    {
        var settings = FormatSettings.Default with { FirstDayOfWeek = day };

        Assert.Equal("Choose one of the listed first days of the week.", FormatSettingsService.Validate(settings));
        await Assert.ThrowsAsync<UserErrorException>(() => _formats.SaveAsync(settings));
        Assert.Null(await _formats.LoadStoredAsync());
    }

    [Theory]
    [InlineData("en-US", DayOfWeek.Sunday)]
    [InlineData("nl-NL", DayOfWeek.Monday)]
    [InlineData("en-GB", DayOfWeek.Monday)]
    [InlineData("id-ID", DayOfWeek.Sunday)]
    [InlineData("fa-IR", DayOfWeek.Saturday)]
    public void A_new_database_takes_it_from_the_region(string tag, DayOfWeek expected)
    {
        var settings = FormatSettings.FromCulture(CultureInfo.GetCultureInfo(tag));

        Assert.Equal(expected, settings.FirstDayOfWeek);
        Assert.Null(FormatSettingsService.Validate(settings));
    }

    [Fact]
    public void A_region_whose_own_first_day_was_changed_is_followed()
    {
        // Windows lets a user pick the first day apart from the region; the culture carries it.
        var culture = (CultureInfo)CultureInfo.GetCultureInfo("nl-NL").Clone();
        culture.DateTimeFormat.FirstDayOfWeek = DayOfWeek.Sunday;

        Assert.Equal(DayOfWeek.Sunday, FormatSettings.FromCulture(culture).FirstDayOfWeek);

        // A day Saldo does not offer keeps Monday.
        culture.DateTimeFormat.FirstDayOfWeek = DayOfWeek.Wednesday;
        Assert.Equal(DayOfWeek.Monday, FormatSettings.FromCulture(culture).FirstDayOfWeek);
    }

    // ---- the date formats, without their old carrier cultures -------------------------------------

    [Fact]
    public void The_date_formats_are_plain_patterns_still_read_as_before()
    {
        Assert.Equal(8, DateFormats.Supported.Count);
        Assert.Equal("yyyy-MM-dd", DateFormats.Supported[0]);
        Assert.True(DateFormats.IsSupported("M/d/yyyy"));
        Assert.False(DateFormats.IsSupported("yyyy/dd/MM"));
    }

    // ---- Analytics' weeks ----------------------------------------------------------------------

    private async Task AddAsync(string date, decimal amount, int categoryId) =>
        await _db.Entries.AddEntryAsync(new EntryDraft
        {
            Date = DateOnly.Parse(date, CultureInfo.InvariantCulture),
            Amount = amount,
            Type = EntryType.Expense,
            CategoryId = categoryId,
        });

    [Fact]
    public async Task From_Sunday_the_week_columns_start_on_Sunday_and_are_cut_at_the_year_ends()
    {
        var food = await _db.Categories.CreateCategoryAsync("Food");

        // 1 January 2025 is a Wednesday: week 1 runs from Sunday 29 December 2024 to Saturday 4 January.
        await AddAsync("2024-12-31", 500m, food.Id);
        await AddAsync("2025-01-02", 10m, food.Id);
        await AddAsync("2025-01-04", 1m, food.Id);
        await AddAsync("2025-01-05", 20m, food.Id);

        // Sunday 28 December 2025 starts the week with 1 January 2026 in it: that year's week 1.
        await AddAsync("2025-12-27", 30m, food.Id);
        await AddAsync("2025-12-28", 40m, food.Id);
        await AddAsync("2025-12-31", 2m, food.Id);
        await AddAsync("2026-01-01", 600m, food.Id);

        var pivot = await _db.Analytics.GetPivotAsync(2025, TimeGranularity.Week, DayOfWeek.Sunday);

        Assert.Equal(["W01", "W02", "W52", "2026 W01"], pivot.Columns.Select(c => c.Label));
        Assert.Equal([-11m, -20m, -30m, -42m], pivot.ColumnTotals);
        Assert.Equal(
            [
                (new DateOnly(2025, 1, 1), new DateOnly(2025, 1, 4)),
                (new DateOnly(2025, 1, 5), new DateOnly(2025, 1, 11)),
                (new DateOnly(2025, 12, 21), new DateOnly(2025, 12, 27)),
                (new DateOnly(2025, 12, 28), new DateOnly(2025, 12, 31)),
            ],
            pivot.Columns.Select(c => (c.From, c.To)));
    }

    [Fact]
    public async Task The_next_year_opens_with_the_rest_of_that_week_as_its_week_1()
    {
        var food = await _db.Categories.CreateCategoryAsync("Food");
        await AddAsync("2025-12-31", 2m, food.Id);
        await AddAsync("2026-01-01", 600m, food.Id);
        await AddAsync("2026-01-04", 7m, food.Id);

        var pivot = await _db.Analytics.GetPivotAsync(2026, TimeGranularity.Week, DayOfWeek.Sunday);

        Assert.Equal(["W01", "W02"], pivot.Columns.Select(c => c.Label));
        Assert.Equal((new DateOnly(2026, 1, 1), new DateOnly(2026, 1, 3)), (pivot.Columns[0].From, pivot.Columns[0].To));
        Assert.Equal([-600m, -7m], pivot.ColumnTotals);
    }

    [Fact]
    public async Task From_Saturday_a_Saturday_opens_a_new_column()
    {
        var food = await _db.Categories.CreateCategoryAsync("Food");
        await AddAsync("2025-11-21", 1m, food.Id); // Friday
        await AddAsync("2025-11-22", 2m, food.Id); // Saturday

        var saturday = await _db.Analytics.GetPivotAsync(2025, TimeGranularity.Week, DayOfWeek.Saturday);
        var monday = await _db.Analytics.GetPivotAsync(2025, TimeGranularity.Week);

        Assert.Equal(2, saturday.Columns.Count);
        Assert.Equal(new DateOnly(2025, 11, 22), saturday.Columns[1].From);
        Assert.Equal("W47", Assert.Single(monday.Columns).Label);
    }

    [Fact]
    public async Task Across_all_years_a_week_over_New_Year_is_one_column()
    {
        var food = await _db.Categories.CreateCategoryAsync("Food");
        await AddAsync("2025-12-31", 2m, food.Id);
        await AddAsync("2026-01-01", 600m, food.Id);

        var overview = await _db.Analytics.GetOverviewAsync(null, TimeGranularity.Week, DayOfWeek.Sunday);

        var column = Assert.Single(overview.Pivot.Columns);
        Assert.Equal((new DateOnly(2025, 12, 28), new DateOnly(2026, 1, 3)), (column.From, column.To));
        Assert.Equal(-602m, overview.Pivot.GrandTotal);
    }
}
