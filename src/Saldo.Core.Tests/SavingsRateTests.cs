using Saldo.Core.Dtos;
using Saldo.Core.Enums;
using Saldo.Core.Services;
using Saldo.Core.Tests.TestSupport;

namespace Saldo.Core.Tests;

/// <summary>
/// The rate on savings, which is for looking ahead only, and the projection to the emergency
/// fund's target: what is saved, growing at that rate and by the average monthly left over.
/// </summary>
public class SavingsRateTests : IDisposable
{
    private static readonly DateOnly Today = new(2026, 7, 19);

    private readonly SqliteTestDatabase _db = new();

    public SavingsRateTests() => _db.Clock.Today = Today;

    public void Dispose()
    {
        _db.Dispose();
        GC.SuppressFinalize(this);
    }

    // ---- the rate -----------------------------------------------------------------------------

    [Fact]
    public async Task ThereIsNoRate_UntilOneIsGiven()
    {
        Assert.Null(await _db.EmergencyFund.GetSavingsRateAsync());
    }

    [Fact]
    public async Task TheRate_IsRemembered_ToTwoDecimals_AndCanBeForgotten()
    {
        var stored = await _db.EmergencyFund.SaveSavingsRateAsync(2.505m);

        Assert.Equal(new YearlyRate(2.51m), stored);
        Assert.Equal(new YearlyRate(2.51m), await _db.EmergencyFund.GetSavingsRateAsync());
        Assert.Equal("2.51", await _db.Settings.GetAsync(SettingKeys.SavingsRate));

        Assert.Null(await _db.EmergencyFund.SaveSavingsRateAsync(null));
        Assert.Null(await _db.EmergencyFund.GetSavingsRateAsync());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(30)]
    public async Task TheRate_MayBeAnythingFromZeroTo30(decimal percent)
    {
        Assert.Equal(new YearlyRate(percent), await _db.EmergencyFund.SaveSavingsRateAsync(percent));
    }

    [Theory]
    [InlineData(-0.01)]
    [InlineData(30.01)]
    public async Task ARateOutsideTheBounds_IsRefused_AndTheOldOneKept(decimal percent)
    {
        await _db.EmergencyFund.SaveSavingsRateAsync(2m);

        await Assert.ThrowsAsync<UserErrorException>(() => _db.EmergencyFund.SaveSavingsRateAsync(percent));

        Assert.Equal(new YearlyRate(2m), await _db.EmergencyFund.GetSavingsRateAsync());
    }

    [Fact]
    public async Task AStoredRateThatCannotBeRead_IsNoRate()
    {
        await _db.Settings.SetAsync(SettingKeys.SavingsRate, "lots");
        Assert.Null(await _db.EmergencyFund.GetSavingsRateAsync());

        await _db.Settings.SetAsync(SettingKeys.SavingsRate, "45");
        Assert.Null(await _db.EmergencyFund.GetSavingsRateAsync());
    }

    // ---- the monthly left over ----------------------------------------------------------------

    [Fact]
    public async Task TheLeftOver_IsIncomeMinusEveryExpense_OverTheFundsLookBack()
    {
        var salary = (await _db.Categories.CreateCategoryAsync("Salary")).Id;
        var home = (await _db.Categories.CreateCategoryAsync("Home")).Id;
        var investment = (await _db.Categories.EnsureFixedCategoriesAsync()).Single(c => c.PortfolioCategory == PortfolioCategory.Investment).Id;

        // Before the look-back: not counted.
        await Add(salary, Today.AddMonths(-20), 99_000m, EntryType.Income);
        for (var monthsAgo = 0; monthsAgo < 12; monthsAgo++)
        {
            var date = Today.AddMonths(-monthsAgo).AddDays(-3);
            await Add(salary, date, 3000m, EntryType.Income);
            await Add(home, date, 1500m, EntryType.Expense);
            await Add(investment, date, 500m, EntryType.Expense);
        }

        // An opening balance is money that was already there: not left over.
        await Add(investment, Today.AddMonths(-1), 20_000m, EntryType.Expense, openingBalance: true);

        var fund = await _db.EmergencyFund.CalculateTargetAsync(6);

        Assert.Equal(1000m, fund.MonthlyLeftOver);
    }

