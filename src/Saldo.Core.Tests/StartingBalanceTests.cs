using Saldo.Core.Analytics;
using Saldo.Core.Dtos;
using Saldo.Core.Enums;
using Saldo.Core.Services;
using Saldo.Core.Tests.TestSupport;

namespace Saldo.Core.Tests;

/// <summary>
/// The ledger's starting balance: what the user had saved when they started. Neither income nor
/// expense, it is in the running total (and so in the emergency fund's guess) and in nothing else.
/// </summary>
public class StartingBalanceTests : IDisposable
{
    private static readonly DateOnly Today = new(2026, 7, 19);

    private readonly SqliteTestDatabase _db = new();
    private readonly StartingBalanceService _sut;

    public StartingBalanceTests()
    {
        _db.Clock.Today = Today;
        _sut = new StartingBalanceService(_db.ContextFactory, _db.Clock);
    }

    public void Dispose()
    {
        _db.Dispose();
        GC.SuppressFinalize(this);
    }

    private async Task<int> CategoryAsync(string name) => (await _db.Categories.CreateCategoryAsync(name)).Id;

    private Task<Entities.Entry> Add(int categoryId, DateOnly date, decimal amount, EntryType type, bool openingBalance = false) =>
        _db.Entries.AddEntryAsync(new EntryDraft { Date = date, Amount = amount, Type = type, CategoryId = categoryId, IsOpeningBalance = openingBalance });

    /// <summary>€ 3.000 earned and € 1.000 spent every month of 2026 so far, from January.</summary>
    private async Task AYearSoFarAsync()
    {
        var salary = await CategoryAsync("Salary");
        var home = await CategoryAsync("Home");
        for (var month = 1; month <= 7; month++)
        {
            await Add(salary, new DateOnly(2026, month, 1), 3000m, EntryType.Income);
            await Add(home, new DateOnly(2026, month, 2), 1000m, EntryType.Expense);
        }
    }

    // ---- storing it ---------------------------------------------------------------------------

    [Fact]
    public async Task ANewLedger_HasNone()
    {
        Assert.Null(await _sut.GetAsync());
        Assert.False(await _sut.RemoveAsync());
    }

    [Fact]
    public async Task ItIsStored_WithAnIdentityForSync()
    {
        await _sut.SetAsync(4000m, new DateOnly(2025, 12, 31));

        var stored = await _sut.GetAsync();
        Assert.NotNull(stored);
        Assert.Equal(4000m, stored.Amount);
        Assert.Equal(new DateOnly(2025, 12, 31), stored.Date);
        Assert.NotEqual(Guid.Empty, stored.Uid);
        Assert.NotEqual(default, stored.ModifiedUtc);
    }

    [Fact]
    public async Task ThereIsOnlyEverOne_ChangingItChangesThatOne()
    {
        var first = await _sut.SetAsync(4000m, new DateOnly(2025, 12, 31));
        _db.Clock.UtcNow = _db.Clock.UtcNow.AddMinutes(5);

        await _sut.SetAsync(4500.555m, new DateOnly(2025, 6, 1));

        var stored = await _sut.GetAsync();
        Assert.NotNull(stored);
        Assert.Equal(first.Uid, stored.Uid);
        Assert.Equal(4500.56m, stored.Amount);
        Assert.Equal(new DateOnly(2025, 6, 1), stored.Date);
        Assert.True(stored.ModifiedUtc > first.ModifiedUtc);

        await using var context = await _db.ContextFactory.CreateDbContextAsync();
        Assert.Equal(1, context.StartingBalances.Count());
    }

    [Fact]
    public async Task RemovingIt_LeavesANoteForSync()
    {
        var balance = await _sut.SetAsync(4000m, new DateOnly(2025, 12, 31));

        Assert.True(await _sut.RemoveAsync());

        Assert.Null(await _sut.GetAsync());
        await using var context = await _db.ContextFactory.CreateDbContextAsync();
        Assert.Contains(context.DeletedRecords, d => d.Uid == balance.Uid && d.Kind == "StartingBalances");
    }

    [Fact]
    public async Task Zero_IsAStartingBalance_ButBelowZeroAndTooMuchAreNot()
    {
        await _sut.SetAsync(0m, Today);
        Assert.Equal(0m, (await _sut.GetAsync())!.Amount);

        await Assert.ThrowsAsync<UserErrorException>(() => _sut.SetAsync(-1m, Today));
        await Assert.ThrowsAsync<UserErrorException>(() => _sut.SetAsync(Money.Largest + 1m, Today));
        Assert.Equal(0m, (await _sut.GetAsync())!.Amount);
    }

    [Fact]
    public async Task ItsDate_CannotLieAheadOfToday_OrBefore1900()
    {
        await Assert.ThrowsAsync<UserErrorException>(() => _sut.SetAsync(100m, Today.AddDays(1)));
        await Assert.ThrowsAsync<UserErrorException>(() => _sut.SetAsync(100m, new DateOnly(1899, 12, 31)));

        await _sut.SetAsync(100m, Today);
        Assert.Equal(Today, (await _sut.GetAsync())!.Date);
    }

