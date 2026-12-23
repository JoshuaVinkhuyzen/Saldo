using Saldo.Core.Analytics;
using Saldo.Core.Enums;
using Saldo.Presentation.Messages;
using Saldo.Presentation.Tests.TestSupport;
using Saldo.Presentation.ViewModels;

namespace Saldo.Presentation.Tests;

/// <summary>
/// The Analytics page: a pivot of categories against time in signed cash flow, its drill-down to
/// subcategories and through to the Ledger, and the charts that Year and Group by drive with it.
/// </summary>
public class AnalyticsViewModelTests : ViewModelTest
{
    private static readonly DateOnly January = new(2026, 1, 10);
    private static readonly DateOnly February = new(2026, 2, 10);

    private AnalyticsViewModel Page() => new(Db.Analytics, Format, Clock);

    private async Task<AnalyticsViewModel> ShownPageAsync()
    {
        var page = Page();
        await page.ActivateAsync();
        return page;
    }

    private static PivotRowViewModel Row(AnalyticsViewModel page, string name) => page.Rows.Single(r => r.Name == name);

    private string Money(decimal amount) => Format.FormatMoney(amount);

    /// <summary>Salary coming in and food going out, in January and February of this year.</summary>
    private async Task SalaryAndFoodAsync()
    {
        var salary = await CategoryAsync("Salary");
        var food = await CategoryAsync("Food");
        await EntryAsync(salary, 2500m, EntryType.Income, January);
        await EntryAsync(salary, 2600m, EntryType.Income, February);
        await EntryAsync(food, 100m, date: January);
        await EntryAsync(food, 40m, date: February);
    }

    /// <summary>Waits for a reload the page starts by itself a moment later (a debounced choice, a change on screen).</summary>
    private static Task ReloadedAsync(AnalyticsViewModel page, Func<bool> condition, string what) =>
        Until.TrueAsync(page, () => !page.IsLoading && condition(), what);

    // ---- the pivot -----------------------------------------------------------------------------

    [Fact]
    public async Task ThePivot_HasCategoriesDown_MonthsAcross_AndSignedAmountsInTheCells()
    {
        await SalaryAndFoodAsync();

        var page = await ShownPageAsync();

        Assert.Null(page.ErrorMessage);
        Assert.Equal(2026, page.SelectedYear);
        Assert.Equal(TimeGranularity.Month, page.Columns);
        Assert.Equal(["Jan", "Feb"], page.ColumnHeaders);

        // By name, and income above zero, expense below: the spreadsheet this replaces did the same.
        Assert.Equal(["Food", "Salary"], page.Rows.Select(r => r.Name));
        Assert.Equal([Money(-100m), Money(-40m)], Row(page, "Food").Cells.Select(c => c.Full));
        Assert.Equal(Money(-140m), Row(page, "Food").Total.Full);
        Assert.Equal([Money(2500m), Money(2600m)], Row(page, "Salary").Cells.Select(c => c.Full));
        Assert.True(Row(page, "Salary").Total.IsPositive);
        Assert.False(Row(page, "Food").Total.IsPositive);

        // The totals row is net per column, and the corner everything together.
        Assert.Equal([Money(2400m), Money(2560m)], page.ColumnTotals.Select(c => c.Full));
        Assert.Equal(Money(4960m), page.GrandTotalCell.Full);
        Assert.Equal(Money(4960m), page.GrandTotal);
        Assert.True(page.HasRows);
    }

    [Fact]
    public async Task AnEmptyCell_IsBlank_WhileAZeroTotal_IsWritten()
    {
        var food = await CategoryAsync("Food");
        var gifts = await CategoryAsync("Gifts");
        await EntryAsync(food, 100m, date: January);
        await EntryAsync(gifts, 30m, date: February);
        await EntryAsync(gifts, 30m, EntryType.Income, February);

        var page = await ShownPageAsync();

        // Food had nothing in February: an empty cell, not "€ 0,00" in every gap.
        Assert.Equal(string.Empty, Row(page, "Food").Cells[1].Full);
        Assert.Null(Row(page, "Food").Cells[1].Exact);

        // Gifts came out even: that is a figure, and is said.
        Assert.Equal(Money(0m), Row(page, "Gifts").Total.Full);
    }

