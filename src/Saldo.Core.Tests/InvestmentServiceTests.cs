using Saldo.Core.Dtos;
using Saldo.Core.Enums;
using Saldo.Core.Services;
using Saldo.Core.Tests.TestSupport;

namespace Saldo.Core.Tests;

public class InvestmentServiceTests : IDisposable
{
    private readonly SqliteTestDatabase _db = new();
    private readonly InvestmentService _sut;
    private readonly CategoryService _categoryService;
    private readonly EntryService _entryService;

    public InvestmentServiceTests()
    {
        _sut = _db.Investments;
        _categoryService = _db.Categories;
        _entryService = _db.Entries;
    }

    public void Dispose()
    {
        _db.Dispose();
        GC.SuppressFinalize(this);
    }

    private DateOnly Today
    {
        get => _db.Clock.Today;
        set => _db.Clock.Today = value;
    }

    private async Task<int> InvestmentIdAsync() => (await _categoryService.EnsureFixedCategoriesAsync())[0].Id;

    private Task Contribute(int categoryId, DateOnly date, decimal amount, EntryType type = EntryType.Expense, int? subcategoryId = null) =>
        _entryService.AddEntryAsync(new EntryDraft { Date = date, Amount = amount, Type = type, CategoryId = categoryId, SubcategoryId = subcategoryId });

    private Task<ValuationSaved> Value(int categoryId, DateOnly date, decimal value, int? subcategoryId = null, string? notes = null) =>
        _sut.AddValuationAsync(categoryId, subcategoryId, date, value, notes);

    [Fact]
    public async Task AddValuationAsync_ForNonPortfolioCategory_IsAUserError()
    {
        var category = await _categoryService.CreateCategoryAsync("Groceries");

        await Assert.ThrowsAsync<UserErrorException>(() => Value(category.Id, Today, 100m));
    }

    [Fact]
    public async Task AddValuationAsync_SameHoldingAndDate_Upserts()
    {
        var id = await InvestmentIdAsync();
        var date = new DateOnly(2026, 6, 1);

        await Value(id, date, 1000m, notes: "initial");
        await Value(id, date, 1050.005m, notes: "  corrected  ");

        var snapshot = Assert.Single(await _sut.GetAllValuationsAsync(id));
        Assert.Equal(1050.01m, snapshot.Value);
        Assert.Equal("corrected", snapshot.Notes);
    }

    [Fact]
    public async Task AddValuationAsync_RefusesANegativeOrAbsurdValue_ButZeroIsAValue()
    {
        var id = await InvestmentIdAsync();

        await Assert.ThrowsAsync<UserErrorException>(() => Value(id, Today, -1m));
        await Assert.ThrowsAsync<UserErrorException>(() => Value(id, Today, decimal.MaxValue));

        await Value(id, Today, 0m);
        Assert.Equal(0m, (await _sut.GetPortfolioOverviewAsync(id)).CurrentValue);
    }

    [Fact]
    public async Task Overview_WithNoValuation_HasNoWorthAndNoGain()
    {
        var id = (await _categoryService.EnsureFixedCategoriesAsync())[1].Id;
        await Contribute(id, Today, 500m);

        var overview = await _sut.GetPortfolioOverviewAsync(id);

        Assert.Equal(500m, overview.PaidIn);
        Assert.Null(overview.CurrentValue);
        Assert.Null(overview.Gain);
        Assert.Null(overview.GainPercent);
        Assert.Empty(overview.History);
    }

