using Saldo.Presentation.Tests.TestSupport;
using Saldo.Presentation.ViewModels;

namespace Saldo.Presentation.Tests;

/// <summary>The Emergency fund page: an average month, times the months of coverage.</summary>
public class EmergencyFundViewModelTests : ViewModelTest
{
    /// <summary>€ 1.200 of groceries in each of the last twelve months, in a ledger older than that.</summary>
    private async Task<EmergencyFundViewModel> PageAfterAYearOfSpendingAsync()
    {
        var food = await CategoryAsync("Food");
        await EntryAsync(food, 300m, date: Today.AddMonths(-18));
        for (var monthsAgo = 0; monthsAgo < 12; monthsAgo++)
        {
            await EntryAsync(food, 1200m, date: Today.AddMonths(-monthsAgo).AddDays(-5));
        }

        var page = new EmergencyFundViewModel(Db.EmergencyFund, Db.StartingBalance, Db.BalanceChecks, Dialogs, Format, Clock);
        await page.ActivateAsync();
        return page;
    }

    [Fact]
    public async Task TheFund_IsAnAverageMonth_TimesTheMonthsOfCoverage()
    {
        var page = await PageAfterAYearOfSpendingAsync();

        Assert.Null(page.ErrorMessage);
        Assert.Equal(6, page.Months);
        Assert.False(page.IsShortHistory);
        Assert.Equal(Format.FormatMoney(1200m), page.MonthlyText);
        Assert.Equal(Format.FormatMoney(7200m), page.TargetText);
    }

    [Fact]
    public async Task ChangingTheMonthsOfCoverage_MovesTheFund_AndLeavesTheAverageMonthAlone()
    {
        var page = await PageAfterAYearOfSpendingAsync();
        var perMonth = page.MonthlyText;
        var perWeek = page.WeeklyText;
        var basis = page.BasisText;

        // In 0.1.0 the slider also set how far back the average looked, so "per month" moved with it.
        page.Months = 12;
        await Until.TrueAsync(page, () => page.TargetText == Format.FormatMoney(14400m), "a fund of twelve average months");

        Assert.Equal(perMonth, page.MonthlyText);
        Assert.Equal(perWeek, page.WeeklyText);
        Assert.Equal(basis, page.BasisText);
    }
}