    [Fact]
    public async Task OpeningBalances_AreLeftOutOfThePivot_AndOfTheYears()
    {
        await SalaryAndFoodAsync();
        var investment = await InvestmentCategoryAsync();
        await EntryAsync(investment, 5000m, date: January, openingBalance: true);

        // An opening balance alone does not make a year with data either.
        await EntryAsync(investment, 9000m, date: new DateOnly(2020, 3, 1), openingBalance: true);

        var page = await ShownPageAsync();

        Assert.DoesNotContain(page.Rows, r => r.CategoryId == investment.Id);
        Assert.Equal(Money(4960m), page.GrandTotal);
        Assert.Equal(["All years", "2026"], page.YearOptions.Select(o => o.Label));
    }

    [Fact]
    public async Task AnInvestmentThatIsNotAnOpeningBalance_IsCashFlowLikeAnyOther()
    {
        var investment = await InvestmentCategoryAsync();
        await EntryAsync(investment, 300m, date: January);

        var page = await ShownPageAsync();

        Assert.Equal(Money(-300m), Row(page, investment.Name).Total.Full);
    }

    [Fact]
    public async Task ThePage_OpensOnThisYear_OrTheLatestBeforeIt_NotOnAYearAhead()
    {
        var food = await CategoryAsync("Food");
        await EntryAsync(food, 10m, date: new DateOnly(2024, 5, 1));

        // Mistyped into 2031: a page opened on an almost empty year would be no help.
        await EntryAsync(food, 10m, date: new DateOnly(2031, 5, 1));

        var page = await ShownPageAsync();

        Assert.Equal(2024, page.SelectedYear);
        Assert.Equal(2024, page.SelectedYearOption?.Year);
        Assert.Equal(["All years", "2031", "2024"], page.YearOptions.Select(o => o.Label));
    }

    [Fact]
    public async Task AnEmptyLedger_ShowsNoRows_AndNoCharts()
    {
        var page = await ShownPageAsync();

        Assert.Null(page.ErrorMessage);
        Assert.False(page.HasRows);
        Assert.Empty(page.ColumnHeaders);
        Assert.False(page.CashFlow.HasData);
        Assert.False(page.ExpensePie.HasData);
        Assert.False(page.IncomePie.HasData);
        Assert.Empty(page.CategoryCharts);
    }

    // ---- Year and Group by ---------------------------------------------------------------------

    [Theory]
    [InlineData(TimeGranularity.Quarter, new[] { "Q1", "Q2" })]
    [InlineData(TimeGranularity.Week, new[] { "W02", "W25" })]
    public async Task GroupBy_ChangesTheColumns(TimeGranularity columns, string[] headers)
    {
        var food = await CategoryAsync("Food");
        await EntryAsync(food, 10m, date: new DateOnly(2026, 1, 6));
        await EntryAsync(food, 20m, date: Today);
        var page = await ShownPageAsync();

        page.Columns = columns;

        await ReloadedAsync(page, () => page.ColumnHeaders.SequenceEqual(headers), $"columns {string.Join(", ", headers)}");
        Assert.Equal([Money(-10m), Money(-20m)], Row(page, "Food").Cells.Select(c => c.Full));
    }

