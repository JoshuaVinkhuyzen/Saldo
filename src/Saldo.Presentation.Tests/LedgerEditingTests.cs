using Microsoft.EntityFrameworkCore;
using Saldo.Core.Dtos;
using Saldo.Core.Entities;
using Saldo.Core.Enums;
using Saldo.Presentation.Tests.TestSupport;
using Saldo.Presentation.ViewModels;

namespace Saldo.Presentation.Tests;

/// <summary>
/// What the Ledger does to entries and what it narrows them to: adding, editing, deleting with
/// Undo, the filter dialog, a click on a category, and a drill-down from Analytics.
/// </summary>
public class LedgerEditingTests : ViewModelTest
{
    private LedgerViewModel Ledger() =>
        new(Db.Entries, Db.Categories, Db.Analytics, Db.StartingBalance, Db.BalanceChecks, Dialogs, Db.Settings, Format, Clock);

    private async Task<LedgerViewModel> ShownLedgerAsync()
    {
        var ledger = Ledger();
        await ledger.ActivateAsync();
        return ledger;
    }

    private static Task LoadedAsync(LedgerViewModel ledger, Func<bool> condition, string what) =>
        Until.TrueAsync(ledger, () => !ledger.IsLoading && condition(), what);

    private async Task<Entry> StoredAsync(int id)
    {
        await using var context = await Db.ContextFactory.CreateDbContextAsync();
        return await context.Entries.IgnoreQueryFilters().AsNoTracking().SingleAsync(e => e.Id == id);
    }

    // ---- adding and editing --------------------------------------------------------------------

    [Fact]
    public async Task AnAddedEntry_ShowsAtOnce_AndIsPointedOut()
    {
        var food = await CategoryAsync("Food");
        var ledger = await ShownLedgerAsync();
        var pointedOut = new List<EntryRow>();
        ledger.EntryHighlightRequested += (_, row) => pointedOut.Add(row);
        Dialogs.OnShow = async dialog =>
        {
            var entry = (EntryEditViewModel)dialog;
            entry.Date = Today;
            entry.SelectedCategory = entry.AvailableCategories.Single(c => c.Id == food.Id);
            entry.AmountText = "12,50";
            await entry.SaveCommand.ExecuteAsync(null);
            return true;
        };

        await ledger.AddEntryCommand.ExecuteAsync(null);

        await LoadedAsync(ledger, () => ledger.Entries.Count == 1, "the new entry in the table");
        Assert.Equal(12.50m, ledger.TotalExpense);
        Assert.Equal(ledger.Entries.Single().Id, Assert.Single(pointedOut).Id);
        Assert.IsType<EntryEditViewModel>(Assert.Single(Dialogs.Shown));
    }

    [Fact]
    public async Task AnEditedEntry_ShowsItsNewAmount_AndIsPointedOut()
    {
        var food = await CategoryAsync("Food");
        var stored = await EntryAsync(food, 100m);
        var ledger = await ShownLedgerAsync();
        var pointedOut = new List<EntryRow>();
        ledger.EntryHighlightRequested += (_, row) => pointedOut.Add(row);
        Dialogs.OnShow = async dialog =>
        {
            var entry = (EntryEditViewModel)dialog;
            entry.AmountText = "150";
            await entry.SaveCommand.ExecuteAsync(null);
            return true;
        };

        await ledger.EditEntryCommand.ExecuteAsync(ledger.Entries.Single());

        await LoadedAsync(ledger, () => ledger.TotalExpense == 150m, "the new amount counted");
        Assert.Equal(stored.Id, Assert.Single(ledger.Entries).Id);
        Assert.Equal(Format.FormatSignedMoney(-150m), ledger.Entries.Single().AmountText);
        Assert.Equal(stored.Id, Assert.Single(pointedOut).Id);
    }

    [Fact]
    public async Task ACancelledEdit_ChangesNothing()
    {
        var food = await CategoryAsync("Food");
        await EntryAsync(food, 100m);
        var ledger = await ShownLedgerAsync();
        Dialogs.OnShow = dialog =>
        {
            ((EntryEditViewModel)dialog).AmountText = "150";
            return Task.FromResult(false);
        };

        await ledger.EditEntryCommand.ExecuteAsync(ledger.Entries.Single());

        Assert.Equal(100m, ledger.TotalExpense);
        Assert.Equal(100m, (await StoredAsync(ledger.Entries.Single().Id)).Amount);
    }

