using Saldo.Core.Dtos;
using Saldo.Core.Entities;
using Saldo.Core.Enums;
using Saldo.Core.Services;
using Saldo.Core.Tests.TestSupport;

namespace Saldo.Core.Tests;

public class DebtServiceTests : IDisposable
{
    private static readonly DateOnly Today = new(2026, 6, 15);

    private readonly SqliteTestDatabase _db = new();
    private readonly DebtService _sut;
    private readonly EntryService _entries;

    public DebtServiceTests()
    {
        _db.Clock.Today = Today;
        _sut = _db.Debts;
        _entries = _db.Entries;
    }

    public void Dispose()
    {
        _db.Dispose();
        GC.SuppressFinalize(this);
    }

    private async Task<int> DebtCategoryIdAsync() => (await _db.Categories.EnsureFixedCategoriesAsync())[2].Id;

    private async Task<Subcategory> DebtAsync(string name, decimal owed, DateOnly since, decimal? rate = null)
    {
        await DebtCategoryIdAsync();
        return await _sut.AddDebtAsync(name, owed, since, rate);
    }

    private async Task Repay(Subcategory debt, DateOnly date, decimal amount) =>
        await _entries.AddEntryAsync(new EntryDraft { Date = date, Amount = amount, Type = EntryType.Expense, CategoryId = debt.CategoryId, SubcategoryId = debt.Id });

    private async Task Borrow(Subcategory debt, DateOnly date, decimal amount) =>
        await _entries.AddEntryAsync(new EntryDraft { Date = date, Amount = amount, Type = EntryType.Income, CategoryId = debt.CategoryId, SubcategoryId = debt.Id });

    [Fact]
    public async Task OwedNow_IsTheLatestBalance_LessRepaidPlusBorrowedSince_AndCostIsInterestAndFees()
    {
        var car = await DebtAsync("Car loan", 10_000m, new DateOnly(2026, 1, 1), 6m);
        await Repay(car, new DateOnly(2026, 2, 1), 500m);
        await Repay(car, new DateOnly(2026, 3, 1), 500m);
        await Borrow(car, new DateOnly(2026, 3, 15), 1_000m);

        // The lender's statement: 10.000 − 1.000 + 1.000 would be 10.000; it says 10.100.
        await _sut.AddBalanceAsync(car.Id, new DateOnly(2026, 4, 1), 10_100m);
        await Repay(car, new DateOnly(2026, 5, 1), 500m);

        var debt = (await _sut.GetOverviewAsync()).Debts.Single();

        Assert.Equal(9_600m, debt.Owed);
        Assert.Equal(1_500m, debt.Repaid);
        Assert.Equal(1_000m, debt.Borrowed);
        Assert.Equal(500m, debt.NetRepaid);
        Assert.Equal(100m, debt.Cost);
        Assert.Equal(6m, debt.YearlyRate);
        Assert.Equal(new DateOnly(2026, 1, 1), debt.FirstBalanceDate);
        Assert.False(debt.IsPaidOff);
    }

    [Fact]
    public async Task CostSoFar_IsZero_WhenTheStatementMatchesTheRepayments_AndNegativeWhenTheLenderForgaveSome()
    {
        var loan = await DebtAsync("Loan", 1_000m, new DateOnly(2026, 1, 1));
        await Repay(loan, new DateOnly(2026, 2, 1), 100m);
        await _sut.AddBalanceAsync(loan.Id, new DateOnly(2026, 3, 1), 900m);

        Assert.Equal(0m, (await _sut.GetOverviewAsync()).Debts[0].Cost);

        await _sut.AddBalanceAsync(loan.Id, new DateOnly(2026, 4, 1), 850m);
        Assert.Equal(-50m, (await _sut.GetOverviewAsync()).Debts[0].Cost);
    }

    [Fact]
    public async Task ARepaymentOnTheDayOfABalanceUpdate_IsAlreadyInIt()
    {
        var loan = await DebtAsync("Loan", 1_000m, new DateOnly(2026, 1, 1));
        await Repay(loan, new DateOnly(2026, 1, 1), 100m);
        await Repay(loan, new DateOnly(2026, 2, 1), 100m);

        var debt = (await _sut.GetOverviewAsync()).Debts.Single();

        Assert.Equal(900m, debt.Owed);
        Assert.Equal(100m, debt.Repaid);
        Assert.Equal(0m, debt.Cost);
    }

    [Fact]
    public async Task EntriesAndBalanceUpdatesDatedAhead_AreNotCountedUntilTheirDay()
    {
        var loan = await DebtAsync("Loan", 1_000m, new DateOnly(2026, 1, 1));
        await Repay(loan, Today.AddDays(5), 300m);
        await _sut.AddBalanceAsync(loan.Id, Today.AddDays(10), 650m);

        var now = (await _sut.GetOverviewAsync()).Debts.Single();
        Assert.Equal(1_000m, now.Owed);
        Assert.Equal(0m, now.Repaid);
        Assert.Equal(new DateOnly(2026, 1, 1), now.LatestBalanceDate);

        _db.Clock.Today = Today.AddDays(10);
        var later = (await _sut.GetOverviewAsync()).Debts.Single();
        Assert.Equal(650m, later.Owed);
        Assert.Equal(300m, later.Repaid);
        Assert.Equal(-50m, later.Cost);
    }

