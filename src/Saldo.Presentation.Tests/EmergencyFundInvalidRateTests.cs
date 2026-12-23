using Saldo.Core.Enums;
using Saldo.Presentation.Tests.TestSupport;
using Saldo.Presentation.ViewModels;

namespace Saldo.Presentation.Tests;

/// <summary>
/// W-M3: a savings rate outside 0–30 % is outlined and explained, and while it is, nothing beside
/// it goes on quoting the rate the box no longer shows.
/// </summary>
public class EmergencyFundInvalidRateTests : ViewModelTest
{
    /// <summary>€ 1.000 spent and € 1.100 earned a month for a year: € 1.200 saved, € 4.800 to go, € 100 a month left over.</summary>
    private async Task<EmergencyFundViewModel> PageAsync()
    {
        var food = await CategoryAsync("Food");
        var pay = await CategoryAsync("Salary");
        await EntryAsync(food, 1m, date: Today.AddMonths(-18));
        await EntryAsync(pay, 1m, EntryType.Income, Today.AddMonths(-18));
        for (var monthsAgo = 0; monthsAgo < 12; monthsAgo++)
        {
            var date = Today.AddMonths(-monthsAgo).AddDays(-5);
            await EntryAsync(food, 1000m, date: date);
            await EntryAsync(pay, 1100m, EntryType.Income, date);
        }

        var page = new EmergencyFundViewModel(Db.EmergencyFund, Db.StartingBalance, Db.BalanceChecks, Dialogs, Format, Clock);
        await page.ActivateAsync();
        return page;
    }

    [Fact]
    public async Task AnInvalidRate_IsNotQuoted_AndThePaceIsWorkedOutWithoutOne()
    {
        var page = await PageAsync();
        // A load sets a page's figures one after another, on a thread of its own, and a wait that
        // is over at the first of them lets the assertions read the rest before they are set
        // (the cause of the flake in EmergencyFundRulesTests). So each wait is for everything
        // asserted after it, not for the first thing to change.
        page.RateText = "2,5";
        await Until.TrueAsync(page, () => page.InterestText.StartsWith("At 2,5 %", StringComparison.Ordinal) && page.PaceNote.Contains("2,5 %"), "the rate applied");
        Assert.Contains("2,5 %", page.PaceNote);

        // Without a rate, € 4.800 at € 100 a month: four years.
        var withoutARate = $"At this pace, about {Format.FormatMonth(Today.AddMonths(48))}.";
        page.RateText = "45";
        await Until.TrueAsync(
            page,
            () => page.RateInvalid && page.RateError is not null && page.InterestText.Length == 0 && !page.PaceNote.Contains('%') && page.PaceText == withoutARate,
            "the rate outlined, and nothing quoting it");

        Assert.NotNull(page.RateError);
        Assert.Equal(string.Empty, page.InterestText);
        Assert.DoesNotContain("%", page.PaceNote);
        Assert.Equal(withoutARate, page.PaceText);
    }

    [Fact]
    public async Task AnInvalidRate_LeavesTheRememberedRateAlone_AndPuttingItRightBringsItBack()
    {
        var page = await PageAsync();
        page.RateText = "3";
        await Until.TrueAsync(page, () => page.InterestText.Length > 0, "the rate applied");
        await Task.Delay(TimeSpan.FromMilliseconds(1500));

        page.RateText = "-4";
        await Until.TrueAsync(page, () => page.RateInvalid, "the rate outlined");
        await Task.Delay(TimeSpan.FromMilliseconds(1500));
        Assert.Equal(3m, (await Db.EmergencyFund.GetSavingsRateAsync())?.Percent);

        page.RateText = "4";
        await Until.TrueAsync(page, () => page.InterestText.StartsWith("At 4 %", StringComparison.Ordinal) && page.PaceNote.Contains("4 %"), "the new rate applied");
        Assert.False(page.RateInvalid);
        Assert.Contains("4 %", page.PaceNote);
    }

    [Fact]
    public async Task MovingTheSlider_WhileTheRateIsInvalid_StillQuotesNoRate()
    {
        var page = await PageAsync();
        page.RateText = "99";
        await Until.TrueAsync(page, () => page.RateInvalid && page.RateError is not null, "the rate outlined");

        // The pace is cleared and worked out again, ending where it began (no rate was ever quoted):
        // only a quiet page says that is done.
        await Until.QuietAsync(page, TimeSpan.FromMilliseconds(150));

        page.Months = 12;

        Assert.Equal(string.Empty, page.InterestText);
        Assert.DoesNotContain("%", page.PaceNote);
    }
}
