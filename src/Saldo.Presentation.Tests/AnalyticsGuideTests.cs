using Saldo.Core.Enums;
using Saldo.Presentation.Tests.TestSupport;
using Saldo.Presentation.ViewModels;

namespace Saldo.Presentation.Tests;

/// <summary>
/// Analytics' guide points at the table and the charts, so it waits until the ledger has
/// something in it: on an empty one it would dim a blank page and explain nothing.
/// </summary>
public class AnalyticsGuideTests : ViewModelTest
{
    private AnalyticsViewModel Page() => new(Db.Analytics, Format, Clock);

    [Fact]
    public async Task OnAnEmptyLedger_ThereIsNothingToExplainYet()
    {
        var page = Page();
        await page.ActivateAsync();
        await page.Settled;

        Assert.False(page.HasGuideSubject);
    }

    [Fact]
    public async Task OnceTheLedgerHasAnEntry_TheGuideHasSomethingToPointAt()
    {
        var page = Page();
        await page.ActivateAsync();
        await page.Settled;
        Assert.False(page.HasGuideSubject);

        var food = await CategoryAsync("Food");
        await EntryAsync(food, 12m, date: Today);
        page = Page();
        await page.ActivateAsync();
        await page.Settled;

        Assert.True(page.HasGuideSubject);
    }

    [Fact]
    public void APageThatHasNotLoaded_DoesNotHoldTheGuideUp()
    {
        Assert.True(Page().Settled.IsCompleted);
    }
}