    // ---- deleting ------------------------------------------------------------------------------

    [Fact]
    public async Task Delete_AsksNothing_FadesTheRow_KeepsTheEntryAside_AndOffersUndo()
    {
        var food = await CategoryAsync("Food");
        var stored = await EntryAsync(food, 12.50m);
        await EntryAsync(food, 40m);
        var ledger = await ShownLedgerAsync();
        var row = ledger.Entries.Single(r => r.Id == stored.Id);
        var faded = new List<EntryRow>();
        ledger.RemovingEntry = r =>
        {
            faded.Add(r);
            return Task.CompletedTask;
        };

        await ledger.DeleteEntryCommand.ExecuteAsync(row);

        await LoadedAsync(ledger, () => ledger.Entries.Count == 1, "the row gone");
        Assert.Empty(Dialogs.Questions);
        Assert.Same(row, Assert.Single(faded));
        Assert.Equal(40m, ledger.TotalExpense);
        Assert.True(ledger.ShowUndo);
        Assert.Equal("Entry deleted: " + row.Summary, ledger.UndoMessage);

        // Soft-deleted: still stored, so Undo can bring it back.
        var kept = await StoredAsync(stored.Id);
        Assert.True(kept.IsDeleted);
        Assert.NotNull(kept.DeletedUtc);
    }

    [Fact]
    public async Task Undo_BringsTheDeletedEntryBack_AndPointsItOut()
    {
        var food = await CategoryAsync("Food");
        var stored = await EntryAsync(food, 12.50m);
        var ledger = await ShownLedgerAsync();
        await ledger.DeleteEntryCommand.ExecuteAsync(ledger.Entries.Single());
        await LoadedAsync(ledger, () => ledger.Entries.Count == 0, "the row gone");
        var pointedOut = new List<EntryRow>();
        ledger.EntryHighlightRequested += (_, row) => pointedOut.Add(row);

        await ledger.UndoCommand.ExecuteAsync(null);

        await LoadedAsync(ledger, () => ledger.Entries.Count == 1, "the row back");
        Assert.False(ledger.ShowUndo);
        Assert.False((await StoredAsync(stored.Id)).IsDeleted);
        Assert.Equal(stored.Id, Assert.Single(pointedOut).Id);
        Assert.Equal(12.50m, ledger.TotalExpense);
    }

    [Fact]
    public async Task DismissingTheUndo_LeavesTheEntryDeleted()
    {
        var food = await CategoryAsync("Food");
        var stored = await EntryAsync(food, 12.50m);
        var ledger = await ShownLedgerAsync();
        await ledger.DeleteEntryCommand.ExecuteAsync(ledger.Entries.Single());

        ledger.DismissUndoCommand.Execute(null);
        await ledger.UndoCommand.ExecuteAsync(null);

        Assert.False(ledger.ShowUndo);
        Assert.True((await StoredAsync(stored.Id)).IsDeleted);
    }

    [Fact]
    public async Task ADeletedEntry_IsLeftOutOfTheRunningTotal()
    {
        var food = await CategoryAsync("Food");
        await EntryAsync(food, 10m, date: Today.AddDays(-3));
        await EntryAsync(food, 40m, date: Today.AddDays(-2));
        var ledger = await ShownLedgerAsync();
        Assert.Equal(Format.FormatMoney(-50m), ledger.CurveEnd);

        await ledger.DeleteEntryCommand.ExecuteAsync(ledger.Entries.Single(r => r.SignedAmount == -40m));

        await LoadedAsync(ledger, () => ledger.CurveEnd == Format.FormatMoney(-10m), "the running total without it");
    }

    // ---- the filter ----------------------------------------------------------------------------

    /// <summary>Salary, Food › Groceries and Food without a subcategory, this month.</summary>
    private async Task<(Category Food, Subcategory Groceries)> AMonthAsync()
    {
        var salary = await CategoryAsync("Salary");
        var food = await CategoryAsync("Food");
        var groceries = await SubcategoryAsync(food, "Groceries");
        await EntryAsync(salary, 2500m, EntryType.Income);
        await EntryAsync(food, 100m, subcategory: groceries);
        await EntryAsync(food, 7m);
        return (food, groceries);
    }

