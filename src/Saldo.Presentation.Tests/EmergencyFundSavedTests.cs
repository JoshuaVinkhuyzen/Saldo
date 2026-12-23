using CommunityToolkit.Mvvm.Messaging;
using Saldo.Core.Dtos;
using Saldo.Core.Enums;
using Saldo.Presentation.Messages;
using Saldo.Presentation.Tests.TestSupport;
using Saldo.Presentation.ViewModels;

namespace Saldo.Presentation.Tests;

/// <summary>
/// The Emergency fund page set against what is saved: the Ledger's running total, always shown as
/// a guess.
/// </summary>
public class EmergencyFundSavedTests : ViewModelTest
{
    /// <summary>€ 1.000 of groceries in each of the last twelve months, in a ledger older than that: a fund of € 6.000 for six months.</summary>
    private async Task<Saldo.Core.Entities.Category> AYearOfSpendingAsync()
    {
        var food = await CategoryAsync("Food");
        await EntryAsync(food, 1m, date: Today.AddMonths(-18));
        for (var monthsAgo = 0; monthsAgo < 12; monthsAgo++)
        {
            await EntryAsync(food, 1000m, date: Today.AddMonths(-monthsAgo).AddDays(-5));
        }

        return food;
    }

    private async Task IncomeAsync(decimal amount, DateOnly? date = null)
    {
        var salary = await CategoryAsync("Salary");
        await EntryAsync(salary, amount, EntryType.Income, date ?? Today.AddMonths(-17));
    }

    private async Task<EmergencyFundViewModel> PageAsync()
    {
        var page = new EmergencyFundViewModel(Db.EmergencyFund, Db.StartingBalance, Db.BalanceChecks, Dialogs, Format, Clock);
        await page.ActivateAsync();
        return page;
    }

    [Fact]
    public async Task PartWayThere_SaysTheMonthsCovered_AndWhatIsToGo_AsAGuess()
    {
        await AYearOfSpendingAsync();

        // 12.001 spent; 16.501 earned leaves 4.500 saved: four and a half of six months.
        await IncomeAsync(16_501m);

        var page = await PageAsync();

        Assert.Null(page.ErrorMessage);
        Assert.Equal(FundState.Short, page.SavedState);
        Assert.Equal(Format.FormatMoney(4500m), page.SavedText);
        Assert.Equal("About 4 of your 6 months covered, by Saldo's count.", page.SavedHeadline);
        Assert.Equal($"About {Format.FormatWholeMoney(1500m)} to go.", page.SavedDetail);
        Assert.Equal($"75 % of the fund ({Format.FormatMoney(6000m)})", page.SavedShareText);
        Assert.Contains("A guess", page.SavedNote);
        Assert.True(page.ShowsCoverage);

        // One part per month chosen, filled as far as the guess reaches.
        Assert.Equal([1, 1, 1, 1, 0.5, 0], page.Coverage.Select(m => m.Filled));
    }

    [Fact]
    public async Task MovingTheMonths_RedrawsTheCoverage_AgainstTheSameGuess()
    {
        await AYearOfSpendingAsync();
        await IncomeAsync(16_501m);
        var page = await PageAsync();

        page.Months = 3;
        // A load sets a page's figures one after another, on a thread of its own: wait for all that is asserted.
        await Until.TrueAsync(
            page,
            () => page.Coverage.Count == 3 && page.Coverage.All(m => m.Filled == 1) && page.SavedState == FundState.Reached
                && page.SavedText == Format.FormatMoney(4500m) && page.SavedHeadline == "Enough for your 3 months, by Saldo's count."
                && page.SavedDetail == $"About {Format.FormatWholeMoney(1500m)} more than the fund needs.",
            "three months of coverage");

        Assert.Equal(FundState.Reached, page.SavedState);
        Assert.Equal(Format.FormatMoney(4500m), page.SavedText);
        Assert.Equal("Enough for your 3 months, by Saldo's count.", page.SavedHeadline);
        Assert.Equal($"About {Format.FormatWholeMoney(1500m)} more than the fund needs.", page.SavedDetail);
        Assert.All(page.Coverage, m => Assert.Equal(1, m.Filled));
    }

    [Fact]
    public async Task LessThanAMonth_SaysSo_RatherThanAboutNone()
    {
        await AYearOfSpendingAsync();
        await IncomeAsync(12_401m);

        var page = await PageAsync();

        Assert.Equal("Not yet one month covered, by Saldo's count.", page.SavedHeadline);
    }

    [Fact]
    public async Task MoreOutThanIn_SaysSaldoCannotGuess_AndDrawsNoBar()
    {
        await AYearOfSpendingAsync();

        var page = await PageAsync();

        Assert.Equal(FundState.NothingSaved, page.SavedState);
        Assert.Equal(Format.FormatMoney(-12_001m), page.SavedText);
        Assert.Equal("Your Ledger shows more going out than coming in.", page.SavedHeadline);
        Assert.Contains("can't guess", page.SavedDetail);
        Assert.False(page.ShowsCoverage);
        Assert.Empty(page.Coverage);
        Assert.Equal(string.Empty, page.SavedShareText);
    }

    [Fact]
    public async Task AnEmptyLedger_HasNothingToGoOn_AndNoFigure()
    {
        var page = await PageAsync();

        Assert.Equal(FundState.NoEntries, page.SavedState);
        Assert.False(page.HasSavedFigure);
        Assert.Equal("Nothing to go on yet.", page.SavedHeadline);
        Assert.Equal(string.Empty, page.SavedNote);
        Assert.False(page.ShowsCoverage);
    }

    [Fact]
    public async Task ANewEntry_MovesTheGuess_WhileThePageIsShown()
    {
        await AYearOfSpendingAsync();
        await IncomeAsync(16_501m);
        var page = await PageAsync();

        var salary = await CategoryAsync("Bonus");
        await EntryAsync(salary, 1500m, EntryType.Income, Today);
        WeakReferenceMessenger.Default.Send(new DataChangedMessage(DataKind.Entries));

        await Until.TrueAsync(
            page,
            () => page.SavedText == Format.FormatMoney(6000m) && page.SavedState == FundState.Reached && page.SavedDetail.Length == 0,
            "the bonus counted as saved");
        Assert.Equal(FundState.Reached, page.SavedState);
        Assert.Equal(string.Empty, page.SavedDetail);
    }

    [Fact]
    public async Task InDutch_TheComparisonIsTranslated()
    {
        await AYearOfSpendingAsync();
        await IncomeAsync(16_501m);

        Localization.Loc.SetLanguage("nl");
        try
        {
            var page = await PageAsync();

            Assert.Equal("Ongeveer 4 van je 6 maanden gedekt, volgens Saldo.", page.SavedHeadline);
            Assert.StartsWith("Een schatting", page.SavedNote);
        }
        finally
        {
            Localization.Loc.SetLanguage("en");
        }
    }
}
