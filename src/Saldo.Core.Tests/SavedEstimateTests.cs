using Saldo.Core.Dtos;
using Saldo.Core.Enums;
using Saldo.Core.Services;
using Saldo.Core.Tests.TestSupport;

namespace Saldo.Core.Tests;

/// <summary>
/// The guess at what is saved (the Ledger's running total as of today), and how it stands against
/// what the emergency fund should hold.
/// </summary>
public class SavedEstimateTests : IDisposable
{
    private static readonly DateOnly Today = new(2026, 7, 19);

    private readonly SqliteTestDatabase _db = new();
    private readonly EntryService _entries;
    private readonly CategoryService _categories;
    private readonly EmergencyFundService _sut;

    public SavedEstimateTests()
    {
        _db.Clock.Today = Today;
        _entries = _db.Entries;
        _categories = _db.Categories;
        _sut = _db.EmergencyFund;
    }

    public void Dispose()
    {
        _db.Dispose();
        GC.SuppressFinalize(this);
    }

    private Task<Entities.Entry> Add(int categoryId, DateOnly date, decimal amount, EntryType type, bool openingBalance = false) =>
        _entries.AddEntryAsync(new EntryDraft { Date = date, Amount = amount, Type = type, CategoryId = categoryId, IsOpeningBalance = openingBalance });

    private async Task<int> CategoryAsync(string name) => (await _categories.CreateCategoryAsync(name)).Id;

    [Fact]
    public async Task TheGuess_IsIncomeMinusExpenses_OverTheWholeHistory()
    {
        var salary = await CategoryAsync("Salary");
        var home = await CategoryAsync("Home");
        await Add(salary, Today.AddYears(-4), 3000m, EntryType.Income);
        await Add(home, Today.AddYears(-4).AddDays(3), 1200m, EntryType.Expense);
        await Add(salary, Today.AddDays(-2), 3000m, EntryType.Income);
        await Add(home, Today, 1250.55m, EntryType.Expense);

        var saved = await _sut.EstimateSavedAsync();

        Assert.Equal(3549.45m, saved.Amount);
        Assert.Equal(Today.AddYears(-4), saved.Since);
        Assert.Equal(Today, saved.AsOf);
        Assert.True(saved.HasEntries);
    }

    [Fact]
    public async Task EntriesDatedAhead_AreNotCounted_UntilTheirDay()
    {
        var salary = await CategoryAsync("Salary");
        var home = await CategoryAsync("Home");
        await Add(salary, Today.AddDays(-1), 2000m, EntryType.Income);
        await Add(home, Today.AddDays(1), 500m, EntryType.Expense);
        await Add(salary, Today.AddMonths(1), 2000m, EntryType.Income);

        Assert.Equal(2000m, (await _sut.EstimateSavedAsync()).Amount);

        _db.Clock.Today = Today.AddDays(1);
        Assert.Equal(1500m, (await _sut.EstimateSavedAsync()).Amount);
    }

    [Fact]
    public async Task OnlyEntriesDatedAhead_IsNoEntries_YetToGuessFrom()
    {
        var salary = await CategoryAsync("Salary");
        await Add(salary, Today.AddDays(3), 2000m, EntryType.Income);

        var saved = await _sut.EstimateSavedAsync();

        Assert.False(saved.HasEntries);
        Assert.Equal(0m, saved.Amount);
    }

    [Fact]
    public async Task OpeningBalances_AreLeftOut_AndDoNotStartTheHistory()
    {
        var fixedCategories = await _categories.EnsureFixedCategoriesAsync();
        var investment = fixedCategories.Single(c => c.PortfolioCategory == PortfolioCategory.Investment).Id;
        var salary = await CategoryAsync("Salary");
        await Add(investment, Today.AddYears(-6), 40_000m, EntryType.Expense, openingBalance: true);
        await Add(salary, Today.AddDays(-10), 2500m, EntryType.Income);

        var saved = await _sut.EstimateSavedAsync();

        Assert.Equal(2500m, saved.Amount);
        Assert.Equal(Today.AddDays(-10), saved.Since);
    }

    [Fact]
    public async Task MoneyPaidIntoInvestmentOrPension_HasLeftTheGuess()
    {
        var fixedCategories = await _categories.EnsureFixedCategoriesAsync();
        var investment = fixedCategories.Single(c => c.PortfolioCategory == PortfolioCategory.Investment).Id;
        var pension = fixedCategories.Single(c => c.PortfolioCategory == PortfolioCategory.Pension).Id;
        var salary = await CategoryAsync("Salary");
        await Add(salary, Today.AddMonths(-2), 5000m, EntryType.Income);
        await Add(investment, Today.AddMonths(-1), 1000m, EntryType.Expense);
        await Add(pension, Today.AddMonths(-1), 400m, EntryType.Expense);

        // Money taken out of a portfolio is income, and is back in what is saved.
        await Add(investment, Today.AddDays(-3), 250m, EntryType.Income);

        Assert.Equal(3850m, (await _sut.EstimateSavedAsync()).Amount);
    }

