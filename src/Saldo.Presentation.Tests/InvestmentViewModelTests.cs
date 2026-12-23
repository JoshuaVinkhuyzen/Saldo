using Saldo.Presentation.Tests.TestSupport;
using Saldo.Presentation.ViewModels;

namespace Saldo.Presentation.Tests;

/// <summary>The three growth rates on the Investments page: conservative, expected, aggressive.</summary>
public class InvestmentViewModelTests : ViewModelTest
{
    private async Task<InvestmentViewModel> PageAsync()
    {
        // Investment and Pension exist before any screen loads; the app sees to that at startup.
        await Db.Categories.EnsureFixedCategoriesAsync();
        var page = new InvestmentViewModel(Db.Investments, Db.Categories, Db.Settings, Dialogs, Format, Clock);
        await page.ActivateAsync();
        return page;
    }

    [Fact]
    public async Task TheRatesANewLedgerStartsWith_AreInOrder_AndNotMarked()
    {
        var page = await PageAsync();

        Assert.Null(page.ErrorMessage);
        Assert.Null(page.ScenarioError);
        Assert.False(page.ConservativeInvalid);
        Assert.False(page.ExpectedInvalid);
        Assert.False(page.AggressiveInvalid);
    }

    [Fact]
    public async Task RatesOutOfOrder_AreAllMarked_AndSaidToBe()
    {
        var page = await PageAsync();

        // Each is a rate Saldo accepts by itself; together, conservative is now above expected.
        page.ConservativeRateText = "8";
        page.ExpectedRateText = "6";
        page.AggressiveRateText = "9";

        // The page follows what is typed after a short pause, not on every keystroke.
        await Until.TrueAsync(page, () => page.ScenarioError is not null, "a line saying what is wrong with the rates");

        Assert.Equal("Put the rates in order: conservative lowest, aggressive highest.", page.ScenarioError);
        Assert.True(page.ConservativeInvalid);
        Assert.True(page.ExpectedInvalid);
        Assert.True(page.AggressiveInvalid);

        // And nothing is projected from rates that cannot be used.
        Assert.Empty(page.Chart.Scenarios);
    }

    [Fact]
    public async Task PuttingTheRatesBackInOrder_ClearsTheMarks()
    {
        var page = await PageAsync();
        page.ConservativeRateText = "8";
        await Until.TrueAsync(page, () => page.ConservativeInvalid, "the conservative rate marked");

        page.ConservativeRateText = "2";
        await Until.TrueAsync(page, () => !page.ConservativeInvalid, "the conservative rate no longer marked");

        Assert.Null(page.ScenarioError);
        Assert.False(page.ExpectedInvalid);
        Assert.False(page.AggressiveInvalid);
    }
}