    [Fact]
    public async Task Overview_ComputesPaidInWorthAndGain()
    {
        var id = await InvestmentIdAsync();
        await Contribute(id, new DateOnly(2026, 1, 1), 1000m);
        await Contribute(id, new DateOnly(2026, 2, 1), 500m);
        await Value(id, new DateOnly(2026, 1, 15), 1200m);
        await Value(id, new DateOnly(2026, 3, 1), 1650m);

        var overview = await _sut.GetPortfolioOverviewAsync(id);

        Assert.Equal(1500m, overview.PaidIn);
        Assert.Equal(1650m, overview.CurrentValue);
        Assert.Equal(new DateOnly(2026, 3, 1), overview.LatestValuationDate);
        Assert.Equal(150m, overview.Gain);
        Assert.Equal(10m, overview.GainPercent);
        Assert.Equal(0m, overview.AtCost);
    }

    [Fact]
    public async Task Overview_SumsTheWorthOfEachHolding()
    {
        var id = await InvestmentIdAsync();
        var fund = await _categoryService.CreateSubcategoryAsync(id, "Index fund");
        var broker = await _categoryService.CreateSubcategoryAsync(id, "Broker B");
        var unused = await _categoryService.CreateSubcategoryAsync(id, "Savings app");
        await Contribute(id, new DateOnly(2026, 1, 2), 1000m, subcategoryId: fund.Id);
        await Contribute(id, new DateOnly(2026, 1, 3), 400m, subcategoryId: broker.Id);

        await Value(id, new DateOnly(2026, 1, 31), 1010m, fund.Id);
        await Value(id, new DateOnly(2026, 1, 31), 390m, broker.Id);
        await Value(id, new DateOnly(2026, 2, 28), 1050m, fund.Id);
        Today = new DateOnly(2026, 2, 28);

        var overview = await _sut.GetPortfolioOverviewAsync(id);

        // Every subcategory is a holding, even one with nothing in it yet.
        Assert.Equal(["Broker B", "Index fund", "Savings app"], overview.Holdings.Select(h => h.SubcategoryName));
        Assert.Null(overview.Holdings.Single(h => h.SubcategoryId == unused.Id).LatestValue);

        // The broker's January value carries forward into February's total.
        Assert.Equal(1050m + 390m, overview.CurrentValue);
        Assert.Equal(1400m, overview.PaidIn);
        Assert.Equal(40m, overview.Gain);
        Assert.Equal(
            [new PortfolioPoint(new DateOnly(2026, 1, 31), 1400m, 1400m), new PortfolioPoint(new DateOnly(2026, 2, 28), 1400m, 1440m)],
            overview.History);

        var fundHolding = overview.Holdings.Single(h => h.SubcategoryId == fund.Id);
        Assert.Equal(50m, fundHolding.Gain);
        Assert.Equal("Investment › Index fund", fundHolding.DisplayName);
    }

    [Fact]
    public async Task AHoldingNeverValued_CountsAtWhatWasPaidIn_NotAsATotalLoss()
    {
        var id = await InvestmentIdAsync();
        var fund = await _categoryService.CreateSubcategoryAsync(id, "Index fund");
        var newBroker = await _categoryService.CreateSubcategoryAsync(id, "New broker");
        await Contribute(id, new DateOnly(2026, 1, 2), 5000m, subcategoryId: fund.Id);
        await Value(id, new DateOnly(2026, 3, 1), 5200m, fund.Id);
        await Contribute(id, new DateOnly(2026, 4, 1), 1000m, subcategoryId: newBroker.Id);

        var overview = await _sut.GetPortfolioOverviewAsync(id);

        // Paying 1.000 into a broker not valued yet used to lower "Gained" by 1.000.
        Assert.Equal(6000m, overview.PaidIn);
        Assert.Equal(6200m, overview.CurrentValue);
        Assert.Equal(200m, overview.Gain);
        Assert.Equal(1000m, overview.AtCost);

        var unvalued = overview.Holdings.Single(h => h.SubcategoryId == newBroker.Id);
        Assert.False(unvalued.IsValued);
        Assert.Equal(1000m, unvalued.Worth);
        Assert.Null(unvalued.Gain);
    }

