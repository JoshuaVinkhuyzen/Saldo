using Saldo.Core;
using Saldo.Core.Dtos;
using Saldo.Core.Enums;
using Saldo.Presentation.Tests.TestSupport;
using Saldo.Presentation.ViewModels;

namespace Saldo.Presentation.Tests;

/// <summary>
/// The rate on savings on the Emergency fund page: what it earns in a year, and when the fund is
/// reached at this pace. For looking ahead only; it applies as it is typed, and is remembered.
/// </summary>
public class EmergencyFundRateTests : ViewModelTest
{
    /// <summary>
    /// € 1.000 of groceries and € 1.500 of salary in each of the last twelve months, in a ledger
    /// older than that: a fund of € 6.000 for six months, € 500 left over a month.
    /// </summary>
    private async Task AYearAsync(decimal salary = 1500m)
    {
        var food = await CategoryAsync("Food");
        var pay = await CategoryAsync("Salary");
        await EntryAsync(food, 1m, date: Today.AddMonths(-18));
        await EntryAsync(pay, 1m, EntryType.Income, Today.AddMonths(-18));
        for (var monthsAgo = 0; monthsAgo < 12; monthsAgo++)
        {
            var date = Today.AddMonths(-monthsAgo).AddDays(-5);
            await EntryAsync(food, 1000m, date: date);
            await EntryAsync(pay, salary, EntryType.Income, date);
        }
    }

    private async Task<EmergencyFundViewModel> PageAsync()
    {
        var page = new EmergencyFundViewModel(Db.EmergencyFund, Db.StartingBalance, Db.BalanceChecks, Dialogs, Format, Clock);
        await page.ActivateAsync();
        return page;
    }

    [Fact]
    public async Task WithoutARate_AndTheFundReached_ThereIsNoPaceToShow()
    {
        await AYearAsync();

        var page = await PageAsync();

        // Twelve months of 500 left over: the 6.000 the fund needs, already there.
        Assert.Equal(FundState.Reached, page.SavedState);
        Assert.Equal(string.Empty, page.PaceText);
        Assert.Equal(string.Empty, page.InterestText);
        Assert.Equal(string.Empty, page.RateText);
        Assert.True(page.ShowsRate);
    }

    [Fact]
    public async Task ShortOfTheTarget_SaysWhenItIsReached_AsAnEstimate()
    {
        await AYearAsync();
        var spend = await CategoryAsync("Holiday");
        await EntryAsync(spend, 3000m, date: Today.AddYears(-1).AddDays(-20));

        var page = await PageAsync();

        // 3.000 saved, 3.000 to go at 500 a month: six months.
        Assert.Equal(FundState.Short, page.SavedState);
        Assert.Equal($"At this pace, about {Format.FormatMonth(Today.AddMonths(6))}.", page.PaceText);
        Assert.StartsWith("An estimate", page.PaceNote);
        Assert.Contains(Format.FormatWholeMoney(500m), page.PaceNote);
    }

    [Fact]
    public async Task TypingARate_ShowsWhatItEarns_AndBringsTheDateForward_AndIsRemembered()
    {
        // 100 left over a month: 1.200 saved, 4.800 to go, four years at this pace without a rate.
        await AYearAsync(salary: 1100m);
        var page = await PageAsync();
        Assert.Equal($"At this pace, about {Format.FormatMonth(Today.AddMonths(48))}.", page.PaceText);

        // A load sets a page's figures one after another, on a thread of its own: wait for all that is asserted.
        var withoutARate = $"At this pace, about {Format.FormatMonth(Today.AddMonths(48))}.";
        page.RateText = "30";
        await Until.TrueAsync(
            page,
            () => page.InterestText.Length > 0 && page.PaceText.Length > 0 && page.PaceText != withoutARate && page.PaceNote.Contains("30 % a year"),
            "the rate to apply");

        Assert.Equal($"At 30 % this earns about {Format.FormatWholeMoney(360m)} a year.", page.InterestText);
        Assert.NotEqual($"At this pace, about {Format.FormatMonth(Today.AddMonths(48))}.", page.PaceText);
        Assert.Contains("30 % a year", page.PaceNote);

        await RememberedAsync(rate => rate == new YearlyRate(30m));
    }

