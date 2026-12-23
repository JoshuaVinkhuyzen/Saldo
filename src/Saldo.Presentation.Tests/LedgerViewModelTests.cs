using Saldo.Core.Enums;
using Saldo.Presentation.Tests.TestSupport;
using Saldo.Presentation.ViewModels;

namespace Saldo.Presentation.Tests;

/// <summary>The Ledger's three figures — Income, Expense, Left over — and what they count.</summary>
public class LedgerViewModelTests : ViewModelTest
{
    private LedgerViewModel Ledger() =>
        new(Db.Entries, Db.Categories, Db.Analytics, Db.StartingBalance, Db.BalanceChecks, Dialogs, Db.Settings, Format, Clock);

    [Fact]
    public async Task Totals_LeaveOpeningBalancesOut_ThoughTheirRowIsShown()
    {
        var salary = await CategoryAsync("Salary");
        var food = await CategoryAsync("Food");
        var investment = await InvestmentCategoryAsync();
        await EntryAsync(salary, 2500m, EntryType.Income);
        await EntryAsync(food, 100m);
        await EntryAsync(investment, 5000m, openingBalance: true);
        var ledger = Ledger();

        await ledger.ActivateAsync();

        // Money that was already there is neither earned nor spent this month.
        Assert.Equal(2500m, ledger.TotalIncome);
        Assert.Equal(100m, ledger.TotalExpense);
        Assert.Equal(2400m, ledger.Net);
        Assert.Equal(3, ledger.Entries.Count);
        Assert.Contains(ledger.Entries, row => row.Source.IsOpeningBalance);
    }

    [Fact]
    public async Task Totals_FollowTheFilter()
    {
        var salary = await CategoryAsync("Salary");
        var food = await CategoryAsync("Food");
        var rent = await CategoryAsync("Rent");
        await EntryAsync(salary, 2500m, EntryType.Income);
        await EntryAsync(food, 100m);
        await EntryAsync(food, 40m);
        await EntryAsync(rent, 800m);
        var ledger = Ledger();
        await ledger.ActivateAsync();
        Assert.Equal(940m, ledger.TotalExpense);

        // Clicking a category in the table shows that category alone.
        var aFoodRow = ledger.Entries.First(row => row.Source.CategoryId == food.Id);
        await ledger.FilterByCategoryCommand.ExecuteAsync(aFoodRow);

        Assert.True(ledger.HasFilter);
        Assert.Equal(2, ledger.Entries.Count);
        Assert.Equal(0m, ledger.TotalIncome);
        Assert.Equal(140m, ledger.TotalExpense);
        Assert.Equal(-140m, ledger.Net);
        Assert.True(ledger.NetIsNegative);
    }

    [Fact]
    public async Task ClearingTheFilter_BringsTheWholePeriodBack()
    {
        var salary = await CategoryAsync("Salary");
        var food = await CategoryAsync("Food");
        await EntryAsync(salary, 2500m, EntryType.Income);
        await EntryAsync(food, 100m);
        var ledger = Ledger();
        await ledger.ActivateAsync();
        await ledger.FilterByCategoryCommand.ExecuteAsync(ledger.Entries.First(row => row.Source.CategoryId == food.Id));

        await ledger.ClearFilterCommand.ExecuteAsync(null);

        Assert.False(ledger.HasFilter);
        Assert.Equal(2500m, ledger.TotalIncome);
        Assert.Equal(100m, ledger.TotalExpense);
        Assert.Equal(2400m, ledger.Net);
    }
}
