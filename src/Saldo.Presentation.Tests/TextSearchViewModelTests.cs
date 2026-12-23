using Saldo.Core.Dtos;
using Saldo.Core.Entities;
using Saldo.Core.Enums;
using Saldo.Presentation.Localization;
using Saldo.Presentation.Tests.TestSupport;
using Saldo.Presentation.ViewModels;

namespace Saldo.Presentation.Tests;

/// <summary>
/// Text search (0.5.0): Analytics' search box narrowing every figure on the page, carried through
/// to the Ledger, where the filter holds it.
/// </summary>
public class TextSearchViewModelTests : ViewModelTest
{
    private static readonly DateOnly January = new(2026, 1, 10);
    private static readonly DateOnly February = new(2026, 2, 10);

    private Category _food = null!;
    private Category _salary = null!;
    private Subcategory _groceries = null!;

    private AnalyticsViewModel Analytics() => new(Db.Analytics, Format, Clock);

    private LedgerViewModel Ledger() =>
        new(Db.Entries, Db.Categories, Db.Analytics, Db.StartingBalance, Db.BalanceChecks, Dialogs, Db.Settings, Format, Clock);

    private string Money(decimal amount) => Format.FormatMoney(amount);

    /// <summary>
    /// Groceries at Albert Heijn and Jumbo, a lunch at Albert Heijn without a subcategory, and a
    /// salary: in January and February of this year.
    /// </summary>
    private async Task ShopsAsync()
    {
        _food = await CategoryAsync("Food");
        _salary = await CategoryAsync("Salary");
        _groceries = await SubcategoryAsync(_food, "Groceries");
        await EntryAsync(_food, 60m, date: January, subcategory: _groceries, description: "Albert Heijn");
        await EntryAsync(_food, 25m, date: January, subcategory: _groceries, description: "Jumbo");
        await EntryAsync(_food, 40m, date: February, subcategory: _groceries, description: "albert heijn");
        await EntryAsync(_food, 8m, date: February, description: "Lunch, Albert Heijn to go");
        await EntryAsync(_salary, 2500m, EntryType.Income, January, description: "Salary January");
    }

    private async Task<AnalyticsViewModel> ShownAnalyticsAsync()
    {
        var page = Analytics();
        await page.ActivateAsync();
        return page;
    }

    private static async Task<AnalyticsViewModel> SearchedAsync(AnalyticsViewModel page, string text)
    {
        // The line naming what was searched is written by the load that searched for it.
        page.SearchText = text;
        var quoted = $"“{text.Trim()}”";
        await Until.TrueAsync(page, () => !page.IsLoading && page.MatchSummary.Contains(quoted, StringComparison.Ordinal), $"the page searched for '{text}'");
        return page;
    }

    private static List<DrillDownRequest> Watch(AnalyticsViewModel page)
    {
        var requests = new List<DrillDownRequest>();
        page.DrillDownRequested += (_, request) => requests.Add(request);
        return requests;
    }

    // ---- Analytics -----------------------------------------------------------------------------

    [Fact]
    public async Task Typing_NarrowsEveryFigureOnThePage_ToWhatMatches()
    {
        await ShopsAsync();
        var page = await ShownAnalyticsAsync();
        Assert.False(page.IsSearching);
        Assert.Equal(["Food", "Salary"], page.Rows.Select(r => r.Name));

        await SearchedAsync(page, "ALBERT heijn");

        Assert.Equal(["Food"], page.Rows.Select(r => r.Name));
        Assert.Equal([Money(-60m), Money(-48m)], page.Rows[0].Cells.Select(c => c.Full));
        Assert.Equal(Money(-108m), page.GrandTotal);
        Assert.Equal(3, page.MatchCount);
        Assert.True(page.HasMatches);
        Assert.True(page.ShowsCharts);
        Assert.Equal("3 entries match “ALBERT heijn” in 2026.", page.MatchSummary);

        // The charts follow it, and their captions say so.
        Assert.Equal("Food", Assert.Single(page.CategoryCharts).Name);
        Assert.Equal(Money(108m), page.ExpensePie.Total);
        Assert.False(page.IncomePie.HasData);
        Assert.Equal(2, page.CashFlow.Bars.Count);
        Assert.Equal("2026, per month · “ALBERT heijn”", page.ScopeLabel);
        Assert.Equal("2026 · “ALBERT heijn”", page.YearLabel);
    }