    [Fact]
    public async Task MoneyPaidInAfterTheLastValuation_CountsAtWhatWasPaid_UntilTheNextOne()
    {
        var id = await InvestmentIdAsync();
        await Contribute(id, new DateOnly(2026, 1, 2), 5000m);
        await Value(id, new DateOnly(2026, 3, 1), 5200m);
        await Contribute(id, new DateOnly(2026, 3, 1), 111m);
        await Contribute(id, new DateOnly(2026, 4, 1), 300m);

        var overview = await _sut.GetPortfolioOverviewAsync(id);

        // The 111 paid on the valuation's own day is inside that valuation; the 300 is not.
        Assert.Equal(5411m, overview.PaidIn);
        Assert.Equal(5500m, overview.CurrentValue);
        Assert.Equal(89m, overview.Gain);
        Assert.Equal(300m, overview.AtCost);
        Assert.Equal(300m, overview.Holdings.Single().PaidInSinceValuation);

        // The chart runs on to today, where the worth includes what was paid in since.
        Assert.Equal(new PortfolioPoint(Today, 5411m, 5500m), overview.History[^1]);
    }

    [Fact]
    public async Task AWithdrawal_ComesOffPaidIn_SoSellingIsNotALoss()
    {
        var id = await InvestmentIdAsync();
        await Contribute(id, new DateOnly(2026, 1, 2), 10_000m);
        await Value(id, new DateOnly(2026, 2, 1), 11_000m);
        await Contribute(id, new DateOnly(2026, 3, 1), 5000m, EntryType.Income);
        await Value(id, new DateOnly(2026, 3, 2), 6000m);

        var overview = await _sut.GetPortfolioOverviewAsync(id);

        // Selling 5.000 used to leave "paid in" at 10.000 and so turn a gain of 1.000 into a loss of 4.000.
        Assert.Equal(5000m, overview.PaidIn);
        Assert.Equal(5000m, overview.TakenOut);
        Assert.Equal(6000m, overview.CurrentValue);
        Assert.Equal(1000m, overview.Gain);
    }

    [Fact]
    public async Task WhatIsDatedInTheFuture_IsNotPartOfNow()
    {
        var id = await InvestmentIdAsync();
        Today = new DateOnly(2026, 6, 15);
        await Contribute(id, new DateOnly(2026, 1, 2), 1000m);
        await Value(id, new DateOnly(2026, 6, 1), 1100m);

        // A slip of the keyboard: 2031 for 2026.
        await Value(id, new DateOnly(2031, 6, 1), 99_999m);
        await Contribute(id, new DateOnly(2031, 1, 1), 500m);

        var overview = await _sut.GetPortfolioOverviewAsync(id);

        Assert.Equal(Today, overview.AsOf);
        Assert.Equal(1100m, overview.CurrentValue);
        Assert.Equal(1000m, overview.PaidIn);
        Assert.Equal(new DateOnly(2026, 6, 1), overview.LatestValuationDate);
        Assert.Equal(Today, overview.History[^1].Date);

        // It is still listed, so it can be found and corrected.
        Assert.Equal(2, (await _sut.GetAllValuationsAsync(id)).Count);
    }

    [Fact]
    public async Task AddValuationAsync_KeepsHoldingsOnTheSameDayApart_AndUpsertsEach()
    {
        var id = await InvestmentIdAsync();
        var fund = await _categoryService.CreateSubcategoryAsync(id, "Index fund");
        var date = new DateOnly(2026, 3, 1);

        await Value(id, date, 100m, fund.Id);
        await Value(id, date, 50m);
        await Value(id, date, 120m, fund.Id);
        await Value(id, date, 55m);

        var history = await _sut.GetAllValuationsAsync(id);
        Assert.Equal(2, history.Count);
        Assert.Equal(120m, history.Single(v => v.SubcategoryId == fund.Id).Value);
        Assert.Equal(55m, history.Single(v => v.SubcategoryId == null).Value);
    }