    [Fact]
    public async Task TheDateOffered_IsTheDayBeforeTheFirstEntry_OrTodayForAnEmptyLedger()
    {
        Assert.Equal(Today, await _sut.SuggestDateAsync());

        var salary = await CategoryAsync("Salary");
        await Add(salary, new DateOnly(2026, 3, 1), 100m, EntryType.Income);
        await Add(salary, new DateOnly(2026, 2, 1), 100m, EntryType.Income);

        Assert.Equal(new DateOnly(2026, 1, 31), await _sut.SuggestDateAsync());
    }

    [Fact]
    public async Task TheDateOffered_IsNeverAfterToday_WhenEveryEntryIsDatedAhead()
    {
        var salary = await CategoryAsync("Salary");
        await Add(salary, Today.AddDays(10), 100m, EntryType.Income);

        Assert.Equal(Today, await _sut.SuggestDateAsync());
    }

    // ---- the running total --------------------------------------------------------------------

    [Fact]
    public async Task TheRunningTotal_StartsFromIt_OnItsDate()
    {
        await AYearSoFarAsync();
        await _sut.SetAsync(4000m, new DateOnly(2025, 12, 31));

        var series = await _db.Analytics.GetCumulativeAsync();

        Assert.Equal(new CumulativePoint(new DateOnly(2025, 12, 31), 4000m), series.Points[0]);
        Assert.Equal(new CumulativePoint(new DateOnly(2026, 1, 1), 7000m), series.Points[1]);
        Assert.Equal(4000m + 7 * 2000m, series.Closing);
    }

    [Fact]
    public async Task EntriesBeforeIt_StillCount_AndItJoinsOnItsDate()
    {
        await AYearSoFarAsync();
        await _sut.SetAsync(500m, new DateOnly(2026, 3, 15));

        var series = await _db.Analytics.GetCumulativeAsync();

        // January and February as before: 2.000 a month.
        Assert.Equal(4000m, series.Points.Single(p => p.Date == new DateOnly(2026, 2, 2)).Running);
        Assert.Equal(6500m, series.Points.Single(p => p.Date == new DateOnly(2026, 3, 15)).Running);
        Assert.Equal(7 * 2000m + 500m, series.Closing);
    }

    [Fact]
    public async Task OnTheSameDayAsEntries_ItCountsThatDay()
    {
        await AYearSoFarAsync();
        await _sut.SetAsync(500m, new DateOnly(2026, 1, 1));

        var series = await _db.Analytics.GetCumulativeAsync();

        Assert.Equal(new CumulativePoint(new DateOnly(2026, 1, 1), 3500m), series.Points[0]);
    }

    [Fact]
    public async Task ACroppedWindow_CarriesItIn()
    {
        await AYearSoFarAsync();
        await _sut.SetAsync(4000m, new DateOnly(2025, 12, 31));

        var june = (await _db.Analytics.GetCumulativeAsync()).Crop(new DateOnly(2026, 6, 1), new DateOnly(2026, 6, 30));

        Assert.Equal(4000m + 5 * 2000m, june.Opening);
    }

    [Fact]
    public async Task AnEmptyLedger_WithAStartingBalance_HasALineOfOnePoint()
    {
        await _sut.SetAsync(4000m, Today);

        var series = await _db.Analytics.GetCumulativeAsync();

        Assert.Equal([new CumulativePoint(Today, 4000m)], series.Points);
    }

    [Fact]
    public async Task ChangingAndRemovingIt_MovesTheRunningTotal()
    {
        await AYearSoFarAsync();
        await _sut.SetAsync(4000m, new DateOnly(2025, 12, 31));
        await _sut.SetAsync(1000m, new DateOnly(2025, 12, 31));
        Assert.Equal(1000m + 7 * 2000m, (await _db.Analytics.GetCumulativeAsync()).Closing);

        await _sut.RemoveAsync();
        Assert.Equal(7 * 2000m, (await _db.Analytics.GetCumulativeAsync()).Closing);
        Assert.Equal(new DateOnly(2026, 1, 1), (await _db.Analytics.GetCumulativeAsync()).Points[0].Date);
    }

    // ---- the guess at what is saved -----------------------------------------------------------

    [Fact]
    public async Task TheGuess_AddsIt_AndSaysSo()
    {
        await AYearSoFarAsync();
        await _sut.SetAsync(4000m, new DateOnly(2025, 12, 31));

        var saved = await _db.EmergencyFund.EstimateSavedAsync();

        Assert.Equal(7 * 2000m, saved.FromEntries);
        Assert.Equal(4000m, saved.StartingAmount);
        Assert.Equal(new DateOnly(2025, 12, 31), saved.StartingDate);
        Assert.Equal(4000m + 7 * 2000m, saved.Amount);
        Assert.Equal(new DateOnly(2026, 1, 1), saved.Since);
    }

    [Fact]
    public async Task TheGuess_ForAnEmptyLedger_IsTheStartingBalance()
    {
        await _sut.SetAsync(4000m, Today);

        var saved = await _db.EmergencyFund.EstimateSavedAsync();
        var fund = await _db.EmergencyFund.CalculateTargetAsync(6);

        Assert.Equal(4000m, saved.Amount);
        Assert.False(saved.HasEntries);
        Assert.True(saved.HasAnything);

        // Something is saved, but there is no spending yet to set it against.
        Assert.Equal(FundState.NoSpending, FundStanding.Of(fund, saved).State);
    }

