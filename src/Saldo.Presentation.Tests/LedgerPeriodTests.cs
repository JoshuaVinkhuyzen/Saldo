using Saldo.Core.Enums;
using Saldo.Presentation.Tests.TestSupport;
using Saldo.Presentation.ViewModels;

namespace Saldo.Presentation.Tests;

/// <summary>
/// The Ledger's periods: the past Week, Month and Year (0.6.0; Day is gone), Lifetime and Custom,
/// what each one spans and how the heading names it, and the order the rows come in. "Today" is
/// Monday 15 June 2026.
/// </summary>
public class LedgerPeriodTests : ViewModelTest
{
    private LedgerViewModel Ledger() =>
        new(Db.Entries, Db.Categories, Db.Analytics, Db.StartingBalance, Db.BalanceChecks, Dialogs, Db.Settings, Format, Clock);

    private async Task<LedgerViewModel> ShownLedgerAsync()
    {
        var ledger = Ledger();
        await ledger.ActivateAsync();
        return ledger;
    }

    /// <summary>Waits out a reload the Ledger starts by itself when a period is picked.</summary>
    private static Task LoadedAsync(LedgerViewModel ledger, Func<bool> condition, string what) =>
        Until.TrueAsync(ledger, () => !ledger.IsLoading && condition(), what);

    /// <summary>One food entry on each of these days, for €1, €2, €3 …, so a total says which days were counted.</summary>
    private async Task EntriesOnAsync(params DateOnly[] days)
    {
        var food = await CategoryAsync("Food");
        for (var i = 0; i < days.Length; i++)
        {
            await EntryAsync(food, i + 1, date: days[i]);
        }
    }

    private static DateOnly Day(int month, int day, int year = 2026) => new(year, month, day);

    [Fact]
    public async Task TheLedger_OpensOnThePastMonth()
    {
        // The past month on 15 June is 16 May to 15 June: entries on either side are left out.
        await EntriesOnAsync(Day(5, 15), Day(5, 16), Day(6, 1), Today, Day(6, 16));

        var ledger = await ShownLedgerAsync();

        Assert.Equal(DateRangePreset.Month, ledger.Preset);
        Assert.Equal((Day(5, 16), Today), (ledger.FromDate, ledger.ToDate));
        Assert.Equal("Past month", ledger.PeriodLabel);
        Assert.Equal(Format.FormatDateRange(Day(5, 16), Today), ledger.PickerLabel);
        Assert.Equal(2m + 3m + 4m, ledger.TotalExpense);
        Assert.Equal(PeriodPickerMode.Day, ledger.PickerMode);
        Assert.True(ledger.ShowsAnchorPicker);
        Assert.False(ledger.ShowsCustomRange);
        Assert.False(ledger.ShowsRangeLine);
    }

    [Fact]
    public void ThereIsNoDay_AndThePeriodsAreWeekMonthYearLifetimeAndCustom()
    {
        Assert.Equal(
            [DateRangePreset.Week, DateRangePreset.Month, DateRangePreset.Year, DateRangePreset.Lifetime, DateRangePreset.Custom],
            Ledger().Presets);
    }

    [Fact]
    public async Task Week_IsThePastSevenDays()
    {
        // Seven days up to today, Monday 15 June: from Tuesday the 9th, whatever the first day of the week.
        await EntriesOnAsync(Day(6, 8), Day(6, 9), Today, Day(6, 16));
        var ledger = await ShownLedgerAsync();

        ledger.SelectPresetCommand.Execute(DateRangePreset.Week);

        await LoadedAsync(ledger, () => ledger.FromDate == Day(6, 9) && ledger.Entries.Count == 2, "the past week's two entries");
        Assert.Equal(Today, ledger.ToDate);
        Assert.Equal(2m + 3m, ledger.TotalExpense);
        Assert.Equal("Past week", ledger.PeriodLabel);
        Assert.Equal(Format.FormatDateRange(Day(6, 9), Today), ledger.PickerLabel);
        Assert.Equal(PeriodPickerMode.Day, ledger.PickerMode);
    }

    [Fact]
    public async Task Year_IsThePastTwelveMonths()
    {
        await EntriesOnAsync(Day(6, 15, 2025), Day(6, 16, 2025), Day(1, 1), Today, Day(6, 16));
        var ledger = await ShownLedgerAsync();

        ledger.SelectPresetCommand.Execute(DateRangePreset.Year);

        await LoadedAsync(ledger, () => ledger.Entries.Count == 3, "the past year's three entries");
        Assert.Equal((Day(6, 16, 2025), Today), (ledger.FromDate, ledger.ToDate));
        Assert.Equal("Past year", ledger.PeriodLabel);
        Assert.Equal(2m + 3m + 4m, ledger.TotalExpense);
    }

