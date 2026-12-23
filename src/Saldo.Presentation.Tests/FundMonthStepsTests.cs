using Saldo.Core.Enums;
using Saldo.Presentation.Tests.TestSupport;
using Saldo.Presentation.ViewModels;

namespace Saldo.Presentation.Tests;

/// <summary>
/// On a phone the fund's slider has − and + beside it, a month at a time (A-L8, 0.4.0): a month
/// of track is only a few pixels there. They move the months as the slider does, and stop at
/// either end.
/// </summary>
public class FundMonthStepsTests : ViewModelTest
{
    private async Task<EmergencyFundViewModel> PageAsync()
    {
        var food = await CategoryAsync("Food");
        for (var monthsAgo = 0; monthsAgo < 12; monthsAgo++)
        {
            await EntryAsync(food, 1000m, EntryType.Expense, Today.AddMonths(-monthsAgo).AddDays(-5));
        }

        var page = new EmergencyFundViewModel(Db.EmergencyFund, Db.StartingBalance, Db.BalanceChecks, Dialogs, Format, Clock);
        await page.ActivateAsync();
        return page;
    }

    [Fact]
    public async Task PlusAndMinus_MoveOneMonth_AndTheTargetWithThem()
    {
        var page = await PageAsync();

        // What the slider shows at 7 and at 5 months: the buttons must land on the same.
        page.Months = 7;
        var seven = page.TargetText;
        page.Months = 5;
        var five = page.TargetText;
        page.Months = 6;

        page.MoreMonthsCommand.Execute(null);
        Assert.Equal(7, page.Months);
        Assert.Equal(seven, page.TargetText);

        page.FewerMonthsCommand.Execute(null);
        page.FewerMonthsCommand.Execute(null);
        Assert.Equal(5, page.Months);
        Assert.Equal(five, page.TargetText);
        Assert.NotEqual(seven, five);
    }

    [Fact]
    public async Task PlusAndMinus_StopAtEitherEnd()
    {
        var page = await PageAsync();

        page.Months = EmergencyFundViewModel.MinimumMonths;
        Assert.False(page.FewerMonthsCommand.CanExecute(null));
        Assert.True(page.MoreMonthsCommand.CanExecute(null));

        page.Months = EmergencyFundViewModel.MaximumMonths;
        Assert.True(page.FewerMonthsCommand.CanExecute(null));
        Assert.False(page.MoreMonthsCommand.CanExecute(null));
        page.MoreMonthsCommand.Execute(null);
        Assert.Equal(EmergencyFundViewModel.MaximumMonths, page.Months);
    }
}