    [Fact]
    public async Task ADebtRepaidInFull_IsPaidOff_AndOverpayingIsNotOwedBelowZero_NorCountedAsInterest()
    {
        var loan = await DebtAsync("Laptop", 1_000m, new DateOnly(2026, 1, 1));
        await Repay(loan, new DateOnly(2026, 2, 1), 1_200m);

        var overview = await _sut.GetOverviewAsync();
        var debt = overview.Debts.Single();

        Assert.True(debt.IsPaidOff);
        Assert.True(overview.IsPaidOff);
        Assert.Equal(0m, debt.Owed);
        Assert.Equal(0m, debt.Cost);
        Assert.All(overview.History, p => Assert.True(p.Owed >= 0m));
    }

    [Fact]
    public async Task SeveralDebts_AddUp_EachFromItsOwnFirstBalanceUpdate()
    {
        var student = await DebtAsync("Student loan", 20_000m, new DateOnly(2025, 1, 1), 2.5m);
        var car = await DebtAsync("Car loan", 8_000m, new DateOnly(2026, 3, 1), 7m);
        await Repay(student, new DateOnly(2026, 2, 1), 200m);
        await Repay(car, new DateOnly(2026, 4, 1), 300m);

        var all = await _sut.GetOverviewAsync();

        Assert.Equal(["Car loan", "Student loan"], all.Debts.Select(d => d.Name));
        Assert.Equal(19_800m + 7_700m, all.Owed);
        Assert.Equal(500m, all.Repaid);
        Assert.Equal(0m, all.Cost);
        Assert.Equal(new DateOnly(2025, 1, 1), all.FirstBalanceDate);

        // History: the student loan alone until the car loan begins, then both; today last.
        Assert.Equal(20_000m, all.History[0].Owed);
        Assert.Equal(19_800m, all.History.Single(p => p.Date == new DateOnly(2026, 2, 1)).Owed);
        Assert.Equal(27_800m, all.History.Single(p => p.Date == new DateOnly(2026, 3, 1)).Owed);
        Assert.Equal(new OwedPoint(Today, 27_500m), all.History[^1]);

        var one = await _sut.GetOverviewAsync(car.Id);
        Assert.Equal("Car loan", one.Debts.Single().Name);
        Assert.Equal(7_700m, one.Owed);
        Assert.Equal(new DateOnly(2026, 3, 1), one.History[0].Date);
    }

    [Fact]
    public async Task TheMonthlyRepayment_IsAveragedOverTheLastYear_OrSinceTheFirstRepayment()
    {
        var mortgage = await DebtAsync("Mortgage", 200_000m, new DateOnly(2020, 1, 1), 3.8m);
        for (var month = 0; month < 24; month++)
        {
            await Repay(mortgage, Today.AddMonths(-month), month < 12 ? 900m : 500m);
        }

        var car = await DebtAsync("Car loan", 8_000m, Today.AddMonths(-4));
        await Repay(car, Today.AddDays(-60), 250m);
        await Repay(car, Today.AddDays(-30), 250m);
        await Borrow(car, Today.AddDays(-20), 4_000m);

        var debts = (await _sut.GetOverviewAsync()).Debts;

        Assert.Equal(900m, debts.Single(d => d.Name == "Mortgage").AverageMonthlyRepayment);

        // Two repayments over the two months since the first; borrowing is not a habit to project.
        var carDebt = debts.Single(d => d.Name == "Car loan");
        Assert.Equal(250m, Math.Round(carDebt.AverageMonthlyRepayment / 10m) * 10m);
        Assert.InRange(carDebt.RepaymentMonths, 1.9m, 2.1m);
    }

    [Fact]
    public async Task AnEntryInDebt_MustSayWhichDebt()
    {
        var debtCategory = await DebtCategoryIdAsync();

        var error = await Assert.ThrowsAsync<UserErrorException>(() => _entries.AddEntryAsync(
            new EntryDraft { Date = Today, Amount = 100m, Type = EntryType.Expense, CategoryId = debtCategory }));
        Assert.Contains("which debt", error.Message);
    }

    [Fact]
    public async Task EntriesInDebtWithNoDebt_FromBeforeItWasBuiltIn_AreCountedAsUnassigned()
    {
        var debtCategory = await DebtCategoryIdAsync();
        await DebtAsync("Loan", 1_000m, new DateOnly(2026, 1, 1));
        await using (var context = _db.ContextFactory.CreateDbContext())
        {
            context.Entries.Add(new Entry { Date = Today, Amount = 50m, Type = EntryType.Expense, CategoryId = debtCategory });
            await context.SaveChangesAsync();
        }

        var overview = await _sut.GetOverviewAsync();

        Assert.Equal(1, overview.UnassignedEntries);
        Assert.Equal(1_000m, overview.Owed);
    }