    [Fact]
    public async Task AllYears_ShowsYearColumns_AndHidesGroupBy_AndASingleYearBringsTheChoiceBack()
    {
        var food = await CategoryAsync("Food");
        await EntryAsync(food, 10m, date: new DateOnly(2025, 3, 1));
        await EntryAsync(food, 20m, date: January);
        var page = await ShownPageAsync();
        page.Columns = TimeGranularity.Quarter;
        await ReloadedAsync(page, () => page.ColumnHeaders.SequenceEqual(["Q1"]), "quarter columns");

        page.SelectedYearOption = page.YearOptions[0];

        await ReloadedAsync(page, () => page.ColumnHeaders.SequenceEqual(["2025", "2026"]), "a column per year");
        Assert.Null(page.SelectedYear);
        Assert.Equal(TimeGranularity.Year, page.Columns);
        Assert.False(page.ShowColumnsPicker);
        Assert.Equal("All years, per year", page.ScopeLabel);
        Assert.Equal("All years", page.YearLabel);

        page.SelectedYear = 2025;

        // Quarters, as last chosen inside a year: not months, and not years.
        await ReloadedAsync(page, () => page.ColumnHeaders.SequenceEqual(["Q1"]) && page.Rows.Single().Total.Full == Money(-10m), "2025 in quarters");
        Assert.Equal(TimeGranularity.Quarter, page.Columns);
        Assert.True(page.ShowColumnsPicker);
        Assert.Equal("2025, per quarter", page.ScopeLabel);
    }

    [Fact]
    public async Task AnotherYear_ShowsOnlyItsOwnMonths_WithoutTheYearOnEachLabel()
    {
        var food = await CategoryAsync("Food");
        await EntryAsync(food, 10m, date: new DateOnly(2025, 12, 1));
        await EntryAsync(food, 20m, date: January);
        var page = await ShownPageAsync();

        Assert.Equal(["Jan"], page.ColumnHeaders);
        page.SelectedYear = 2025;
        await ReloadedAsync(page, () => page.ColumnHeaders.SequenceEqual(["Dec"]), "December 2025 alone");
    }

    [Fact]
    public async Task WeekColumns_AreCutAtTheEndsOfTheCalendarYear()
    {
        // 1 January 2025 is a Wednesday, so its ISO week began on 30 December 2024; and
        // 31 December 2025 already lies in ISO week 1 of 2026.
        var food = await CategoryAsync("Food");
        await EntryAsync(food, 10m, date: new DateOnly(2025, 1, 1));
        await EntryAsync(food, 20m, date: new DateOnly(2025, 12, 31));
        var page = await ShownPageAsync();
        page.Columns = TimeGranularity.Week;
        await ReloadedAsync(page, () => page.ColumnHeaders.Contains("W01"), "week columns");

        var drills = new List<DrillDownRequest>();
        page.DrillDownRequested += (_, request) => drills.Add(request);
        var row = Row(page, "Food");
        page.RequestDrillDown(row, 0);
        page.RequestDrillDown(row, 1);

        // The other year's week says so; every column spans only its days inside 2025.
        Assert.Equal(["W01", "2026 W01"], page.ColumnHeaders);
        Assert.Equal((new DateOnly(2025, 1, 1), new DateOnly(2025, 1, 5)), (drills[0].From, drills[0].To));
        Assert.Equal((new DateOnly(2025, 12, 29), new DateOnly(2025, 12, 31)), (drills[1].From, drills[1].To));
    }

    [Fact]
    public async Task AYearWhoseEntriesAreGone_GivesWayToTheLatestYear()
    {
        var food = await CategoryAsync("Food");
        var old = await EntryAsync(food, 10m, date: new DateOnly(2024, 5, 1));
        await EntryAsync(food, 20m, date: January);
        var page = await ShownPageAsync();
        page.SelectedYear = 2024;
        await ReloadedAsync(page, () => page.Rows.Count == 1 && page.Rows[0].Total.Full == Money(-10m), "2024 shown");

        await Db.Entries.DeleteEntryAsync(old.Id);
        Announce(DataKind.Entries);

        await ReloadedAsync(page, () => page.SelectedYear == 2026 && page.GrandTotal == Money(-20m), "back on 2026");
        Assert.Equal(["All years", "2026"], page.YearOptions.Select(o => o.Label));
    }

    // ---- subcategories -------------------------------------------------------------------------