    [Fact]
    public async Task TheLeftOver_IsBelowZero_WhenMoreWentOut()
    {
        var home = (await _db.Categories.CreateCategoryAsync("Home")).Id;
        await Add(home, Today.AddYears(-2), 1m, EntryType.Expense);
        await Add(home, Today.AddMonths(-1), 1200m, EntryType.Expense);

        var fund = await _db.EmergencyFund.CalculateTargetAsync(6);

        Assert.Equal(-100m, fund.MonthlyLeftOver);
    }

    private Task<Entities.Entry> Add(int categoryId, DateOnly date, decimal amount, EntryType type, bool openingBalance = false) =>
        _db.Entries.AddEntryAsync(new EntryDraft { Date = date, Amount = amount, Type = type, CategoryId = categoryId, IsOpeningBalance = openingBalance });

    // ---- the projection -----------------------------------------------------------------------

    [Fact]
    public void WithoutARate_ItIsTheLeftOverAlone()
    {
        // 6.000 to go at 1.000 a month: six months.
        var projection = SavingsProjector.ToTarget(Today, 3000m, 9000m, 1000m, null);

        Assert.Equal(SavingsPace.Reached, projection.Pace);
        Assert.Equal(6, projection.Months);
        Assert.Equal(Today.AddMonths(6), projection.ReachedOn);
        Assert.Equal(0m, projection.YearlyInterest);
    }

    [Fact]
    public void ARate_GetsThereSooner_AndEarnsAYearsInterest()
    {
        var without = SavingsProjector.ToTarget(Today, 16_400m, 30_000m, 500m, null);
        var with = SavingsProjector.ToTarget(Today, 16_400m, 30_000m, 500m, new YearlyRate(2.5m));

        Assert.Equal(SavingsPace.Reached, with.Pace);
        Assert.True(with.Months < without.Months);

        // At 2,5 % this earns about 410 a year.
        Assert.Equal(410m, with.YearlyInterest);
    }

    [Fact]
    public void InterestAlone_CanGetThere_WithNothingLeftOver()
    {
        // 10.000 at 10 % a year, nothing left over: about 11.000 a year on (a cent short, rounded month by month).
        var projection = SavingsProjector.ToTarget(Today, 10_000m, 10_990m, 0m, new YearlyRate(10m));

        Assert.Equal(SavingsPace.Reached, projection.Pace);
        Assert.Equal(12, projection.Months);
    }

    [Fact]
    public void AlreadyThere_SaysNothingAboutWhen()
    {
        var projection = SavingsProjector.ToTarget(Today, 9000m, 9000m, 1000m, new YearlyRate(2m));

        Assert.Equal(SavingsPace.AlreadyReached, projection.Pace);
        Assert.Null(projection.ReachedOn);
        Assert.Equal(180m, projection.YearlyInterest);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-200)]
    public void NothingLeftOver_AndNoRate_NeverGetsThere(decimal leftOver)
    {
        var projection = SavingsProjector.ToTarget(Today, 3000m, 9000m, leftOver, null);

        Assert.Equal(SavingsPace.NotGrowing, projection.Pace);
        Assert.Null(projection.ReachedOn);
    }

    [Fact]
    public void MoreGoingOut_ThanTheInterestBringsIn_NeverGetsThere()
    {
        // 2 % on 3.000 is about 5 a month; 50 a month goes out.
        var projection = SavingsProjector.ToTarget(Today, 3000m, 9000m, -50m, new YearlyRate(2m));

        Assert.Equal(SavingsPace.NotGrowing, projection.Pace);
    }

    [Fact]
    public void ACrawl_IsNotWithin50Years()
    {
        var projection = SavingsProjector.ToTarget(Today, 0m, 1_000_000m, 1m, null);

        Assert.Equal(SavingsPace.TooLong, projection.Pace);
        Assert.Null(projection.ReachedOn);
    }

    [Fact]
    public void YearlyRate_ChecksTheSavingsBounds()
    {
        Assert.Null(YearlyRate.CheckedSavingsRate(null));
        Assert.Equal(2.5m, YearlyRate.CheckedSavingsRate(2.5m));
        Assert.Throws<UserErrorException>(() => YearlyRate.CheckedSavingsRate(31m));
        Assert.Throws<UserErrorException>(() => YearlyRate.CheckedSavingsRate(-1m));
    }
}