    [Fact]
    public async Task TheDatabaseItself_RefusesTwoValuationsOfLooseMoneyOnOneDay()
    {
        var id = await InvestmentIdAsync();
        var date = new DateOnly(2026, 3, 1);
        await Value(id, date, 100m);

        // Past the service, straight into the table: the index has to hold on its own. SQLite
        // treats NULLs as distinct, so an index on the subcategory would have let this through.
        await using var context = _db.ContextFactory.CreateDbContext();
        context.PortfolioValuations.Add(new Entities.PortfolioValuation { CategoryId = id, SubcategoryId = null, Date = date, Value = 1m });

        await Assert.ThrowsAsync<Microsoft.EntityFrameworkCore.DbUpdateException>(() => context.SaveChangesAsync());
    }

    [Fact]
    public async Task UpdateValuationAsync_ChangesIt_ButNotOntoAnotherOnTheSameDate()
    {
        var id = await InvestmentIdAsync();
        var fund = await _categoryService.CreateSubcategoryAsync(id, "Index fund");
        await Value(id, new DateOnly(2026, 3, 1), 100m, fund.Id);
        await Value(id, new DateOnly(2026, 4, 1), 110m, fund.Id);
        var march = (await _sut.GetAllValuationsAsync(id))[0];

        await _sut.UpdateValuationAsync(march.Id, id, fund.Id, new DateOnly(2026, 3, 2), 105m, "corrected");
        var updated = (await _sut.GetAllValuationsAsync(id))[0];
        Assert.Equal((new DateOnly(2026, 3, 2), 105m, "corrected"), (updated.Date, updated.Value, updated.Notes));

        await Assert.ThrowsAsync<UserErrorException>(() =>
            _sut.UpdateValuationAsync(march.Id, id, fund.Id, new DateOnly(2026, 4, 1), 105m));
    }

    [Fact]
    public async Task AddValuationAsync_BooksAnOpeningBalance_OnlyWhileTheHoldingHasNoEntries()
    {
        var id = await InvestmentIdAsync();
        var fund = await _categoryService.CreateSubcategoryAsync(id, "Index fund");

        var first = await _sut.AddValuationAsync(id, fund.Id, new DateOnly(2026, 1, 1), 2400m, bookOpeningBalance: true);
        var second = await _sut.AddValuationAsync(id, fund.Id, new DateOnly(2026, 2, 1), 2500m, bookOpeningBalance: true);

        Assert.NotNull(first.OpeningEntryId);
        Assert.Null(second.OpeningEntryId);
        var overview = await _sut.GetPortfolioOverviewAsync(id);
        Assert.Equal(2400m, overview.PaidIn);
        Assert.Equal(100m, overview.Gain);
        Assert.True(await _sut.HoldingHasEntriesAsync(id, fund.Id));

        // Marked as what it is, with no English text written into the data.
        var entry = Assert.Single(await _entryService.GetEntriesAsync(DateOnly.MinValue, DateOnly.MaxValue));
        Assert.True(entry.IsOpeningBalance);
        Assert.Null(entry.Description);
    }

    [Fact]
    public async Task AnOpeningBalance_IsPaidIn_ButNotAMonthlyHabit()
    {
        var id = await InvestmentIdAsync();
        Today = new DateOnly(2026, 6, 15);
        await _sut.AddValuationAsync(id, null, new DateOnly(2026, 1, 1), 50_000m, bookOpeningBalance: true);
        for (var month = 1; month <= 5; month++)
        {
            await Contribute(id, new DateOnly(2026, month, 20), 200m);
        }

        var overview = await _sut.GetPortfolioOverviewAsync(id);

        Assert.Equal(51_000m, overview.PaidIn);

        // 50.000 ÷ 12 used to make this "€ 4.250 a month". The regular entries began on
        // 20 January, 147 days ago: 1.000 over 4,83 months.
        Assert.Equal(Math.Round(147m / 30.4375m, 4), Math.Round(overview.ContributionMonths, 4));
        Assert.Equal(Math.Round(1000m / (147m / 30.4375m), 2), overview.AverageMonthlyContribution);
        Assert.InRange(overview.AverageMonthlyContribution, 200m, 215m);
    }