    /// <summary>Food with groceries, eating out, and one entry with no subcategory at all.</summary>
    private async Task<(int FoodId, int GroceriesId)> FoodWithSubcategoriesAsync()
    {
        var food = await CategoryAsync("Food");
        var groceries = await SubcategoryAsync(food, "Groceries");
        var eatingOut = await SubcategoryAsync(food, "Eating out");
        await EntryAsync(food, 100m, date: January, subcategory: groceries);
        await EntryAsync(food, 60m, date: February, subcategory: groceries);
        await EntryAsync(food, 45m, date: February, subcategory: eatingOut);
        await EntryAsync(food, 5m, date: January);
        return (food.Id, groceries.Id);
    }

    [Fact]
    public async Task ACategory_OpensIntoItsSubcategories_WithANoneLine_SoTheChildrenAddUp()
    {
        var (_, groceriesId) = await FoodWithSubcategoriesAsync();
        var page = await ShownPageAsync();
        var food = Row(page, "Food");

        Assert.True(food.HasChildren);
        Assert.False(food.IsExpanded);
        Assert.Single(page.FlatRows);

        page.ToggleRowCommand.Execute(food);

        Assert.True(food.IsExpanded);
        Assert.Equal(["Food", "Eating out", "Groceries", "(none)"], page.FlatRows.Select(r => r.Name));
        var groceries = food.Children.Single(c => c.SubcategoryId == groceriesId);
        Assert.Equal([Money(-100m), Money(-60m)], groceries.Cells.Select(c => c.Full));
        Assert.True(groceries.IsChild);
        Assert.Equal("Food › Groceries", groceries.ToString());
        Assert.Equal(Money(-5m), food.Children.Single(c => c.SubcategoryId is null).Total.Full);
        Assert.Equal(Money(-210m), food.Total.Full);

        page.ToggleRowCommand.Execute(food);

        Assert.Single(page.FlatRows);
    }

    [Fact]
    public async Task ACategoryWithoutSubcategories_HasNoChildren()
    {
        await SalaryAndFoodAsync();

        var page = await ShownPageAsync();

        Assert.All(page.Rows, row => Assert.False(row.HasChildren));
    }

    [Fact]
    public async Task WhatWasOpen_StaysOpen_WhenThePageReloads()
    {
        await FoodWithSubcategoriesAsync();
        var page = await ShownPageAsync();
        page.ToggleRowCommand.Execute(Row(page, "Food"));
        var food = await CategoryAsync("Rent");
        await EntryAsync(food, 800m, date: February);

        Announce(DataKind.Entries);

        await ReloadedAsync(page, () => page.Rows.Count == 2, "the new category in the pivot");
        Assert.True(Row(page, "Food").IsExpanded);
        Assert.Equal(["Food", "Eating out", "Groceries", "(none)", "Rent"], page.FlatRows.Select(r => r.Name));
    }

    // ---- drill-through to the Ledger -----------------------------------------------------------

    private static List<DrillDownRequest> Watch(AnalyticsViewModel page)
    {
        var requests = new List<DrillDownRequest>();
        page.DrillDownRequested += (_, request) => requests.Add(request);
        return requests;
    }

    [Fact]
    public async Task ACell_DrillsThroughToItsCategoryAndMonth()
    {
        var (foodId, _) = await FoodWithSubcategoriesAsync();
        var page = await ShownPageAsync();
        var requests = Watch(page);

        page.RequestDrillDown(Row(page, "Food"), 1);

        var request = Assert.Single(requests);
        Assert.Equal(new DrillDownRequest(foodId, null, "Food · Feb 2026", new DateOnly(2026, 2, 1), new DateOnly(2026, 2, 28)), request);
        Assert.False(request.WithoutSubcategory);
    }

    [Fact]
    public async Task ARowsTotal_DrillsThroughToEverythingTheTableSpans()
    {
        var (foodId, _) = await FoodWithSubcategoriesAsync();
        var page = await ShownPageAsync();
        var requests = Watch(page);

        page.RequestDrillDown(Row(page, "Food"), null);

        Assert.Equal(new DrillDownRequest(foodId, null, "Food · 2026", new DateOnly(2026, 1, 1), new DateOnly(2026, 2, 28)), Assert.Single(requests));
    }

