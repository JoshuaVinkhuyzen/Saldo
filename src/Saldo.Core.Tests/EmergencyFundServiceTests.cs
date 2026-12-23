using Saldo.Core.Dtos;
using Saldo.Core.Enums;
using Saldo.Core.Services;
using Saldo.Core.Tests.TestSupport;

namespace Saldo.Core.Tests;

public class EmergencyFundServiceTests : IDisposable
{
    private static readonly DateOnly Today = new(2026, 7, 19);

    private readonly SqliteTestDatabase _db = new();
    private readonly EntryService _entryService;
    private readonly CategoryService _categoryService;
    private readonly EmergencyFundService _sut;

    public EmergencyFundServiceTests()
    {
        _db.Clock.Today = Today;
        _entryService = _db.Entries;
        _categoryService = _db.Categories;
        _sut = _db.EmergencyFund;
    }

    public void Dispose()
    {
        _db.Dispose();
        GC.SuppressFinalize(this);
    }

    private Task Spend(int categoryId, DateOnly date, decimal amount, bool oneOff = false, EntryType type = EntryType.Expense) =>
        _entryService.AddEntryAsync(new EntryDraft { Date = date, Amount = amount, Type = type, CategoryId = categoryId, IsOneTimeBigExpense = oneOff });

    /// <summary>A ledger that began well over a year ago, so the full look-back applies.</summary>
    private async Task<int> LongHistoryAsync()
    {
        var groceries = (await _categoryService.CreateCategoryAsync("Groceries")).Id;
        await Spend(groceries, Today.AddYears(-3), 1m);
        return groceries;
    }

    [Fact]
    public async Task Target_IsTheAverageMonthOfTheLastYear_TimesTheMonthsToCover()
    {
        var groceries = await LongHistoryAsync();

        // 12.000 over the year: an average month of 1.000.
        for (var month = 0; month < 12; month++)
        {
            await Spend(groceries, Today.AddMonths(-month).AddDays(-3), 1000m);
        }

        // Just outside the year looked at.
        await Spend(groceries, Today.AddMonths(-12).AddDays(-5), 99_999m);

        var six = await _sut.CalculateTargetAsync(6);
        var twelve = await _sut.CalculateTargetAsync(12);

        Assert.Equal(1000m, six.MonthlyAverage);
        Assert.Equal(6000m, six.TargetAmount);
        Assert.Equal(12_000m, twelve.TargetAmount);
        Assert.False(six.IsShortHistory);
        Assert.Equal(Today.AddMonths(-12), six.FromDate);
        Assert.Equal(Today, six.ToDate);
        Assert.Equal(12, six.Slices.Count);

        // The months slider changes the target and nothing else: the average month stays put.
        Assert.Equal(six.MonthlyAverage, twelve.MonthlyAverage);
        Assert.Equal(six.WeeklyAverage, twelve.WeeklyAverage);
        Assert.Equal(Math.Round(1000m * 7m / 30.4375m, 2), six.WeeklyAverage);
    }

    [Fact]
    public async Task CalculateTargetAsync_ExcludesOneTimeAndPortfolioCategorisedExpenses()
    {
        var groceries = await LongHistoryAsync();
        var investment = (await _categoryService.EnsureFixedCategoriesAsync())[0].Id;

        await Spend(groceries, Today.AddDays(-10), 1200m);
        await Spend(groceries, Today.AddDays(-5), 5000m, oneOff: true);

        // An investment contribution is saving, not a living cost.
        await Spend(investment, Today.AddDays(-3), 300m);

        // Income is never an expense.
        await Spend(groceries, Today.AddDays(-2), 3000m, type: EntryType.Income);

        var result = await _sut.CalculateTargetAsync(1);

        Assert.Equal(100m, result.TargetAmount);
        Assert.Equal(1200m, result.CountedAmount);
        Assert.Equal(1200m, result.OrdinaryAmount);
        Assert.Equal(5000m, result.OneOffAmount);
        Assert.Equal(300m, result.PortfolioAmount);
        Assert.False(result.IncludesOneOffs);
    }

    [Fact]
    public async Task CalculateTargetAsync_CountsOneOffsWhenAsked()
    {
        var groceries = await LongHistoryAsync();
        await Spend(groceries, Today.AddDays(-10), 1200m);
        await Spend(groceries, Today.AddDays(-5), 4800m, oneOff: true);

        var result = await _sut.CalculateTargetAsync(1, includeOneOffs: true);

        Assert.True(result.IncludesOneOffs);
        Assert.Equal(6000m, result.CountedAmount);
        Assert.Equal(500m, result.TargetAmount);
        Assert.Equal(4800m, result.OneOffAmount);
        Assert.Equal(1200m, result.OrdinaryAmount);
    }

    [Fact]
    public async Task ANewUsersFirstDay_IsReadAsAMonth_NotSpreadOverAYear()
    {
        // Rent and a first shop, entered on the day Saldo was installed. Dividing that by the
        // months of a look-back the ledger does not reach said the fund should hold next to nothing.
        var home = (await _categoryService.CreateCategoryAsync("Home")).Id;
        await Spend(home, Today, 1900m);
        await Spend(home, Today, 361.67m);

        var result = await _sut.CalculateTargetAsync(6);

        Assert.True(result.IsShortHistory);
        Assert.Equal(1, result.HistoryDays);
        Assert.Equal(1m, result.AveragedMonths);
        Assert.Equal(2261.67m, result.MonthlyAverage);
        Assert.Equal(13_570.02m, result.TargetAmount);
        Assert.Single(result.Slices);
    }