    [Fact]
    public async Task TheMonthlyAverage_CoversAFullYear_OnceTheEntriesGoBackThatFar()
    {
        var id = await InvestmentIdAsync();
        Today = new DateOnly(2026, 6, 15);
        for (var month = 0; month < 24; month++)
        {
            await Contribute(id, Today.AddMonths(-month).AddDays(-1), 300m);
        }

        await Contribute(id, Today.AddDays(-2), 600m, EntryType.Income);

        var overview = await _sut.GetPortfolioOverviewAsync(id);

        // Twelve payments of 300 in the last year, less 600 taken out.
        Assert.Equal(12m, overview.ContributionMonths);
        Assert.Equal(250m, overview.AverageMonthlyContribution);
    }

    [Fact]
    public async Task UndoValuationSaveAsync_RemovesANewOne_RestoresAReplacedOne_AndItsOpeningBalance()
    {
        var id = await InvestmentIdAsync();
        var date = new DateOnly(2026, 3, 1);

        var added = await _sut.AddValuationAsync(id, null, date, 1000m, "first", bookOpeningBalance: true);
        var replaced = await _sut.AddValuationAsync(id, null, date, 1200m, "second");
        Assert.True(replaced.ReplacedExisting);

        await _sut.UndoValuationSaveAsync(replaced);
        var after = Assert.Single(await _sut.GetAllValuationsAsync(id));
        Assert.Equal((1000m, "first"), (after.Value, after.Notes));

        await _sut.UndoValuationSaveAsync(added);
        Assert.Empty(await _sut.GetAllValuationsAsync(id));
        Assert.Equal(0m, (await _sut.GetPortfolioOverviewAsync(id)).PaidIn);
    }

    [Fact]
    public async Task DeleteValuationAsync_RemovesIt_AndReturnsWhatItWas()
    {
        var id = await InvestmentIdAsync();
        var saved = await _sut.AddValuationAsync(id, null, new DateOnly(2026, 3, 1), 900m, "statement");

        var removed = await _sut.DeleteValuationAsync(saved.ValuationId);

        Assert.Equal((900m, "statement"), (removed.Value, removed.Notes));
        Assert.Empty(await _sut.GetAllValuationsAsync(id));
        await Assert.ThrowsAsync<UserErrorException>(() => _sut.DeleteValuationAsync(saved.ValuationId));
    }

    [Fact]
    public async Task AddValuationAsync_WithAnotherCategorysSubcategory_IsAUserError()
    {
        var id = await InvestmentIdAsync();
        var food = await _categoryService.CreateCategoryAsync("Food");
        var lunch = await _categoryService.CreateSubcategoryAsync(food.Id, "Lunch");

        await Assert.ThrowsAsync<UserErrorException>(() =>
            _sut.AddValuationAsync(id, lunch.Id, new DateOnly(2026, 3, 1), 100m));
    }

    [Fact]
    public async Task Overview_ForAllPortfolios_CombinesInvestmentAndPension()
    {
        var fixedCategories = await _categoryService.EnsureFixedCategoriesAsync();
        await Value(fixedCategories[0].Id, new DateOnly(2026, 1, 1), 1000m);
        await Value(fixedCategories[1].Id, new DateOnly(2026, 2, 1), 300m);

        var overview = await _sut.GetPortfolioOverviewAsync(null);

        Assert.Equal(1300m, overview.CurrentValue);
        Assert.Equal(2, overview.Holdings.Count);
    }