    [Fact]
    public async Task DeletedEntries_AreNotCounted()
    {
        var salary = await CategoryAsync("Salary");
        await Add(salary, Today.AddDays(-5), 1000m, EntryType.Income);
        var mistake = await Add(salary, Today.AddDays(-4), 9000m, EntryType.Income);

        await _entries.DeleteEntryAsync(mistake.Id);

        Assert.Equal(1000m, (await _sut.EstimateSavedAsync()).Amount);
    }

    [Fact]
    public async Task AnEmptyLedger_HasNothingToGuessFrom()
    {
        var saved = await _sut.EstimateSavedAsync();

        Assert.False(saved.HasEntries);
        Assert.Null(saved.Since);
        Assert.Equal(0m, saved.Amount);
    }

    [Fact]
    public async Task MoreOutThanIn_GivesANegativeGuess()
    {
        var home = await CategoryAsync("Home");
        await Add(home, Today.AddDays(-20), 1500m, EntryType.Expense);
        await Add(home, Today.AddDays(-1), 80m, EntryType.Expense);

        var saved = await _sut.EstimateSavedAsync();

        Assert.Equal(-1580m, saved.Amount);
        Assert.True(saved.HasEntries);
    }

    // ---- set against the target ---------------------------------------------------------------

    private static EmergencyFundResult Target(decimal monthly, int months) => new()
    {
        Months = months,
        FromDate = Today.AddMonths(-12),
        ToDate = Today,
        HistoryDays = 365,
        IsShortHistory = false,
        AveragedMonths = 12,
        TargetAmount = monthly * months,
        MonthlyAverage = monthly,
        WeeklyAverage = 0m,
        IncludesOneOffs = false,
        CountedAmount = monthly * 12,
        OrdinaryAmount = monthly * 12,
        OneOffAmount = 0m,
        PortfolioAmount = 0m,
    };

    private static SavedEstimate Saved(decimal amount, bool hasEntries = true) =>
        new() { FromEntries = amount, Since = hasEntries ? Today.AddYears(-1) : null, AsOf = Today };

    [Fact]
    public void Short_SaysHowManyMonthsAreCovered_AndWhatIsToGo()
    {
        var standing = FundStanding.Of(Target(1000m, 6), Saved(4500m));

        Assert.Equal(FundState.Short, standing.State);
        Assert.Equal(4.5m, standing.MonthsCovered);
        Assert.Equal(1500m, standing.ToGo);
        Assert.Equal(0m, standing.Spare);
        Assert.Equal(0.75, standing.Share, 6);
    }

    [Fact]
    public void Reached_SaysWhatIsSpare_AndTheShareStopsAtOne()
    {
        var standing = FundStanding.Of(Target(1000m, 6), Saved(8000m));

        Assert.Equal(FundState.Reached, standing.State);
        Assert.Equal(0m, standing.ToGo);
        Assert.Equal(2000m, standing.Spare);
        Assert.Equal(8m, standing.MonthsCovered);
        Assert.Equal(1.0, standing.Share);
    }

    [Fact]
    public void ExactlyTheTarget_IsReached()
    {
        var standing = FundStanding.Of(Target(1000m, 6), Saved(6000m));

        Assert.Equal(FundState.Reached, standing.State);
        Assert.Equal(0m, standing.Spare);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1580)]
    public void ZeroOrLess_IsNothingSaved_WithNoMonthsAndNoShare(decimal amount)
    {
        var standing = FundStanding.Of(Target(1000m, 6), Saved(amount));

        Assert.Equal(FundState.NothingSaved, standing.State);
        Assert.Equal(0m, standing.MonthsCovered);
        Assert.Equal(0.0, standing.Share);
        Assert.Equal(0m, standing.ToGo);
        Assert.Equal(amount, standing.Saved);
    }

    [Fact]
    public void SavingsWithoutSpending_HaveNothingToBeSetAgainst()
    {
        var standing = FundStanding.Of(Target(0m, 6), Saved(2500m));

        Assert.Equal(FundState.NoSpending, standing.State);
        Assert.Equal(0.0, standing.Share);
    }

    [Fact]
    public void AnEmptyLedger_IsNoEntries()
    {
        Assert.Equal(FundState.NoEntries, FundStanding.Of(Target(0m, 6), Saved(0m, hasEntries: false)).State);
    }
}