    [Fact]
    public async Task ADebtOpeningBalance_IsNotOffered_ADebtStartsWithItsBalanceUpdate()
    {
        var loan = await DebtAsync("Loan", 1_000m, new DateOnly(2026, 1, 1));

        var entry = await _entries.AddEntryAsync(new EntryDraft
        {
            Date = Today, Amount = 100m, Type = EntryType.Expense, CategoryId = loan.CategoryId, SubcategoryId = loan.Id, IsOpeningBalance = true,
        });

        Assert.False(entry.IsOpeningBalance);
        Assert.Equal(900m, (await _sut.GetOverviewAsync()).Owed);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(30.01)]
    public async Task ARateOutsideZeroToThirty_IsRefused_AndNothingIsMade(double rate)
    {
        await DebtCategoryIdAsync();

        await Assert.ThrowsAsync<UserErrorException>(() => _sut.AddDebtAsync("Loan", 1_000m, Today, (decimal)rate));
        await Assert.ThrowsAsync<UserErrorException>(() => _sut.AddDebtAsync("Loan", 0m, Today, 5m));

        Assert.Empty((await _sut.GetOverviewAsync()).Debts);
    }

    [Fact]
    public async Task UpdateDebt_RenamesAndSetsTheRate()
    {
        var loan = await DebtAsync("Loan", 1_000m, Today, 4m);

        await _sut.UpdateDebtAsync(loan.Id, "Car loan", 4.25m);
        Assert.Equal(("Car loan", (decimal?)4.25m), (await _sut.GetOverviewAsync()).Debts.Select(d => (d.Name, d.YearlyRate)).Single());

        await _sut.UpdateDebtAsync(loan.Id, "Car loan", null);
        Assert.Null((await _sut.GetOverviewAsync()).Debts.Single().YearlyRate);
    }

    [Fact]
    public async Task UndoAddDebt_RemovesTheDebtAndItsBalanceUpdate()
    {
        var loan = await DebtAsync("Loan", 1_000m, Today);

        await _sut.UndoAddDebtAsync(loan.Id);

        Assert.Empty((await _sut.GetOverviewAsync()).Debts);
        Assert.Empty(await _sut.GetBalancesAsync());
    }

    [Fact]
    public async Task ABalanceUpdateOnTheSameDate_ReplacesTheOld_AndUndoPutsItBack()
    {
        var loan = await DebtAsync("Loan", 1_000m, new DateOnly(2026, 1, 1));

        var saved = await _sut.AddBalanceAsync(loan.Id, new DateOnly(2026, 1, 1), 1_050m, "with the fee");
        Assert.True(saved.ReplacedExisting);
        Assert.Equal(1_050m, (await _sut.GetOverviewAsync()).Owed);

        await _sut.UndoBalanceSaveAsync(saved);
        var balance = Assert.Single(await _sut.GetBalancesAsync(loan.Id));
        Assert.Equal(1_000m, balance.Value);
        Assert.Null(balance.Notes);
    }

    [Fact]
    public async Task BalanceUpdates_StayOffTheInvestmentsPage_AndValuationsOffDebt()
    {
        var loan = await DebtAsync("Loan", 1_000m, new DateOnly(2026, 1, 1));

        var investments = await _db.Investments.GetPortfolioOverviewAsync(null);
        Assert.Empty(investments.Holdings);
        Assert.Empty(await _db.Investments.GetAllValuationsAsync(null));
        await Assert.ThrowsAsync<UserErrorException>(() => _db.Investments.AddValuationAsync(loan.CategoryId, loan.Id, Today, 5m));

        var investment = (await _db.Categories.EnsureFixedCategoriesAsync())[0];
        await Assert.ThrowsAsync<UserErrorException>(() => _sut.AddBalanceAsync(investment.Id, Today, 5m));
    }

    [Fact]
    public async Task TheSameDayIndex_KeepsOneBalanceUpdatePerDebtPerDay_AcrossCategories()
    {
        var a = await DebtAsync("A", 1_000m, Today);
        var b = await DebtAsync("B", 2_000m, Today);
        var investment = (await _db.Categories.EnsureFixedCategoriesAsync())[0].Id;
        await _db.Investments.AddValuationAsync(investment, null, Today, 300m);

        var other = await _sut.AddBalanceAsync(b.Id, Today.AddDays(1), 2_100m);
        await Assert.ThrowsAsync<UserErrorException>(() => _sut.UpdateBalanceAsync(other.ValuationId, b.Id, Today, 1m));

        Assert.Equal(3_000m, (await _sut.GetOverviewAsync()).Owed);
        Assert.Single(await _sut.GetBalancesAsync(a.Id));
        Assert.Equal(2, (await _sut.GetBalancesAsync(b.Id)).Count);
    }
}
