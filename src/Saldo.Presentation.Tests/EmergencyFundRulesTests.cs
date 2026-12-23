using Saldo.Core.Enums;
using Saldo.Core.Services;
using Saldo.Presentation.Tests.TestSupport;
using Saldo.Presentation.ViewModels;

namespace Saldo.Presentation.Tests;

/// <summary>
/// The Emergency fund's rules as they stand before 0.3.0 sets the fund against what is saved:
/// what the average month counts, over how long, and how the page explains it.
/// </summary>
public class EmergencyFundRulesTests : ViewModelTest
{
    private EmergencyFundViewModel Page() => new(Db.EmergencyFund, Db.StartingBalance, Db.BalanceChecks, Dialogs, Format, Clock);

    private async Task<EmergencyFundViewModel> ShownPageAsync()
    {
        var page = Page();
        await page.ActivateAsync();
        return page;
    }

    private string Money(decimal amount) => Format.FormatMoney(amount);

    /// <summary>Waits for the 120 ms the page lets a choice settle before it recalculates.</summary>
    private static Task SettledAsync(EmergencyFundViewModel page, Func<bool> condition, string what) =>
        Until.TrueAsync(page, condition, what);

    // ---- the look-back -------------------------------------------------------------------------

    [Fact]
    public async Task TheAverage_LooksBackTwelveMonths_AndNoFurther()
    {
        var food = await CategoryAsync("Food");

        // A year and a day ago: just outside. A year ago to the day: the window's open end, also out.
        await EntryAsync(food, 5000m, date: Today.AddMonths(-12).AddDays(-1));
        await EntryAsync(food, 5000m, date: Today.AddMonths(-12));
        await EntryAsync(food, 1200m, date: Today.AddMonths(-12).AddDays(1));
        await EntryAsync(food, 1200m, date: Today);

        var page = await ShownPageAsync();

        Assert.False(page.IsShortHistory);
        Assert.Equal(Money(200m), page.MonthlyText);
        Assert.Equal(Money(1200m), page.TargetText);
        Assert.Equal(
            $"Worked out from what you spent in the last 12 months ({Format.FormatDateRange(Today.AddMonths(-12).AddDays(1), Today)}).",
            page.BasisText);
        Assert.Equal("on average, over the last 12 months", page.AverageNote);
    }

    [Fact]
    public async Task AShorterHistory_IsAveragedOverWhatThereIs_AndSaysSo()
    {
        // 91 days of history (from the day before the first entry): about three months.
        var food = await CategoryAsync("Food");
        var first = Today.AddDays(-90);
        await EntryAsync(food, 600m, date: first);
        await EntryAsync(food, 300m, date: Today);

        var page = await ShownPageAsync();

        Assert.True(page.IsShortHistory);
        var months = 91m / 30.4375m;
        Assert.Equal(Money(Saldo.Core.Money.Round(900m / months)), page.MonthlyText);
        Assert.Equal(
            $"Worked out from the 91 days of entries you have so far ({Format.FormatDateRange(first, Today)}). It gets steadier as your history grows.",
            page.BasisText);
        Assert.Equal("from 91 days of entries", page.AverageNote);

        // Month-long slices only as far back as the history reaches.
        Assert.Equal(3, page.Slices.Count);
    }

    [Fact]
    public async Task LessThanAMonthOfHistory_CountsAsOneMonth()
    {
        // A first week's rent is a month's bill, not a week's: dividing by a quarter of a month
        // would make the fund four times too large.
        var rent = await CategoryAsync("Rent");
        await EntryAsync(rent, 900m, date: Today.AddDays(-6));

        var page = await ShownPageAsync();

        Assert.True(page.IsShortHistory);
        Assert.Equal(Money(900m), page.MonthlyText);
        Assert.Equal(Money(5400m), page.TargetText);
        Assert.Single(page.Slices);
    }

    [Fact]
    public async Task EntriesDatedAhead_AreNotCountedUntilTheirDay()
    {
        var food = await CategoryAsync("Food");
        await EntryAsync(food, 1200m, date: Today.AddMonths(-13));
        await EntryAsync(food, 1200m, date: Today);
        await EntryAsync(food, 6000m, date: Today.AddDays(1));

        var page = await ShownPageAsync();

        Assert.Equal(Money(100m), page.MonthlyText);
    }

    [Fact]
    public async Task IncomeIsNotSpending()
    {
        var food = await CategoryAsync("Food");
        var salary = await CategoryAsync("Salary");
        await EntryAsync(food, 1200m, date: Today.AddMonths(-13));
        await EntryAsync(food, 1200m, date: Today);
        await EntryAsync(salary, 9999m, EntryType.Income, Today);

        var page = await ShownPageAsync();

        Assert.Equal(Money(100m), page.MonthlyText);
    }

