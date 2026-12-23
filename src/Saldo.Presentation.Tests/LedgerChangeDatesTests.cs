using Microsoft.EntityFrameworkCore;
using Saldo.Core.Entities;
using Saldo.Presentation.Tests.TestSupport;
using Saldo.Presentation.ViewModels;

namespace Saldo.Presentation.Tests;

/// <summary>
/// Several entries picked in the Ledger and moved to one date: the selection bar, the
/// Change date dialog, a date in the future asked about, and Undo.
/// </summary>
public class LedgerChangeDatesTests : ViewModelTest
{
    private async Task<LedgerViewModel> ShownLedgerAsync()
    {
        var ledger = new LedgerViewModel(Db.Entries, Db.Categories, Db.Analytics, Db.StartingBalance, Db.BalanceChecks, Dialogs, Db.Settings, Format, Clock);
        await ledger.ActivateAsync();
        return ledger;
    }

    private static Task LoadedAsync(LedgerViewModel ledger, Func<bool> condition, string what) =>
        Until.TrueAsync(ledger, () => !ledger.IsLoading && condition(), what);

    private async Task<DateOnly> DateOfAsync(int id)
    {
        await using var context = await Db.ContextFactory.CreateDbContextAsync();
        return (await context.Entries.AsNoTracking().SingleAsync(e => e.Id == id)).Date;
    }

    private void AnswerWithDate(DateOnly date) => Dialogs.OnShow = async dialog =>
    {
        var change = (ChangeDatesViewModel)dialog;
        change.Date = date;
        await change.SaveCommand.ExecuteAsync(null);
        return change.SavedDate is not null;
    };

    [Fact]
    public async Task TheSelectionBar_ShowsInSelectMode_OrForTwoPickedRows()
    {
        var food = await CategoryAsync("Food");
        await EntryAsync(food, 1m);
        await EntryAsync(food, 2m);
        var ledger = await ShownLedgerAsync();
        await LoadedAsync(ledger, () => ledger.Entries.Count == 2, "both entries");

        // One row picked is just the row the keyboard is on.
        ledger.SetSelection([ledger.Entries[0]]);
        Assert.False(ledger.ShowsSelectionBar);

        ledger.SetSelection(ledger.Entries);
        Assert.True(ledger.ShowsSelectionBar);
        Assert.Equal("2 entries selected", ledger.SelectionText);

        ledger.EndSelectingCommand.Execute(null);
        Assert.False(ledger.ShowsSelectionBar);
        Assert.All(ledger.Entries, r => Assert.False(r.IsSelected));

        ledger.StartSelectingCommand.Execute(null);
        Assert.True(ledger.ShowsSelectionBar);
        Assert.False(ledger.ChangeDateOfSelectedCommand.CanExecute(null));
        ledger.ToggleSelected(ledger.Entries[1]);
        Assert.Equal("1 entry selected", ledger.SelectionText);
        Assert.True(ledger.ChangeDateOfSelectedCommand.CanExecute(null));
    }

    [Fact]
    public async Task ChangeDate_MovesThePickedEntries_AndNoOthers()
    {
        var food = await CategoryAsync("Food");
        var wrong = Today.AddDays(-1);
        var a = await EntryAsync(food, 1m, date: wrong);
        var b = await EntryAsync(food, 2m, date: wrong);
        var other = await EntryAsync(food, 3m, date: wrong);
        var ledger = await ShownLedgerAsync();
        await LoadedAsync(ledger, () => ledger.Entries.Count == 3, "three entries");
        ledger.StartSelectingCommand.Execute(null);
        ledger.ToggleSelected(ledger.Entries.Single(r => r.Id == a.Id));
        ledger.ToggleSelected(ledger.Entries.Single(r => r.Id == b.Id));
        var right = Today.AddDays(-8);
        AnswerWithDate(right);

        await ledger.ChangeDateOfSelectedCommand.ExecuteAsync(null);

        Assert.Equal(right, await DateOfAsync(a.Id));
        Assert.Equal(right, await DateOfAsync(b.Id));
        Assert.Equal(wrong, await DateOfAsync(other.Id));
        var dialog = Assert.IsType<ChangeDatesViewModel>(Assert.Single(Dialogs.Shown));
        Assert.Equal(2, dialog.Count);
        Assert.True(ledger.ShowUndo);
        Assert.False(ledger.IsSelecting);
        await LoadedAsync(ledger, () => ledger.Entries.Count(r => r.Date == right) == 2, "the moved entries shown on their new date");
        Assert.Equal(0, ledger.SelectedCount);
    }

    [Fact]
    public async Task TheDialog_StartsOnTheDateTheyShare()
    {
        var food = await CategoryAsync("Food");
        var wrong = Today.AddDays(-4);
        await EntryAsync(food, 1m, date: wrong);
        await EntryAsync(food, 2m, date: wrong);
        var ledger = await ShownLedgerAsync();
        await LoadedAsync(ledger, () => ledger.Entries.Count == 2, "both entries");
        ledger.SelectAllCommand.Execute(null);
        ChangeDatesViewModel? shown = null;
        Dialogs.OnShow = dialog =>
        {
            shown = (ChangeDatesViewModel)dialog;
            return Task.FromResult(false);
        };

        await ledger.ChangeDateOfSelectedCommand.ExecuteAsync(null);

        Assert.Equal(wrong, shown!.Date);
        Assert.Equal("Change the date of 2 entries", shown.Title);
        Assert.False(ledger.ShowUndo);
        Assert.Equal(wrong, ledger.Entries[0].Date);
    }

    [Fact]
    public async Task Undo_PutsEveryEntryBackOnItsOwnDate()
    {
        var food = await CategoryAsync("Food");
        var a = await EntryAsync(food, 1m, date: Today.AddDays(-1));
        var b = await EntryAsync(food, 2m, date: Today.AddDays(-2));
        var ledger = await ShownLedgerAsync();
        await LoadedAsync(ledger, () => ledger.Entries.Count == 2, "both entries");
        ledger.SelectAllCommand.Execute(null);
        AnswerWithDate(Today.AddDays(-9));
        await ledger.ChangeDateOfSelectedCommand.ExecuteAsync(null);
        Assert.Equal("2 entries moved to " + Format.FormatMediumDate(Today.AddDays(-9)), ledger.UndoMessage);

        await ledger.UndoCommand.ExecuteAsync(null);

        Assert.Equal(Today.AddDays(-1), await DateOfAsync(a.Id));
        Assert.Equal(Today.AddDays(-2), await DateOfAsync(b.Id));
        Assert.False(ledger.ShowUndo);
    }

    [Fact]
    public async Task ADateInTheFuture_IsAskedAbout_AndNoMeansNoChange()
    {
        var food = await CategoryAsync("Food");
        var a = await EntryAsync(food, 1m);
        var ledger = await ShownLedgerAsync();
        await LoadedAsync(ledger, () => ledger.Entries.Count == 1, "the entry");
        ledger.SelectAllCommand.Execute(null);
        Dialogs.ConfirmAnswer = false;
        var stayedOpen = false;
        Dialogs.OnShow = async dialog =>
        {
            var change = (ChangeDatesViewModel)dialog;
            change.Date = Today.AddYears(5);
            await change.SaveCommand.ExecuteAsync(null);
            stayedOpen = change.SavedDate is null;
            return false;
        };

        await ledger.ChangeDateOfSelectedCommand.ExecuteAsync(null);

        Assert.True(stayedOpen);
        Assert.Single(Dialogs.Questions);
        Assert.Equal(Today, await DateOfAsync(a.Id));
    }
}