    [Fact]
    public async Task ClickingASubcategory_ShowsThatSubcategoryAlone()
    {
        var (_, groceries) = await AMonthAsync();
        var ledger = await ShownLedgerAsync();

        await ledger.FilterBySubcategoryCommand.ExecuteAsync(ledger.Entries.Single(r => r.HasSubcategory));

        Assert.Equal([groceries.Id], ledger.Filter.SubcategoryIds);
        Assert.Equal("Food › Groceries", ledger.FilterSummary);
        Assert.Equal(100m, ledger.TotalExpense);
        Assert.Single(ledger.Entries);
    }

    [Fact]
    public async Task ClickingAnEmptySubcategory_DoesNothing()
    {
        await AMonthAsync();
        var ledger = await ShownLedgerAsync();

        await ledger.FilterBySubcategoryCommand.ExecuteAsync(ledger.Entries.First(r => !r.HasSubcategory));

        Assert.False(ledger.HasFilter);
        Assert.Equal(3, ledger.Entries.Count);
    }

    [Fact]
    public async Task TheFilterDialog_OpensOnTheCurrentFilter_AndApplyNarrowsTheTable()
    {
        var (food, _) = await AMonthAsync();
        var ledger = await ShownLedgerAsync();
        await ledger.FilterByCategoryCommand.ExecuteAsync(ledger.Entries.First(r => r.CategoryName == "Food"));
        EntryFilterViewModel? opened = null;
        Dialogs.OnShow = dialog =>
        {
            opened = (EntryFilterViewModel)dialog;
            opened.MinAmountText = "50";
            opened.ApplyCommand.Execute(null);
            return Task.FromResult(true);
        };

        await ledger.OpenFilterCommand.ExecuteAsync(null);

        Assert.NotNull(opened);
        Assert.True(opened.Categories.Single(c => c.Id == food.Id).IsSelected);
        Assert.Equal(2, ledger.Filter.ActiveCount);
        Assert.Equal("Filter · 2", ledger.FilterButtonText);
        Assert.Equal($"Food · from {Format.FormatMoney(50m)}", ledger.FilterSummary);
        Assert.Equal(100m, ledger.TotalExpense);
        Assert.Single(ledger.Entries);
    }

    [Fact]
    public async Task ACancelledFilterDialog_ChangesNothing()
    {
        await AMonthAsync();
        var ledger = await ShownLedgerAsync();
        Dialogs.OnShow = dialog =>
        {
            ((EntryFilterViewModel)dialog).TypeChoice = TypeChoice.Income;
            return Task.FromResult(false);
        };

        await ledger.OpenFilterCommand.ExecuteAsync(null);

        Assert.False(ledger.HasFilter);
        Assert.Equal("Filter", ledger.FilterButtonText);
        Assert.Equal(3, ledger.Entries.Count);
    }

    [Fact]
    public async Task AFilterMatchingNothing_SaysSo()
    {
        await AMonthAsync();
        var ledger = await ShownLedgerAsync();
        Dialogs.OnShow = dialog =>
        {
            var filter = (EntryFilterViewModel)dialog;
            filter.OneOffChoice = OneOffChoice.Only;
            filter.ApplyCommand.Execute(null);
            return Task.FromResult(true);
        };

        await ledger.OpenFilterCommand.ExecuteAsync(null);

        Assert.False(ledger.HasEntries);
        Assert.False(ledger.IsLedgerEmpty);
        Assert.Equal("No entries in this period match the filter.", ledger.EmptyText);
        Assert.Equal(0m, ledger.Net);
    }

    [Fact]
    public async Task TheFilter_StaysWhenThePeriodChanges()
    {
        var (food, _) = await AMonthAsync();
        await EntryAsync(food, 3m, date: Today.AddMonths(-1));
        var ledger = await ShownLedgerAsync();
        await ledger.FilterByCategoryCommand.ExecuteAsync(ledger.Entries.First(r => r.CategoryName == "Food"));

        ledger.SelectPresetCommand.Execute(DateRangePreset.Year);

        await LoadedAsync(ledger, () => ledger.Entries.Count == 3, "this year's food");
        Assert.True(ledger.HasFilter);
        Assert.Equal(110m, ledger.TotalExpense);
    }

    // ---- drill-down from Analytics -------------------------------------------------------------