    [Fact]
    public async Task ASubcategorysName_IsSearchedToo()
    {
        await ShopsAsync();
        var page = await SearchedAsync(await ShownAnalyticsAsync(), "grocer");

        Assert.Equal(Money(-125m), page.GrandTotal);
        Assert.Equal("3 entries match “grocer” in 2026.", page.MatchSummary);

        await SearchedAsync(page, "groceries jumbo");
        Assert.Equal("1 entry matches “groceries jumbo” in 2026.", page.MatchSummary);
    }

    [Fact]
    public async Task ASearchMatchingNothing_SaysSo_AndLeavesTheChartsOut()
    {
        await ShopsAsync();
        var page = await SearchedAsync(await ShownAnalyticsAsync(), "xyz");

        Assert.False(page.HasRows);
        Assert.False(page.HasMatches);
        Assert.False(page.ShowsCharts);
        Assert.Equal(0, page.MatchCount);
        Assert.Equal("Nothing matches “xyz” in 2026.", page.EmptyText);

        // All years says it without a year.
        page.SelectedYear = null;
        await Until.TrueAsync(page, () => !page.IsLoading && page.EmptyText == "Nothing matches “xyz”.", "the empty text for all years");
    }

    [Fact]
    public async Task ClearingTheSearch_CountsEverythingAgain()
    {
        await ShopsAsync();
        var page = await SearchedAsync(await ShownAnalyticsAsync(), "xyz");

        await page.ClearSearchCommand.ExecuteAsync(null);

        Assert.Equal(string.Empty, page.SearchText);
        Assert.False(page.IsSearching);
        Assert.True(page.ShowsCharts);
        Assert.Equal(["Food", "Salary"], page.Rows.Select(r => r.Name));
        Assert.Equal("2026, per month", page.ScopeLabel);
        Assert.Equal("Nothing recorded for this year.", page.EmptyText);
    }

    [Fact]
    public async Task TheSearch_WorksWithYearAndGroupBy()
    {
        await ShopsAsync();
        await EntryAsync(_food, 30m, date: new DateOnly(2025, 6, 1), description: "Albert Heijn");
        var page = await SearchedAsync(await ShownAnalyticsAsync(), "albert");

        page.SelectedYear = null;
        await Until.TrueAsync(page, () => !page.IsLoading && page.ColumnHeaders.Contains("2025"), "all years, searched");
        Assert.Equal(["2025", "2026"], page.ColumnHeaders);
        Assert.Equal(Money(-138m), page.GrandTotal);
        Assert.Equal("4 entries match “albert”.", page.MatchSummary);
        Assert.Equal("All years, per year · “albert”", page.ScopeLabel);
    }

