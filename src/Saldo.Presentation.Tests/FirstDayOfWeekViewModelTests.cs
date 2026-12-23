using Saldo.Core.Analytics;
using Saldo.Core.Diagnostics;
using Saldo.Core.Enums;
using Saldo.Core.Formatting;
using Saldo.Core.Services;
using Saldo.Presentation.Localization;
using Saldo.Presentation.Messages;
using Saldo.Presentation.Services;
using Saldo.Presentation.Tests.TestSupport;
using Saldo.Presentation.ViewModels;

namespace Saldo.Presentation.Tests;

/// <summary>
/// The first day of the week: chosen in Settings' formats draft, and followed by the Ledger's Week
/// and Analytics' week columns. "Today" is Monday 15 June 2026.
/// </summary>
public sealed class FirstDayOfWeekViewModelTests : ViewModelTest, IDisposable
{
    void IDisposable.Dispose()
    {
        Loc.SetLanguage("en");
        Dispose();
    }

    private static DateOnly Day(int month, int day, int year = 2026) => new(year, month, day);

    private void StartWeeksOn(DayOfWeek day) => Format.Update(Format.Settings with { FirstDayOfWeek = day });

    private async Task<LedgerViewModel> LedgerOnWeekAsync()
    {
        var ledger = new LedgerViewModel(Db.Entries, Db.Categories, Db.Analytics, Db.StartingBalance, Db.BalanceChecks, Dialogs, Db.Settings, Format, Clock);
        await ledger.ActivateAsync();
        ledger.SelectPresetCommand.Execute(DateRangePreset.Week);
        return ledger;
    }

    private static Task LoadedAsync(LedgerViewModel ledger, Func<bool> condition, string what) =>
        Until.TrueAsync(ledger, () => !ledger.IsLoading && condition(), what);

    private async Task<SettingsViewModel> SettingsAsync()
    {
        var page = new SettingsViewModel(
            new FormatSettingsService(Db.Settings), Format, Db.Settings, Db.Backups, Dialogs, Platform, Theme,
            Db.Paths, new StartupState(), NullLog.Instance, Clock, new CategoryManagementViewModel(Db.Categories));
        await page.ActivateAsync();
        return page;
    }

    // ---- the Ledger ----------------------------------------------------------------------------

    [Fact]
    public async Task TheLedgersPastWeek_IsSevenDaysUpToToday_WhateverTheFirstDay()
    {
        // Since 0.6.0 the Ledger's Week is the past seven days, not a calendar week: the first
        // day of the week no longer moves it.
        StartWeeksOn(DayOfWeek.Sunday);
        var food = await CategoryAsync("Food");
        await EntryAsync(food, 1m, date: Day(6, 8));
        await EntryAsync(food, 2m, date: Day(6, 9));
        await EntryAsync(food, 3m, date: Today);

        var ledger = await LedgerOnWeekAsync();

        await LoadedAsync(ledger, () => ledger.FromDate == Day(6, 9) && ledger.Entries.Count == 2, "9 to 15 June");
        Assert.Equal(Today, ledger.ToDate);
        Assert.Equal(2m + 3m, ledger.TotalExpense);
        Assert.Equal("Past week", ledger.PeriodLabel);

        StartWeeksOn(DayOfWeek.Saturday);
        Announce(DataKind.Formats);
        await LoadedAsync(ledger, () => !ledger.IsLoading, "a reload");
        Assert.Equal((Day(6, 9), Today), (ledger.FromDate, ledger.ToDate));
    }

    // ---- Analytics -------------------------------------------------------------------------------