    // ---- what is left out ----------------------------------------------------------------------

    /// <summary>
    /// Over the last year: € 2.400 of everyday spending in the month before last, a € 1.200
    /// one-off in the last month, € 3.600 put into
    /// Investment and Pension, and a € 50.000 opening balance; in a ledger older than a year.
    /// </summary>
    private async Task AYearWithEverythingAsync()
    {
        var food = await CategoryAsync("Food");
        var investment = await InvestmentCategoryAsync();
        var pension = (await Db.Categories.GetPortfolioCategoriesAsync(PortfolioCategory.Pension)).Single();
        await EntryAsync(food, 1m, date: Today.AddMonths(-20));
        await EntryAsync(food, 2400m, date: Today.AddDays(-40));
        await EntryAsync(food, 1200m, date: Today.AddDays(-5), oneOff: true);
        await EntryAsync(investment, 2400m, date: Today.AddMonths(-3));
        await EntryAsync(pension, 1200m, date: Today.AddMonths(-3));
        await EntryAsync(investment, 50000m, date: Today.AddMonths(-4), openingBalance: true);
    }

    [Fact]
    public async Task InvestmentPensionAndOpeningBalances_AreLeftOut_AndOneOffsByDefault()
    {
        await AYearWithEverythingAsync();

        var page = await ShownPageAsync();

        Assert.False(page.IncludeOneOffs);
        Assert.Equal(Money(200m), page.MonthlyText);
        Assert.Equal(Money(1200m), page.TargetText);
        Assert.Equal($"Enough for 6 months at {Money(200m)} a month.", page.TargetNote);
        Assert.Equal($"One-off purchases ({Money(1200m)}) are left out, as they are not everyday costs.", page.OneOffNote);
    }

    [Fact]
    public async Task OneOffs_AreCountedOnlyWhenTheSwitchIsOn()
    {
        await AYearWithEverythingAsync();
        var page = await ShownPageAsync();

        page.IncludeOneOffs = true;

        // A load sets its figures one after another, on a thread of its own, and a wait that is
        // over at the first of them lets the assertions read the others before they are set. So
        // the wait is for everything asserted, not for the first thing to change.
        var counted = $"One-off purchases ({Money(1200m)}) are counted, as if they could happen again.";
        await SettledAsync(
            page,
            () => page.MonthlyText == Money(300m) && page.TargetText == Money(1800m) && page.OneOffNote == counted,
            "the one-off counted");
        Assert.Equal(Money(1800m), page.TargetText);
        Assert.Equal(counted, page.OneOffNote);

        page.IncludeOneOffs = false;

        await SettledAsync(page, () => page.MonthlyText == Money(200m), "the one-off left out again");
    }

    [Fact]
    public async Task AYearWithoutOneOffs_SaysThatToo()
    {
        var food = await CategoryAsync("Food");
        await EntryAsync(food, 1200m, date: Today);

        var page = await ShownPageAsync();

        Assert.Equal("There were no one-off purchases in this period.", page.OneOffNote);
    }

    // ---- where the number comes from -----------------------------------------------------------

    [Fact]
    public async Task TheBreakdown_ShowsEachPart_AndWhetherItIsCounted()
    {
        await AYearWithEverythingAsync();

        var page = await ShownPageAsync();

        // The opening balance is not spending at all, so it is not even a part left out.
        Assert.Equal(
            [
                ("Everyday spending", Money(2400m), "counted", true),
                ("One-off purchases", Money(1200m), "left out", false),
                ("Investment & Pension", Money(3600m), "left out", false),
            ],
            page.Breakdown.Select(p => (p.Name, p.Amount, p.Status, p.IsCounted)));
        Assert.Equal([2400 / 7200.0, 1200 / 7200.0, 3600 / 7200.0], page.Breakdown.Select(p => Math.Round(p.Share, 9)), new Close());
        Assert.All(page.Breakdown, p => Assert.True(p.HasAmount));
    }

    [Fact]
    public async Task TheBreakdown_FollowsTheSwitch()
    {
        await AYearWithEverythingAsync();
        var page = await ShownPageAsync();

        page.IncludeOneOffs = true;

        await SettledAsync(page, () => page.Breakdown.Count == 3 && page.Breakdown[1] is { IsCounted: true, Status: "counted" }, "one-offs counted in the breakdown");
        Assert.Equal("counted", page.Breakdown[1].Status);
    }