    [Fact]
    public async Task ASpace_BetweenTwoWords_DoesNotReload()
    {
        await ShopsAsync();
        var page = await SearchedAsync(await ShownAnalyticsAsync(), "albert");
        var loads = 0;
        page.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(AnalyticsViewModel.IsLoading) && page.IsLoading)
            {
                loads++;
            }
        };

        page.SearchText = "albert ";
        await Task.Delay(500);

        Assert.Equal(0, loads);
    }

    // ---- drill-through -------------------------------------------------------------------------

    [Fact]
    public async Task ACell_DrillsThrough_WithTheSearch()
    {
        await ShopsAsync();
        var page = await SearchedAsync(await ShownAnalyticsAsync(), "albert heijn");
        var requests = Watch(page);

        page.RequestDrillDown(page.Rows[0], 1);

        var request = Assert.Single(requests);
        Assert.Equal(_food.Id, request.CategoryId);
        Assert.Equal("albert heijn", request.Search);
        Assert.Equal((new DateOnly(2026, 2, 1), new DateOnly(2026, 2, 28)), (request.From, request.To));
    }

    [Fact]
    public async Task ADrillThrough_CarriesTheSearchShown_NotOneHalfTyped()
    {
        await ShopsAsync();
        var page = await SearchedAsync(await ShownAnalyticsAsync(), "albert");
        var requests = Watch(page);

        page.SearchText = "jum";
        page.RequestDrillDown(page.Rows[0], 0);

        Assert.Equal("albert", Assert.Single(requests).Search);
        await Until.TrueAsync(page, () => !page.IsLoading && page.MatchCount == 1, "the page searched for 'jum'");
    }

    [Fact]
    public async Task WithoutASearch_ADrillThroughCarriesNone()
    {
        await ShopsAsync();
        var page = await ShownAnalyticsAsync();
        var requests = Watch(page);

        page.RequestDrillDown(page.Rows[0], 0);

        Assert.Equal(string.Empty, Assert.Single(requests).Search);
    }

    [Fact]
    public async Task ShowThemInTheLedger_AsksForEveryMatch_InEveryCategory()
    {
        await ShopsAsync();
        var page = await SearchedAsync(await ShownAnalyticsAsync(), "a");
        var requests = Watch(page);

        page.ShowMatchesCommand.Execute(null);

        var request = Assert.Single(requests);
        Assert.Null(request.CategoryId);
        Assert.Null(request.SubcategoryId);
        Assert.Equal("a", request.Search);
        Assert.Equal("“a” · 2026", request.Label);
        Assert.Equal((new DateOnly(2026, 1, 1), new DateOnly(2026, 2, 28)), (request.From, request.To));
    }

    // ---- the Ledger ----------------------------------------------------------------------------

    [Fact]
    public async Task TheLedger_ShowsExactlyTheEntriesBehindASearchedCell()
    {
        await ShopsAsync();
        var page = await SearchedAsync(await ShownAnalyticsAsync(), "albert heijn");
        var requests = Watch(page);
        page.RequestDrillDown(page.Rows[0], 1);
        var ledger = Ledger();

        ledger.PrepareDrillDown(requests[0]);
        await ledger.ActivateAsync();

        // February's 48 in the cell: the 40 and the 8, not the salary or Jumbo.
        Assert.Equal([40m, 8m], ledger.Entries.Select(e => e.Source.Amount).Order().Reverse());
        Assert.Equal(48m, ledger.TotalExpense);
        Assert.True(ledger.IsDrillDown);

        // The filter holds the search, and says so; clearing it shows the whole cell's category.
        Assert.True(ledger.HasFilter);
        Assert.Equal("albert heijn", ledger.Filter.Text);
        Assert.Equal("“albert heijn”", ledger.FilterSummary);
        Assert.Equal("Filter · 1", ledger.FilterButtonText);

        await ledger.ClearFilterCommand.ExecuteAsync(null);

        Assert.True(ledger.IsDrillDown);
        Assert.Equal(48m, ledger.TotalExpense);
        await EntryAsync(_food, 5m, date: new DateOnly(2026, 2, 20), description: "Bakery");
        Announce(Messages.DataKind.Entries);
        await ledger.LoadAsync();
        Assert.Equal(53m, ledger.TotalExpense);
    }

    [Fact]
    public async Task TheLedger_ListsEveryMatch_FromShowThemInTheLedger()
    {
        await ShopsAsync();
        var page = await SearchedAsync(await ShownAnalyticsAsync(), "albert");
        var requests = Watch(page);
        page.ShowMatchesCommand.Execute(null);
        var ledger = Ledger();

        ledger.PrepareDrillDown(requests[0]);
        await ledger.ActivateAsync();

        Assert.Equal(3, ledger.Entries.Count);
        Assert.Equal(108m, ledger.TotalExpense);
        Assert.Equal("“albert” · 2026", ledger.PeriodLabel);
        Assert.Equal("The entries your search found. Pick a period to see everything again.", ledger.DrillDownNotice);
        Assert.False(ledger.IsLedgerEmpty);

        // Without the search, every entry of the span.
        await ledger.ClearFilterCommand.ExecuteAsync(null);
        Assert.Equal(5, ledger.Entries.Count);
    }

    [Fact]
    public async Task PickingAPeriod_LeavesTheDrillDown_AndTheSearchItBrought()
    {
        await ShopsAsync();
        var page = await SearchedAsync(await ShownAnalyticsAsync(), "albert");
        var requests = Watch(page);
        page.ShowMatchesCommand.Execute(null);
        var ledger = Ledger();
        ledger.PrepareDrillDown(requests[0]);
        await ledger.ActivateAsync();

        ledger.SelectPresetCommand.Execute(DateRangePreset.Year);
        await Until.TrueAsync(ledger, () => !ledger.IsLoading && ledger.Entries.Count == 5, "the whole year");

        Assert.False(ledger.IsDrillDown);
        Assert.False(ledger.HasFilter);
        Assert.Equal(string.Empty, ledger.FilterSummary);
    }

    [Fact]
    public async Task AFilterChangedInTheDrillDown_IsKept()
    {
        await ShopsAsync();
        var page = await SearchedAsync(await ShownAnalyticsAsync(), "albert");
        var requests = Watch(page);
        page.RequestDrillDown(page.Rows[0], 0);
        var ledger = Ledger();
        ledger.PrepareDrillDown(requests[0]);
        await ledger.ActivateAsync();
        Dialogs.OnShow = dialog =>
        {
            var filter = (EntryFilterViewModel)dialog;
            filter.Words = "jumbo";
            filter.ApplyCommand.Execute(null);
            return Task.FromResult(true);
        };

        await ledger.OpenFilterCommand.ExecuteAsync(null);
        ledger.SelectPresetCommand.Execute(DateRangePreset.Year);
        await Until.TrueAsync(ledger, () => !ledger.IsLoading && ledger.Entries.Count == 1, "the year, filtered");

        Assert.Equal("jumbo", ledger.Filter.Text);
    }

    [Fact]
    public async Task TheFilterDialog_HoldsTheWords()
    {
        await ShopsAsync();
        var tree = await Db.Categories.GetCategoryTreeAsync();

        var dialog = new EntryFilterViewModel(new EntryFilter { Text = "albert" }, tree, Format);
        Assert.Equal("albert", dialog.Words);

        dialog.Words = "  jumbo ";
        dialog.TypeChoice = TypeChoice.Expense;
        dialog.ApplyCommand.Execute(null);

        Assert.Equal("jumbo", dialog.Result.Text);
        Assert.Equal(2, dialog.Result.ActiveCount);
        Assert.Equal("“jumbo” · Expense", dialog.Summary);

        dialog.ClearAllCommand.Execute(null);
        Assert.Equal(string.Empty, dialog.Words);
    }

    [Fact]
    public async Task TheFilterDialogsWords_NarrowTheLedger()
    {
        await ShopsAsync();
        var ledger = Ledger();
        ledger.SelectPresetCommand.Execute(DateRangePreset.Year);
        await ledger.ActivateAsync();
        Dialogs.OnShow = dialog =>
        {
            var filter = (EntryFilterViewModel)dialog;
            filter.Words = "heijn";
            filter.ApplyCommand.Execute(null);
            return Task.FromResult(true);
        };

        await ledger.OpenFilterCommand.ExecuteAsync(null);

        Assert.Equal(3, ledger.Entries.Count);
        Assert.Equal("“heijn”", ledger.FilterSummary);
    }

    [Fact]
    public async Task TheMatchLine_IsInTheInterfaceLanguage()
    {
        await ShopsAsync();
        try
        {
            Loc.SetLanguage("nl");
            var page = await SearchedAsync(await ShownAnalyticsAsync(), "jumbo");
            Assert.Equal("1 boeking gevonden voor “jumbo” in 2026.", page.MatchSummary);

            await SearchedAsync(page, "heijn");
            Assert.Equal("3 boekingen gevonden voor “heijn” in 2026.", page.MatchSummary);
        }
        finally
        {
            Loc.SetLanguage("en");
        }
    }
}