    [Fact]
    public async Task FromSunday_AnalyticsWeekColumnsStartOnSunday_CutAtTheYearsEnds()
    {
        StartWeeksOn(DayOfWeek.Sunday);
        var food = await CategoryAsync("Food");

        // 1 January 2025 is a Wednesday: from Sunday its week 1 runs to Saturday 4 January, and
        // Sunday 28 December 2025 starts 2026's week 1.
        await EntryAsync(food, 10m, date: Day(1, 4, 2025));
        await EntryAsync(food, 20m, date: Day(1, 5, 2025));
        await EntryAsync(food, 30m, date: Day(12, 28, 2025));
        var page = new AnalyticsViewModel(Db.Analytics, Format, Clock);
        await page.ActivateAsync();
        page.Columns = TimeGranularity.Week;
        await Until.TrueAsync(page, () => !page.IsLoading && page.ColumnHeaders.Contains("W01"), "week columns");

        var drills = new List<DrillDownRequest>();
        page.DrillDownRequested += (_, request) => drills.Add(request);
        var row = page.Rows.Single(r => r.Name == "Food");
        for (var i = 0; i < 3; i++)
        {
            page.RequestDrillDown(row, i);
        }

        Assert.Equal(["W01", "W02", "2026 W01"], page.ColumnHeaders);
        Assert.Equal(
            [(Day(1, 1, 2025), Day(1, 4, 2025)), (Day(1, 5, 2025), Day(1, 11, 2025)), (Day(12, 28, 2025), Day(12, 31, 2025))],
            drills.Select(d => (d.From, d.To)));
    }

    // ---- Settings ------------------------------------------------------------------------------

    [Fact]
    public async Task Settings_OffersTheFourFirstDays_StartingFromTheOneInUse()
    {
        var page = await SettingsAsync();

        Assert.Equal(["Monday", "Sunday", "Saturday", "Friday"], page.FirstDayChoices.Select(c => c.Label));
        Assert.Equal(DayOfWeek.Monday, page.FirstDayOfWeek);
        Assert.Equal("This week: " + Format.FormatDateRange(Day(6, 15), Day(6, 21)), page.WeekPreview);
        Assert.False(page.CanSave);
    }

    [Fact]
    public async Task Settings_ADifferentFirstDayShowsInThePreview_AndOnlySaveAppliesIt()
    {
        var page = await SettingsAsync();
        var heard = new Announcements();

        page.FirstDayOfWeek = DayOfWeek.Sunday;

        Assert.Equal("This week: " + Format.FormatDateRange(Day(6, 14), Day(6, 20)), page.WeekPreview);
        Assert.True(page.CanSave);
        Assert.Equal(DayOfWeek.Monday, Format.Settings.FirstDayOfWeek);
        Assert.Empty(heard.Heard);

        await page.SaveCommand.ExecuteAsync(null);

        Assert.Equal(DayOfWeek.Sunday, Format.Settings.FirstDayOfWeek);
        Assert.Equal(DayOfWeek.Sunday, (await new FormatSettingsService(Db.Settings).LoadAsync()).FirstDayOfWeek);
        Assert.Equal([DataKind.Formats], heard.Heard);
        Assert.False(page.CanSave);
    }

    [Fact]
    public async Task Settings_ResetToDefaults_PutsMondayBackInTheDraft()
    {
        StartWeeksOn(DayOfWeek.Saturday);
        var page = await SettingsAsync();
        Assert.Equal(DayOfWeek.Saturday, page.FirstDayOfWeek);

        page.ResetToDefaultsCommand.Execute(null);

        Assert.Equal(DayOfWeek.Monday, page.FirstDayOfWeek);
        Assert.Equal(DayOfWeek.Saturday, Format.Settings.FirstDayOfWeek);
    }

    [Fact]
    public async Task Settings_InDutch_NamesTheDaysAndTheWeekInDutch()
    {
        var page = await SettingsAsync();

        Loc.SetLanguage("nl");
        page.FirstDayOfWeek = DayOfWeek.Sunday;

        Assert.Equal(["Maandag", "Zondag", "Zaterdag", "Vrijdag"], page.FirstDayChoices.Select(c => c.Label));
        Assert.Equal("Deze week: 14 – 20 juni 2026", page.WeekPreview);
    }
}