    [Fact]
    public async Task ItTurnsNothingSaved_IntoSomethingSaved()
    {
        var home = await CategoryAsync("Home");
        await Add(home, Today.AddMonths(-2), 1000m, EntryType.Expense);
        var fund = await _db.EmergencyFund.CalculateTargetAsync(6);
        Assert.Equal(FundState.NothingSaved, FundStanding.Of(fund, await _db.EmergencyFund.EstimateSavedAsync()).State);

        await _sut.SetAsync(2500m, Today.AddMonths(-3));

        var standing = FundStanding.Of(fund, await _db.EmergencyFund.EstimateSavedAsync());
        Assert.Equal(FundState.Short, standing.State);
        Assert.Equal(1500m, standing.Saved);
    }

    [Fact]
    public async Task EntriesDatedAhead_StillWaitForTheirDay_WithAStartingBalance()
    {
        await AYearSoFarAsync();
        var home = await CategoryAsync("Holiday");
        await Add(home, Today.AddDays(3), 5000m, EntryType.Expense);
        await _sut.SetAsync(4000m, new DateOnly(2025, 12, 31));

        Assert.Equal(4000m + 7 * 2000m, (await _db.EmergencyFund.EstimateSavedAsync()).Amount);

        _db.Clock.Today = Today.AddDays(3);
        Assert.Equal(4000m + 7 * 2000m - 5000m, (await _db.EmergencyFund.EstimateSavedAsync()).Amount);
    }

    // ---- nowhere else -------------------------------------------------------------------------

    [Fact]
    public async Task ItIsNotIncome_NorExpense_NorLeftOver()
    {
        await AYearSoFarAsync();
        await _sut.SetAsync(4000m, new DateOnly(2025, 12, 31));

        var all = await _db.Entries.GetEntriesAsync(DateOnly.MinValue, DateOnly.MaxValue);
        var summary = LedgerSummary.Of(all);

        Assert.Equal(14, all.Count);
        Assert.Equal(7 * 3000m, summary.TotalIncome);
        Assert.Equal(7 * 1000m, summary.TotalExpense);
        Assert.Equal(7 * 2000m, summary.Net);
        Assert.Equal((new DateOnly(2026, 1, 1), new DateOnly(2026, 7, 2)), await _db.Entries.GetDateBoundsAsync());
    }

    [Fact]
    public async Task ItIsNotInAnalytics()
    {
        await AYearSoFarAsync();
        await _sut.SetAsync(4000m, new DateOnly(2025, 12, 31));

        var overview = await _db.Analytics.GetOverviewAsync(null, TimeGranularity.Year);
        var totals = await _db.Analytics.GetCategoryTotalsAsync(null);

        Assert.Equal([2026], overview.Years);
        Assert.Equal(7 * 2000m, overview.Pivot.GrandTotal);
        Assert.Equal(7 * 3000m, totals.Sum(t => t.Income));
        Assert.Equal(7 * 1000m, totals.Sum(t => t.Expense));
        Assert.Equal([2026], await _db.Analytics.GetYearsWithDataAsync());
    }

    [Fact]
    public async Task ItIsNotInTheAverageMonth_NorTheLeftOver()
    {
        await AYearSoFarAsync();
        var before = await _db.EmergencyFund.CalculateTargetAsync(6);

        await _sut.SetAsync(40_000m, new DateOnly(2025, 12, 31));
        var after = await _db.EmergencyFund.CalculateTargetAsync(6);

        Assert.Equal(before.MonthlyAverage, after.MonthlyAverage);
        Assert.Equal(before.TargetAmount, after.TargetAmount);
        Assert.Equal(before.MonthlyLeftOver, after.MonthlyLeftOver);
        Assert.Equal(before.HistoryDays, after.HistoryDays);
    }

    [Fact]
    public async Task ItIsNotInInvestments_NorDebt()
    {
        var investment = (await _db.Categories.EnsureFixedCategoriesAsync()).Single(c => c.PortfolioCategory == PortfolioCategory.Investment);
        await Add(investment.Id, new DateOnly(2026, 2, 1), 500m, EntryType.Expense);
        await _db.Debts.AddDebtAsync("Car loan", 8000m, new DateOnly(2026, 1, 1), 4m);

        var portfolioBefore = await _db.Investments.GetPortfolioOverviewAsync(null);
        var debtBefore = await _db.Debts.GetOverviewAsync();

        await _sut.SetAsync(4000m, new DateOnly(2025, 12, 31));

        var portfolio = await _db.Investments.GetPortfolioOverviewAsync(null);
        var debt = await _db.Debts.GetOverviewAsync();
        Assert.Equal(portfolioBefore.PaidIn, portfolio.PaidIn);
        Assert.Equal(portfolioBefore.CurrentValue, portfolio.CurrentValue);
        Assert.Equal(debtBefore.Owed, debt.Owed);
    }
}