    [Fact]
    public async Task ASubcategoryCell_DrillsThroughToThatSubcategory()
    {
        var (foodId, groceriesId) = await FoodWithSubcategoriesAsync();
        var page = await ShownPageAsync();
        var requests = Watch(page);
        var food = Row(page, "Food");
        page.ToggleRowCommand.Execute(food);

        page.RequestDrillDown(food.Children.Single(c => c.SubcategoryId == groceriesId), 0);

        var request = Assert.Single(requests);
        Assert.Equal((foodId, (int?)groceriesId, "Food › Groceries · Jan 2026"), (request.CategoryId, request.SubcategoryId, request.Label));
        Assert.False(request.WithoutSubcategory);
    }

    [Fact]
    public async Task TheNoneLine_DrillsThroughToTheEntriesWithoutASubcategory()
    {
        var (foodId, _) = await FoodWithSubcategoriesAsync();
        var page = await ShownPageAsync();
        var requests = Watch(page);
        var food = Row(page, "Food");

        page.RequestDrillDown(food.Children.Single(c => c.SubcategoryId is null), 0);

        var request = Assert.Single(requests);
        Assert.Equal(foodId, request.CategoryId);
        Assert.Null(request.SubcategoryId);
        Assert.True(request.WithoutSubcategory);
    }

    [Fact]
    public async Task AYearColumn_DrillsThroughToTheWholeYear_AndSaysItOnce()
    {
        var food = await CategoryAsync("Food");
        await EntryAsync(food, 10m, date: new DateOnly(2025, 3, 1));
        await EntryAsync(food, 20m, date: January);
        var page = await ShownPageAsync();
        page.SelectedYear = null;
        await ReloadedAsync(page, () => page.ColumnHeaders.Count == 2, "year columns");
        var requests = Watch(page);

        page.RequestDrillDown(Row(page, "Food"), 0);

        Assert.Equal(new DrillDownRequest(food.Id, null, "Food · 2025", new DateOnly(2025, 1, 1), new DateOnly(2025, 12, 31)), Assert.Single(requests));
    }

    [Fact]
    public async Task AColumnThatDoesNotExist_DrillsNowhere()
    {
        await SalaryAndFoodAsync();
        var page = await ShownPageAsync();
        var requests = Watch(page);

        page.RequestDrillDown(Row(page, "Food"), 2);
        page.RequestDrillDown(Row(page, "Food"), -1);

        Assert.Empty(requests);
    }

    // ---- the charts ----------------------------------------------------------------------------

    [Fact]
    public async Task CashFlow_IsTheTotalsRowAsBars_AboveAndBelowZero()
    {
        var salary = await CategoryAsync("Salary");
        var rent = await CategoryAsync("Rent");
        await EntryAsync(salary, 300m, EntryType.Income, January);
        await EntryAsync(rent, 100m, date: February);

        var page = await ShownPageAsync();

        var bars = page.CashFlow.Bars;
        Assert.True(page.CashFlow.HasData);
        Assert.Equal(2, bars.Count);
        Assert.Equal("Jan: " + Money(300m), bars[0].ToolTip);
        Assert.Equal("Feb: " + Money(-100m), bars[1].ToolTip);

        // One scale for both ways: 300 up and 100 down split the plot three to one.
        Assert.Equal(0.75, bars[0].Up, 6);
        Assert.Equal(0, bars[0].Down);
        Assert.Equal(0, bars[1].Up);
        Assert.Equal(0.25, bars[1].Down, 6);
        Assert.Equal(0.75, bars[0].Top, 6);
        Assert.Equal(0.25, bars[0].Bottom, 6);
        Assert.Equal("2026, per month", page.ScopeLabel);
        Assert.Equal("2026", page.YearLabel);
    }