    [Fact]
    public async Task NoSpending_MeansNoBreakdownBarsOrTopCategories()
    {
        var page = await ShownPageAsync();

        Assert.Null(page.ErrorMessage);
        Assert.False(page.HasSpending);
        Assert.False(page.IsShortHistory);
        Assert.Empty(page.Breakdown);
        Assert.Empty(page.TopCategories);
        Assert.Equal(Money(0m), page.TargetText);
    }

    // ---- month by month ------------------------------------------------------------------------

    [Fact]
    public async Task TheBars_AreMonthLongSlicesEndingToday_WithOneOffsOnTop()
    {
        await AYearWithEverythingAsync();

        var page = await ShownPageAsync();

        Assert.Equal(12, page.Slices.Count);

        // The tallest bar sets the scale, one-off included, so the switch never rescales it.
        var withOneOff = page.Slices[^1];
        Assert.True(withOneOff.HasOneOff);
        Assert.False(withOneOff.OneOffCounted);
        Assert.Equal(0.5, withOneOff.OneOff, 6);
        var everyday = page.Slices[^2];
        Assert.Equal(1.0, everyday.Ordinary, 6);
        Assert.False(everyday.HasOneOff);

        // Investment and Pension are not on the bars at all.
        Assert.Equal(0, page.Slices[^3].Ordinary);

        Assert.Equal(200 / 2400.0, page.AverageLine, 6);
        Assert.Equal($"Average {Money(200m)}", page.AverageLineLabel);
        Assert.Equal(Format.FormatMediumDate(Today.AddMonths(-12).AddDays(1)), page.FirstSliceLabel);
        Assert.Equal("Today", page.LastSliceLabel);
    }

    [Fact]
    public async Task ABarsTooltip_SaysWhatIsInIt()
    {
        await AYearWithEverythingAsync();

        var page = await ShownPageAsync();

        var range = Format.FormatDateRange(Today.AddMonths(-1).AddDays(1), Today);
        Assert.Equal($"{range}: {Money(0m)} everyday, {Money(1200m)} one-off (left out)", page.Slices[^1].ToolTip);
        var before = Format.FormatDateRange(Today.AddMonths(-2).AddDays(1), Today.AddMonths(-1));
        Assert.Equal($"{before}: {Money(2400m)}", page.Slices[^2].ToolTip);
    }

    [Fact]
    public async Task TheTopCategories_ArePerMonth_BiggestFirst_AtMostFive()
    {
        await EntryAsync(await CategoryAsync("Old"), 1m, date: Today.AddMonths(-20));
        for (var i = 1; i <= 6; i++)
        {
            var category = await CategoryAsync($"Category {i}");
            await EntryAsync(category, i * 120m, date: Today.AddDays(-i));
        }

        var page = await ShownPageAsync();

        Assert.Equal(["Category 6", "Category 5", "Category 4", "Category 3", "Category 2"], page.TopCategories.Select(c => c.Name));

        // € 720 over the year is € 60 a month, a 6/21 share of the € 2.520 counted.
        var top = page.TopCategories[0];
        Assert.Equal(Money(60m), top.Amount);
        Assert.Equal(6 / 21.0, top.Filled, 6);
        Assert.Equal(1 - 6 / 21.0, top.Rest, 6);
    }

    // ---- the choices ---------------------------------------------------------------------------

    [Fact]
    public async Task TheChoices_AreRemembered()
    {
        var food = await CategoryAsync("Food");
        await EntryAsync(food, 1200m, date: Today);
        var page = await ShownPageAsync();

        page.Months = 9;
        page.IncludeOneOffs = true;

        // Written down once the slider has been still for a moment.
        var service = Db.EmergencyFund;
        for (var waited = 0; waited < 50 && await service.GetConfiguredMonthsAsync() != 9; waited++)
        {
            await Task.Delay(100);
        }

        Assert.Equal(9, await service.GetConfiguredMonthsAsync());
        Assert.True(await service.GetIncludeOneOffsAsync());

        var next = await ShownPageAsync();
        Assert.Equal(9, next.Months);
        Assert.True(next.IncludeOneOffs);
        Assert.Equal("9 months", next.MonthsLabel);
    }

    [Fact]
    public async Task TheMonthsLabel_FollowsTheSlider_AtOnce()
    {
        var page = await ShownPageAsync();

        page.Months = 1;

        Assert.Equal("1 month", page.MonthsLabel);
        Assert.Equal(EmergencyFundService.MinimumMonths, page.MinimumMonthsValue);
        Assert.Equal(EmergencyFundService.MaximumMonths, page.MaximumMonthsValue);
    }

    private sealed class Close : IEqualityComparer<double>
    {
        public bool Equals(double x, double y) => Math.Abs(x - y) < 1e-6;

        public int GetHashCode(double obj) => 0;
    }
}