    [Fact]
    public async Task AShortHistory_IsAveragedOverTheMonthsItCovers()
    {
        var home = (await _categoryService.CreateCategoryAsync("Home")).Id;

        // The ledger began three months ago, on 20 April: 91 days up to and including today.
        await Spend(home, Today.AddMonths(-3).AddDays(1), 1000m);
        await Spend(home, Today.AddMonths(-2), 1000m);
        await Spend(home, Today.AddMonths(-1), 1000m);

        var result = await _sut.CalculateTargetAsync(3);

        Assert.True(result.IsShortHistory);
        Assert.Equal(91, result.HistoryDays);
        Assert.Equal(Math.Round(3000m / (91m / 30.4375m), 2), result.MonthlyAverage);
        Assert.InRange(result.MonthlyAverage, 990m, 1010m);
        Assert.Equal(3, result.Slices.Count);
    }

    [Fact]
    public async Task CalculateTargetAsync_GivesSlicesAndTopCategories()
    {
        var food = await LongHistoryAsync();
        var rent = (await _categoryService.CreateCategoryAsync("Rent")).Id;
        await Spend(food, new DateOnly(2026, 7, 1), 100m);
        await Spend(rent, new DateOnly(2026, 6, 1), 800m);
        await Spend(food, new DateOnly(2026, 6, 25), 300m, oneOff: true);

        var result = await _sut.CalculateTargetAsync(2);

        // The last slice runs 19 June (exclusive) to 19 July; the one before it from 19 May.
        Assert.Equal(new DateOnly(2026, 6, 19), result.Slices[^1].From);
        Assert.Equal(100m, result.Slices[^1].Ordinary);
        Assert.Equal(300m, result.Slices[^1].OneOff);
        Assert.Equal(800m, result.Slices[^2].Ordinary);

        Assert.Equal(["Rent", "Groceries"], result.TopCategories.Select(c => c.Name));
        Assert.Equal(100m, result.TopCategories[1].Amount);
    }

    [Fact]
    public async Task AnOpeningBalance_IsNotSpending_AndDoesNotStartTheHistory()
    {
        var investment = (await _categoryService.EnsureFixedCategoriesAsync())[0].Id;
        var home = (await _categoryService.CreateCategoryAsync("Home")).Id;
        await _entryService.AddEntryAsync(new EntryDraft
        {
            Date = Today.AddYears(-5), Amount = 50_000m, Type = EntryType.Expense, CategoryId = investment, IsOpeningBalance = true,
        });
        await Spend(home, Today, 1500m);

        var result = await _sut.CalculateTargetAsync(6);

        Assert.True(result.IsShortHistory);
        Assert.Equal(1500m, result.MonthlyAverage);
        Assert.Equal(0m, result.PortfolioAmount);
    }

    [Fact]
    public async Task DebtRepayments_CountInTheAverageMonth_WhileInvestingIsLeftOut()
    {
        // A repayment must still be paid in an emergency; money put into Investment can stop.
        var builtIns = await _categoryService.EnsureFixedCategoriesAsync();
        var home = await LongHistoryAsync();
        var loan = await _db.Debts.AddDebtAsync("Car loan", 8_000m, Today.AddYears(-2), 6m);
        for (var month = 0; month < 12; month++)
        {
            await Spend(home, Today.AddMonths(-month), 1_000m);
            await _entryService.AddEntryAsync(new EntryDraft
            {
                Date = Today.AddMonths(-month), Amount = 250m, Type = EntryType.Expense, CategoryId = builtIns[2].Id, SubcategoryId = loan.Id,
            });
            await Spend(builtIns[0].Id, Today.AddMonths(-month), 400m);
        }

        // Borrowing on the debt is income: not spending, and not in the fund.
        await _entryService.AddEntryAsync(new EntryDraft
        {
            Date = Today.AddDays(-3), Amount = 2_000m, Type = EntryType.Income, CategoryId = builtIns[2].Id, SubcategoryId = loan.Id,
        });

        var result = await _sut.CalculateTargetAsync(6);

        Assert.Equal(1_250m, result.MonthlyAverage);
        Assert.Equal(4_800m, result.PortfolioAmount);
        Assert.Contains(result.TopCategories, c => c.Name == "Debt" && c.Amount == 3_000m);
    }

    [Fact]
    public async Task WithNothingSpent_TheTargetIsZero()
    {
        var result = await _sut.CalculateTargetAsync(6);

        Assert.Equal(0m, result.TargetAmount);
        Assert.Equal(0m, result.MonthlyAverage);
        Assert.False(result.IsShortHistory);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(25)]
    public async Task CalculateTargetAsync_WithMonthsOutOfRange_IsAUserError(int months)
    {
        await Assert.ThrowsAsync<UserErrorException>(() => _sut.CalculateTargetAsync(months));
    }

    [Fact]
    public async Task Choices_DefaultToSixMonthsWithoutOneOffs_AndAreRememberedTogether()
    {
        Assert.Equal(6, await _sut.GetConfiguredMonthsAsync());
        Assert.False(await _sut.GetIncludeOneOffsAsync());

        await _sut.SaveChoicesAsync(9, includeOneOffs: true);

        Assert.Equal(9, await _sut.GetConfiguredMonthsAsync());
        Assert.True(await _sut.GetIncludeOneOffsAsync());
        await Assert.ThrowsAsync<UserErrorException>(() => _sut.SaveChoicesAsync(0, includeOneOffs: false));
    }
}