    [Fact]
    public void SuggestRates_SpreadsByTheYearlySwing_RoundedToHalfPoints()
    {
        Assert.Equal((8.0m, 12.0m, 16.0m), PortfolioProjector.SuggestRates(0.1204, 0.04));

        // No measured swing: three points either way. A tiny swing is widened to one point.
        Assert.Equal((3.0m, 6.0m, 9.0m), PortfolioProjector.SuggestRates(0.06, null));
        Assert.Equal((5.0m, 6.0m, 7.0m), PortfolioProjector.SuggestRates(0.06, 0.001));

        // A runaway past rate still gives three rates a scenario accepts, in order.
        var (conservative, expected, aggressive) = PortfolioProjector.SuggestRates(4.2, 0.5);
        Assert.Null(PortfolioProjector.ValidateRates(conservative, expected, aggressive));
        Assert.Equal(PortfolioProjector.HighestRate, aggressive);
    }

    [Fact]
    public void ValidateRates_WantsEachInRange_AndTheThreeInOrder()
    {
        Assert.Null(PortfolioProjector.ValidateRates(3m, 6m, 9m));
        Assert.Null(PortfolioProjector.ValidateRates(6m, 6m, 6m));
        Assert.NotNull(PortfolioProjector.ValidateRates(3m, 1000m, 9m));
        Assert.NotNull(PortfolioProjector.ValidateRates(-100m, 6m, 9m));

        // Expected below conservative used to be accepted without a word.
        Assert.Equal(
            "Put the rates in order: conservative lowest, aggressive highest.",
            PortfolioProjector.ValidateRates(10m, 2m, 12m));
    }

    [Fact]
    public void Volatility_IsZeroForSteadyGrowth_AndIgnoresContributions()
    {
        // Worth grows 1 % a month, and 100 is paid in each month: the payments must not read as swing.
        var history = new List<PortfolioPoint>();
        var flows = new List<(DateOnly Date, decimal Amount)>();
        var value = 1000m;
        var start = new DateOnly(2025, 1, 1);
        history.Add(new PortfolioPoint(start, 1000m, value));
        for (var m = 1; m <= 12; m++)
        {
            var date = start.AddMonths(m);
            flows.Add((date, 100m));
            value = value * 1.01m + 100m;
            history.Add(new PortfolioPoint(date, 1000m + m * 100m, value));
        }

        var steady = InvestmentService.Volatility(history, [(start, 1000m, flows)]);
        Assert.NotNull(steady);
        Assert.True(steady < 0.01, $"steady growth gave {steady}");

        // Alternate +5 % and -3 % months instead: clearly swinging.
        var bumpy = history.Select((p, i) => p with { Value = p.Value * (i % 2 == 0 ? 1.0m : 1.05m) }).ToList();
        Assert.True(InvestmentService.Volatility(bumpy, [(start, 1000m, flows)]) > 0.05);
    }

    [Fact]
    public void Projector_GrowsByTheYearlyRateAndAddsContributions()
    {
        var start = new DateOnly(2026, 1, 1);

        var flat = PortfolioProjector.Project(start, 1000m, 1000m, 0m, 0.06, 1);
        Assert.Equal(13, flat.Count);
        Assert.Equal(1060m, flat[^1].Value);
        Assert.Equal(new DateOnly(2027, 1, 1), flat[^1].Date);

        var paying = PortfolioProjector.Project(start, 0m, 0m, 100m, 0.0, 2);
        Assert.Equal(2400m, paying[^1].Value);
        Assert.Equal(2400m, paying[^1].PaidIn);
    }

    [Fact]
    public async Task GrowthRate_WithoutContributions_IsPlainCagr()
    {
        var id = await InvestmentIdAsync();
        await Value(id, new DateOnly(2023, 1, 1), 1000m);
        await Value(id, new DateOnly(2024, 1, 1), 1080m);
        await Value(id, new DateOnly(2025, 1, 1), 1210m);

        var overview = await _sut.GetPortfolioOverviewAsync(id);

        // (1210 / 1000) ^ (1 / 2 years) - 1 = 10 %; only the end points count for CAGR.
        Assert.Equal(GrowthRateStatus.Estimated, overview.RateStatus);
        Assert.Equal(0.10, overview.AnnualGrowthRate!.Value, 3);
        Assert.Equal(1210m, overview.CurrentValue);
    }