    [Fact]
    public async Task TheDonuts_SplitIncomeAndExpense_EachIntoItsShares()
    {
        await SalaryAndFoodAsync();

        var page = await ShownPageAsync();

        var expense = Assert.Single(page.ExpensePie.Slices);
        Assert.Equal("Food", expense.Name);
        Assert.Equal(1.0, expense.Share, 6);
        Assert.Equal(Money(140m), page.ExpensePie.Total);
        var income = Assert.Single(page.IncomePie.Slices);
        Assert.Equal("Salary", income.Name);
        Assert.Equal(Money(5100m), page.IncomePie.Total);
    }

    [Fact]
    public async Task ADonut_ShowsSixSlices_ThenOneOtherForTheRest()
    {
        // Eight categories, spending 10, 20 … 80.
        for (var i = 1; i <= 8; i++)
        {
            var category = await CategoryAsync($"Category {i}");
            await EntryAsync(category, i * 10m, date: January);
        }

        var page = await ShownPageAsync();

        var slices = page.ExpensePie.Slices;
        Assert.Equal(7, slices.Count);
        Assert.Equal(["Category 8", "Category 7", "Category 6", "Category 5", "Category 4", "Category 3", "Other (2)"], slices.Select(s => s.Name));
        Assert.Equal(Money(30m), slices[^1].Amount);
        Assert.Equal(1.0, slices.Sum(s => s.Share), 6);
        Assert.False(page.IncomePie.HasData);
    }

    [Fact]
    public async Task SevenCategories_AreSevenSlices_NotSixAndAnOtherOfOne()
    {
        for (var i = 1; i <= 7; i++)
        {
            var category = await CategoryAsync($"Category {i}");
            await EntryAsync(category, i * 10m, date: January);
        }

        var page = await ShownPageAsync();

        Assert.Equal(7, page.ExpensePie.Slices.Count);
        Assert.DoesNotContain(page.ExpensePie.Slices, s => s.Name.StartsWith("Other", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ThereIsOneSmallChartPerCategory_BiggestFirst()
    {
        await SalaryAndFoodAsync();

        var page = await ShownPageAsync();

        Assert.Equal(["Salary", "Food"], page.CategoryCharts.Select(c => c.Name));
        Assert.Equal(Money(-140m), page.CategoryCharts[1].Total);
        Assert.Equal(("Jan", "Feb"), (page.CategoryCharts[1].FirstLabel, page.CategoryCharts[1].LastLabel));
        Assert.Equal(2, page.CategoryCharts[1].Chart.Bars.Count);
    }

    // ---- reloading -----------------------------------------------------------------------------

    [Fact]
    public async Task AnEntryAddedWhileThePageIsShown_AppearsAtOnce()
    {
        await SalaryAndFoodAsync();
        var page = await ShownPageAsync();
        var food = await Db.Categories.GetActiveCategoriesAsync();
        await EntryAsync(food.Single(c => c.Name == "Food"), 60m, date: February);

        Announce(DataKind.Entries);

        await ReloadedAsync(page, () => page.GrandTotal == Money(4900m), "the new entry counted");
        Assert.Equal(Money(-200m), Row(page, "Food").Total.Full);
    }

    [Fact]
    public async Task AnEntryAddedWhileThePageIsAway_IsThereWhenItComesBack()
    {
        await SalaryAndFoodAsync();
        var page = await ShownPageAsync();
        page.Deactivate();
        var categories = await Db.Categories.GetActiveCategoriesAsync();
        await EntryAsync(categories.Single(c => c.Name == "Food"), 60m, date: February);
        Announce(DataKind.Entries);

        await page.ActivateAsync();

        Assert.Equal(Money(4900m), page.GrandTotal);
    }

    [Fact]
    public async Task ARenamedCategory_IsRenamedInThePivot()
    {
        await SalaryAndFoodAsync();
        var page = await ShownPageAsync();
        var food = (await Db.Categories.GetActiveCategoriesAsync()).Single(c => c.Name == "Food");

        await Db.Categories.UpdateCategoryAsync(food.Id, "Groceries");
        Announce(DataKind.Categories);

        await ReloadedAsync(page, () => page.Rows.Any(r => r.Name == "Groceries"), "the new name in the pivot");
    }
}