    /// <summary>Waits for the rate to be written down: that happens once it has settled.</summary>
    private async Task RememberedAsync(Func<YearlyRate?, bool> condition)
    {
        for (var attempt = 0; attempt < 100; attempt++)
        {
            if (condition(await Db.EmergencyFund.GetSavingsRateAsync()))
            {
                return;
            }

            await Task.Delay(50);
        }

        Assert.Fail("The rate was not remembered.");
    }

    [Fact]
    public async Task ARateIsReadLeniently()
    {
        await AYearAsync();
        var page = await PageAsync();

        page.RateText = "2.5";
        await Until.TrueAsync(page, () => page.InterestText.Length > 0, "the rate to apply");

        Assert.StartsWith("At 2,5 %", page.InterestText);
    }

    [Fact]
    public async Task ARateOutOfBounds_IsOutlined_AndNotUsed()
    {
        await AYearAsync();
        var page = await PageAsync();

        page.RateText = "45";
        await Until.TrueAsync(page, () => page.RateInvalid && page.RateError is not null && page.InterestText.Length == 0, "the rate to be checked");

        Assert.Equal("Enter the rate as a percentage between 0 and 30.", page.RateError);
        Assert.Equal(string.Empty, page.InterestText);
        Assert.Null(await Db.EmergencyFund.GetSavingsRateAsync());
    }

    [Fact]
    public async Task ARemembered_Rate_IsShownOnTheNextVisit_AndClearingItForgetsIt()
    {
        await AYearAsync();
        await Db.EmergencyFund.SaveSavingsRateAsync(2.25m);

        var page = await PageAsync();
        Assert.Equal("2,25", page.RateText);
        Assert.StartsWith("At 2,25 %", page.InterestText);

        page.RateText = string.Empty;
        await Until.TrueAsync(page, () => page.InterestText.Length == 0, "the rate to clear");
        await RememberedAsync(rate => rate is null);
    }

    [Fact]
    public async Task NothingLeftOver_SaysPlainlyItIsNotReached()
    {
        // Earning exactly what is spent: nothing left over, and 1 saved from long ago.
        await AYearAsync(salary: 1000m);
        await Db.StartingBalance.SetAsync(1000m, Today.AddYears(-3));

        var page = await PageAsync();

        Assert.Equal(FundState.Short, page.SavedState);
        Assert.Equal("At this pace it isn't reached: nothing is left over in an average month.", page.PaceText);

        // A small rate does not get there in 50 years either; the words say the interest alone won't.
        page.RateText = "0";
        await Until.TrueAsync(
            page,
            () => page.InterestText.Length > 0 && page.PaceText.EndsWith("and the interest alone won't get there.", StringComparison.Ordinal),
            "the rate to apply");
        Assert.Equal("At this pace it isn't reached: nothing is left over in an average month, and the interest alone won't get there.", page.PaceText);
    }

    [Fact]
    public async Task MoreGoingOut_IsSaidAsSuch_NotAsANegativeLeftOver()
    {
        // Nothing earned: 1.000 a month going out, from 15.000 there at the start.
        var food = await CategoryAsync("Food");
        await EntryAsync(food, 1m, date: Today.AddMonths(-18));
        for (var monthsAgo = 0; monthsAgo < 12; monthsAgo++)
        {
            await EntryAsync(food, 1000m, date: Today.AddMonths(-monthsAgo).AddDays(-5));
        }

        await Db.StartingBalance.SetAsync(15_000m, Today.AddYears(-2));

        var page = await PageAsync();

        Assert.Equal(FundState.Short, page.SavedState);
        Assert.Equal($"An estimate: in an average month, about {Format.FormatWholeMoney(1000m)} more went out than came in.", page.PaceNote);
        Assert.Equal("At this pace it isn't reached: nothing is left over in an average month.", page.PaceText);
    }

    [Fact]
    public async Task TheFundReached_SaysNothingAboutWhen_ButStillWhatTheRateEarns()
    {
        await AYearAsync();
        await Db.EmergencyFund.SaveSavingsRateAsync(2m);

        var page = await PageAsync();

        Assert.Equal(FundState.Reached, page.SavedState);
        Assert.Equal(string.Empty, page.PaceText);
        Assert.Equal(string.Empty, page.PaceNote);
        Assert.Equal($"At 2 % this earns about {Format.FormatWholeMoney(120m)} a year.", page.InterestText);
    }

    [Fact]
    public async Task AnEmptyLedger_HasNoRateField()
    {
        var page = await PageAsync();

        Assert.False(page.ShowsRate);
        Assert.Equal(string.Empty, page.PaceText);
    }
}