    [Fact]
    public async Task GrowthRate_DoesNotCountContributionsAsGrowth()
    {
        var id = await InvestmentIdAsync();
        await Value(id, new DateOnly(2023, 1, 1), 1000m);
        await Contribute(id, new DateOnly(2024, 1, 1), 1000m);

        // 1000 grows 10 % for two years, the 1000 paid in a year later grows 10 % for one.
        await Value(id, new DateOnly(2025, 1, 1), 2310m);

        var overview = await _sut.GetPortfolioOverviewAsync(id);

        // A naive (2310 / 1000) CAGR would claim 52 % a year.
        Assert.Equal(0.10, overview.AnnualGrowthRate!.Value, 3);
    }

    [Fact]
    public async Task GrowthRate_TreatsIncomeInTheCategoryAsAWithdrawal()
    {
        var id = await InvestmentIdAsync();
        await Value(id, new DateOnly(2023, 1, 1), 2000m);
        await Contribute(id, new DateOnly(2024, 1, 1), 1100m, EntryType.Income);

        // 2000 × 1.1² = 2420, minus the 1100 taken out a year early (worth 1210 by the end).
        await Value(id, new DateOnly(2025, 1, 1), 1210m);

        var overview = await _sut.GetPortfolioOverviewAsync(id);

        Assert.Equal(0.10, overview.AnnualGrowthRate!.Value, 3);
    }

    [Fact]
    public async Task GrowthRate_IsNotDraggedDownByAHoldingLastValuedLongAgo()
    {
        var id = await InvestmentIdAsync();
        var fresh = await _categoryService.CreateSubcategoryAsync(id, "Fresh");
        var stale = await _categoryService.CreateSubcategoryAsync(id, "Stale");

        // One holding grows 10 % a year and is valued throughout.
        await Value(id, new DateOnly(2023, 1, 1), 1000m, fresh.Id);
        await Value(id, new DateOnly(2025, 1, 1), 1210m, fresh.Id);

        // The other was valued once, then 5.000 more was paid in and never valued again. That
        // money used to count as paid in but not as worth, which read as a heavy loss.
        await Value(id, new DateOnly(2023, 1, 1), 1000m, stale.Id);
        await Contribute(id, new DateOnly(2024, 6, 1), 5000m, subcategoryId: stale.Id);

        var overview = await _sut.GetPortfolioOverviewAsync(id);

        Assert.Equal(GrowthRateStatus.Estimated, overview.RateStatus);
        Assert.InRange(overview.AnnualGrowthRate!.Value, 0.0, 0.10);
    }

    [Fact]
    public async Task GrowthRate_WithLessThanTwoYears_GivesNoEstimate()
    {
        var id = await InvestmentIdAsync();
        await Value(id, new DateOnly(2024, 1, 1), 1000m);
        await Value(id, new DateOnly(2025, 12, 31), 1500m);

        var overview = await _sut.GetPortfolioOverviewAsync(id);

        Assert.Equal(GrowthRateStatus.TooShort, overview.RateStatus);
        Assert.Null(overview.AnnualGrowthRate);
        Assert.Equal(new DateOnly(2024, 1, 1), overview.FirstValuationDate);
    }

    [Fact]
    public async Task GrowthRate_WithOneValuation_SaysThereIsNoHistory()
    {
        var id = await InvestmentIdAsync();
        await Value(id, new DateOnly(2024, 1, 1), 1000m);

        Assert.Equal(GrowthRateStatus.NoValuations, (await _sut.GetPortfolioOverviewAsync(id)).RateStatus);
    }
}