    [Theory]
    [InlineData(2026, 3, 31, 2026, 3, 1)]
    [InlineData(2024, 3, 31, 2024, 3, 1)]
    [InlineData(2026, 1, 15, 2025, 12, 16)]
    [InlineData(2026, 12, 6, 2026, 11, 7)]
    public void ThePastMonth_StartsTheDayAfterTheSameDayAMonthEarlier(int y, int m, int d, int fy, int fm, int fd)
    {
        Assert.Equal((new DateOnly(fy, fm, fd), new DateOnly(y, m, d)), LedgerViewModel.PastRange(DateRangePreset.Month, new DateOnly(y, m, d)));
    }

    [Fact]
    public async Task APeriodEndingOnAnotherDay_IsNamedByThatDay()
    {
        await EntriesOnAsync(Day(2, 21, 2025), Day(2, 22, 2025), Day(3, 20, 2025), Day(3, 21, 2025));
        var ledger = await ShownLedgerAsync();

        ledger.AnchorDate = Day(3, 20, 2025);

        await LoadedAsync(ledger, () => ledger.Entries.Count == 3, "the month up to 20 March 2025");
        Assert.Equal((Day(2, 21, 2025), Day(3, 20, 2025)), (ledger.FromDate, ledger.ToDate));
        Assert.Equal($"The month up to {Format.FormatLongDate(Day(3, 20, 2025))}", ledger.PeriodLabel);

        ledger.SelectPresetCommand.Execute(DateRangePreset.Year);
        ledger.AnchorDate = Day(3, 20, 2025);

        await LoadedAsync(ledger, () => ledger.FromDate == Day(3, 21, 2024), "the year up to 20 March 2025");
        Assert.Equal($"The year up to {Format.FormatLongDate(Day(3, 20, 2025))}", ledger.PeriodLabel);
    }

    [Fact]
    public async Task EveryPill_MeansThePeriodUpToToday_EvenWhenItIsAlreadySelected()
    {
        await EntriesOnAsync(Day(3, 10, 2025), Today);
        var ledger = await ShownLedgerAsync();
        ledger.AnchorDate = Day(3, 20, 2025);
        await LoadedAsync(ledger, () => ledger.ToDate == Day(3, 20, 2025), "the month up to 20 March 2025");

        ledger.SelectPresetCommand.Execute(DateRangePreset.Month);

        await LoadedAsync(ledger, () => ledger.ToDate == Today, "back on the past month");
        Assert.Equal(Today, ledger.AnchorDate);
        Assert.Equal("Past month", ledger.PeriodLabel);
        Assert.Equal(2m, ledger.TotalExpense);
    }

    [Fact]
    public async Task Lifetime_IsEverything_AndSaysItsSpanInWords()
    {
        await EntriesOnAsync(Day(3, 10, 2019), Today);
        var ledger = await ShownLedgerAsync();

        ledger.SelectPresetCommand.Execute(DateRangePreset.Lifetime);

        await LoadedAsync(ledger, () => ledger.Entries.Count == 2, "every entry");
        Assert.Equal("Everything", ledger.PeriodLabel);
        Assert.True(ledger.HasRange);
        Assert.True(ledger.ShowsRangeLine);
        Assert.False(ledger.ShowsAnchorPicker);
        Assert.Equal(
            $"All entries, from {Format.FormatMediumDate(Day(3, 10, 2019))} to {Format.FormatMediumDate(Today)}",
            ledger.RangeText);
        Assert.Equal(3m, ledger.TotalExpense);
    }

    [Fact]
    public async Task Lifetime_OfAnEmptyLedger_HasNoRangeToShow()
    {
        var ledger = await ShownLedgerAsync();

        ledger.SelectPresetCommand.Execute(DateRangePreset.Lifetime);

        await LoadedAsync(ledger, () => !ledger.HasRange, "no range");
        Assert.False(ledger.ShowsRangeLine);
        Assert.True(ledger.IsLedgerEmpty);
        Assert.False(ledger.HasEntries);
    }

    [Fact]
    public async Task Custom_StartsFromThePastMonth_AndFollowsFromAndTo()
    {
        await EntriesOnAsync(Day(5, 10), Day(6, 1), Today, Day(6, 20));
        var ledger = await ShownLedgerAsync();
        ledger.SelectPresetCommand.Execute(DateRangePreset.Custom);
        await LoadedAsync(ledger, () => ledger.PeriodLabel == "Custom range", "a custom range");

        // It keeps the period it came from, as the dates to start from.
        Assert.True(ledger.ShowsCustomRange);
        Assert.False(ledger.ShowsAnchorPicker);
        Assert.Equal((Day(5, 16), Today), (ledger.FromDate, ledger.ToDate));

        ledger.FromDate = Day(5, 1);
        await LoadedAsync(ledger, () => ledger.Entries.Count == 3, "from 1 May");
        ledger.ToDate = Day(6, 30);
        await LoadedAsync(ledger, () => ledger.Entries.Count == 4, "from 1 May to 30 June");

        Assert.Equal(1m + 2m + 3m + 4m, ledger.TotalExpense);
    }