    /// <summary>Food in February (groceries, and one without a subcategory), and food and rent in March.</summary>
    private async Task<(Category Food, Subcategory Groceries)> TwoMonthsAsync()
    {
        var food = await CategoryAsync("Food");
        var rent = await CategoryAsync("Rent");
        var groceries = await SubcategoryAsync(food, "Groceries");
        await EntryAsync(food, 60m, date: new DateOnly(2026, 2, 3), subcategory: groceries);
        await EntryAsync(food, 4m, date: new DateOnly(2026, 2, 4));
        await EntryAsync(food, 70m, date: new DateOnly(2026, 3, 3));
        await EntryAsync(rent, 800m, date: new DateOnly(2026, 2, 1));
        return (food, groceries);
    }

    private static DrillDownRequest February(Category food, Subcategory? subcategory = null, bool withoutSubcategory = false) =>
        new(food.Id, subcategory?.Id, "Food · Feb 2026", new DateOnly(2026, 2, 1), new DateOnly(2026, 2, 28))
        {
            WithoutSubcategory = withoutSubcategory,
        };

    [Fact]
    public async Task ADrillDown_ShowsTheEntriesBehindTheFigure_AndNothingElse()
    {
        var (food, _) = await TwoMonthsAsync();
        var ledger = await ShownLedgerAsync();
        ledger.Filter = new EntryFilter { Type = EntryType.Income };

        ledger.PrepareDrillDown(February(food));
        await ledger.ActivateAsync();

        Assert.Equal(64m, ledger.TotalExpense);
        Assert.Equal(2, ledger.Entries.Count);
        Assert.Equal("Food · Feb 2026", ledger.PeriodLabel);
        Assert.True(ledger.IsDrillDown);
        Assert.NotNull(ledger.DrillDownNotice);

        // It replaces the filter; and the whole ledger's balance beside one category would mislead.
        Assert.False(ledger.HasFilter);
        Assert.False(ledger.ShowsRunningTotal);
        Assert.False(ledger.ShowsCustomRange);
    }

    [Fact]
    public async Task ADrillDownToASubcategory_ShowsThatSubcategory()
    {
        var (food, groceries) = await TwoMonthsAsync();
        var ledger = Ledger();

        ledger.PrepareDrillDown(February(food, groceries));
        await ledger.ActivateAsync();

        Assert.Equal(60m, Assert.Single(ledger.Entries).Source.Amount);
    }

    [Fact]
    public async Task ADrillDownToTheNoneLine_ShowsOnlyEntriesWithoutASubcategory()
    {
        var (food, _) = await TwoMonthsAsync();
        var ledger = Ledger();

        ledger.PrepareDrillDown(February(food, withoutSubcategory: true));
        await ledger.ActivateAsync();

        Assert.Equal(4m, Assert.Single(ledger.Entries).Source.Amount);
    }

    [Fact]
    public async Task PickingAPeriod_EndsTheDrillDown()
    {
        var (food, _) = await TwoMonthsAsync();
        var ledger = Ledger();
        ledger.PrepareDrillDown(February(food));
        await ledger.ActivateAsync();

        ledger.SelectPresetCommand.Execute(DateRangePreset.Year);

        await LoadedAsync(ledger, () => ledger.Entries.Count == 4, "the whole year");
        Assert.False(ledger.IsDrillDown);
        Assert.True(ledger.ShowsRunningTotal);
        Assert.Equal("Past year", ledger.PeriodLabel);
    }

    [Fact]
    public async Task AFilterInADrillDown_KeepsItsDates_ButNotItsCategory()
    {
        var (food, _) = await TwoMonthsAsync();
        var ledger = Ledger();
        ledger.PrepareDrillDown(February(food));
        await ledger.ActivateAsync();
        Dialogs.OnShow = dialog =>
        {
            var filter = (EntryFilterViewModel)dialog;
            filter.MinAmountText = "50";
            filter.ApplyCommand.Execute(null);
            return Task.FromResult(true);
        };

        await ledger.OpenFilterCommand.ExecuteAsync(null);

        // February's groceries and February's rent: the dates stayed, Food alone did not.
        Assert.False(ledger.IsDrillDown);
        Assert.Equal("Custom range", ledger.PeriodLabel);
        Assert.Equal((new DateOnly(2026, 2, 1), new DateOnly(2026, 2, 28)), (ledger.FromDate, ledger.ToDate));
        Assert.Equal(860m, ledger.TotalExpense);
    }

    [Fact]
    public async Task BackToAnalytics_AsksTheShellToGoBack()
    {
        var ledger = Ledger();
        var asked = 0;
        ledger.BackRequested += (_, _) => asked++;

        ledger.GoBackCommand.Execute(null);

        Assert.Equal(1, asked);
    }
}