    [Fact]
    public async Task ACustomRangeThatEndsBeforeItStarts_IsSaidToBe()
    {
        var ledger = await ShownLedgerAsync();
        ledger.SelectPresetCommand.Execute(DateRangePreset.Custom);
        await LoadedAsync(ledger, () => ledger.Preset == DateRangePreset.Custom, "a custom range");

        ledger.FromDate = Day(6, 20);
        ledger.ToDate = Day(6, 10);

        await LoadedAsync(ledger, () => ledger.ErrorMessage is not null, "a line saying what is wrong");
        Assert.Equal("The From date is after the To date.", ledger.ErrorMessage);
    }

    [Fact]
    public async Task AWeekLeftOpenOvernight_EndsOnTheNewDayOnceItReloads()
    {
        await EntriesOnAsync(Day(6, 8), Today, Today.AddDays(1));
        var ledger = await ShownLedgerAsync();
        ledger.SelectPresetCommand.Execute(DateRangePreset.Week);
        await LoadedAsync(ledger, () => ledger.FromDate == Day(6, 9) && ledger.Entries.Count == 1, "the past week");
        ledger.Deactivate();

        Clock.Today = Today.AddDays(1);
        await ledger.ActivateAsync();

        Assert.Equal((Day(6, 10), Clock.Today), (ledger.FromDate, ledger.ToDate));
        Assert.Equal(2m + 3m, ledger.TotalExpense);
    }

    [Fact]
    public async Task APeriodPickedOnPurpose_StaysWhenTheDayTurns()
    {
        await EntriesOnAsync(Day(3, 10, 2025));
        var ledger = await ShownLedgerAsync();
        ledger.AnchorDate = Day(3, 20, 2025);
        await LoadedAsync(ledger, () => ledger.Entries.Count == 1, "the month up to 20 March 2025");
        ledger.Deactivate();

        Clock.Today = Day(7, 1);
        await ledger.ActivateAsync();

        Assert.Equal((Day(2, 21, 2025), Day(3, 20, 2025)), (ledger.FromDate, ledger.ToDate));
        Assert.Equal(1m, ledger.TotalExpense);
    }

    // ---- the rows ------------------------------------------------------------------------------

    [Fact]
    public async Task Rows_AreNewestFirst_WithSignedAmounts_AndWhatEachColumnSortsBy()
    {
        var salary = await CategoryAsync("Salary");
        var food = await CategoryAsync("Food");
        var groceries = await SubcategoryAsync(food, "Groceries");
        await EntryAsync(salary, 2500m, EntryType.Income, Day(6, 1), description: "June");
        await EntryAsync(food, 12.50m, date: Day(6, 10), subcategory: groceries);

        var ledger = await ShownLedgerAsync();

        var rows = ledger.Entries;
        Assert.Equal([Day(6, 10), Day(6, 1)], rows.Select(r => r.Date));

        var expense = rows[0];
        Assert.Equal(-12.50m, expense.SignedAmount);
        Assert.Equal(Format.FormatSignedMoney(-12.50m), expense.AmountText);
        Assert.False(expense.IsIncome);
        Assert.Equal("Food", expense.CategoryName);
        Assert.Equal("Groceries", expense.SubcategoryName);
        Assert.True(expense.HasSubcategory);
        Assert.Equal(Format.FormatDate(Day(6, 10)), expense.DateText);
        Assert.Equal($"{Format.FormatDate(Day(6, 10))}, Food › Groceries, {Format.FormatSignedMoney(-12.50m)}", expense.Summary);
        Assert.Equal("No description", expense.DescriptionSpoken);

        var income = rows[1];
        Assert.Equal(2500m, income.SignedAmount);
        Assert.True(income.IsIncome);
        Assert.Equal("June", income.Description);
        Assert.Equal("No subcategory", income.SubcategorySpoken);
        Assert.Null(income.AmountNote);

        // Sorting by amount puts money in above money out.
        Assert.Equal([income, expense], rows.OrderByDescending(r => r.SignedAmount));
    }

    [Fact]
    public async Task OneOffsAndOpeningBalances_SayWhatTheyAre()
    {
        var food = await CategoryAsync("Food");
        var investment = await InvestmentCategoryAsync();
        await EntryAsync(food, 900m, date: Day(6, 2), oneOff: true);
        await EntryAsync(investment, 5000m, date: Day(6, 1), openingBalance: true);

        var ledger = await ShownLedgerAsync();

        var oneOff = ledger.Entries.Single(r => r.IsOneOff);
        Assert.Equal("One-off expense: left out of the emergency fund", oneOff.AmountNote);
        var opening = ledger.Entries.Single(r => r.IsOpeningBalance);
        Assert.Equal("Opening balance", opening.Description);
        Assert.Equal("An opening balance: money that was already there. It is not counted in the totals.", opening.AmountNote);
    }

    [Fact]
    public async Task AnEmptyPeriod_SaysSo_AndAnEmptyLedgerInvitesAFirstEntry()
    {
        var empty = await ShownLedgerAsync();
        Assert.True(empty.IsLedgerEmpty);

        await EntriesOnAsync(Day(1, 5));
        var ledger = await ShownLedgerAsync();

        Assert.False(ledger.IsLedgerEmpty);
        Assert.False(ledger.HasEntries);
        Assert.Equal("No entries in this period.", ledger.EmptyText);
    }
}
