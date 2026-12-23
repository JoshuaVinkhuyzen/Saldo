using Microsoft.EntityFrameworkCore;
using Saldo.Core;
using Saldo.Core.Entities;
using Saldo.Presentation.Localization;
using Saldo.Presentation.Tests.TestSupport;
using Saldo.Presentation.ViewModels;

namespace Saldo.Presentation.Tests;

/// <summary>The entry dialog: what it makes of a typed amount, and what it asks before saving.</summary>
public class EntryEditViewModelTests : ViewModelTest
{
    /// <summary>
    /// The dialog for a new entry, as the Ledger opens it, with the date and category chosen.
    /// Both are set here every time: the dialog offers those of the entry added before, and
    /// "before" would be another test.
    /// </summary>
    private async Task<EntryEditViewModel> NewEntryDialogAsync(DateOnly? date = null)
    {
        var food = await CategoryAsync("Food");
        var dialog = new EntryEditViewModel(Db.Entries, Db.Categories, Dialogs, Format, Clock);
        await dialog.InitializeAsync();
        dialog.Date = date ?? Today;
        dialog.SelectedCategory = dialog.AvailableCategories.Single(c => c.Id == food.Id);
        return dialog;
    }

    /// <summary>Everything stored, whatever its date.</summary>
    private async Task<List<Entry>> StoredEntriesAsync()
    {
        await using var context = await Db.ContextFactory.CreateDbContextAsync();
        return await context.Entries.AsNoTracking().ToListAsync();
    }

    /// <summary>Notes how the dialog closed: true for saved, false for cancelled, null while it is still open.</summary>
    private static Func<bool?> WatchClosing(EntryEditViewModel dialog)
    {
        bool? closedWith = null;
        dialog.RequestClose += (_, done) => closedWith = done;
        return () => closedWith;
    }

    [Fact]
    public async Task ADotBeforeTwoDigits_IsTheDecimalSign_ThoughAmountsAreWrittenWithAComma()
    {
        var dialog = await NewEntryDialogAsync();
        var closedWith = WatchClosing(dialog);

        dialog.AmountText = "12.50";

        // Said while typing, so "12.50" holds no surprise: 0.1.0 read it as 1.250,00.
        Assert.Equal("= " + Format.FormatMoney(12.50m), dialog.AmountPreview);
        Assert.False(dialog.AmountInvalid);

        await dialog.SaveCommand.ExecuteAsync(null);

        Assert.Null(dialog.ErrorMessage);
        Assert.Equal(12.50m, Assert.Single(await StoredEntriesAsync()).Amount);
        Assert.True(closedWith());
    }

    [Fact]
    public async Task AnAmountAboveTheLargest_IsRefused()
    {
        var dialog = await NewEntryDialogAsync();
        var closedWith = WatchClosing(dialog);
        var tooLarge = Loc.F("That amount is too large. The most Saldo accepts is {0}.", Format.FormatMoney(Money.Largest));

        dialog.AmountText = "1000000000000";

        // No amount of further typing makes it right, so the box is marked before Save is pressed.
        Assert.True(dialog.AmountInvalid);
        Assert.Equal(tooLarge, dialog.AmountPreview);

        await dialog.SaveCommand.ExecuteAsync(null);

        Assert.True(dialog.AmountInvalid);
        Assert.Equal(tooLarge, dialog.ErrorMessage);
        Assert.Empty(await StoredEntriesAsync());
        Assert.Null(closedWith());
    }

    [Fact]
    public async Task TheLargestAmountItself_IsAccepted()
    {
        var dialog = await NewEntryDialogAsync();

        dialog.AmountText = Format.FormatAmountForEditing(Money.Largest);
        await dialog.SaveCommand.ExecuteAsync(null);

        Assert.Null(dialog.ErrorMessage);
        Assert.Equal(Money.Largest, Assert.Single(await StoredEntriesAsync()).Amount);
    }

    [Fact]
    public async Task ADateInTheFuture_IsAskedAbout_AndNotSavedWhenTheAnswerIsNo()
    {
        var tomorrow = Today.AddDays(1);
        var dialog = await NewEntryDialogAsync(tomorrow);
        var closedWith = WatchClosing(dialog);
        dialog.AmountText = "10";
        Dialogs.ConfirmAnswer = false;

        await dialog.SaveCommand.ExecuteAsync(null);

        var question = Assert.Single(Dialogs.Questions);
        Assert.Contains(Format.FormatLongDate(tomorrow), question.Message);
        Assert.Empty(await StoredEntriesAsync());

        // Back in the dialog, to change the date: not closed, and not an error either.
        Assert.Null(closedWith());
        Assert.Null(dialog.ErrorMessage);
    }

    [Fact]
    public async Task ADateInTheFuture_IsSavedOnceTheAnswerIsYes()
    {
        var tomorrow = Today.AddDays(1);
        var dialog = await NewEntryDialogAsync(tomorrow);
        var closedWith = WatchClosing(dialog);
        dialog.AmountText = "10";
        Dialogs.ConfirmAnswer = true;

        await dialog.SaveCommand.ExecuteAsync(null);

        Assert.Single(Dialogs.Questions);
        Assert.Equal(tomorrow, Assert.Single(await StoredEntriesAsync()).Date);
        Assert.True(closedWith());
    }

    [Fact]
    public async Task ADateOfToday_IsSavedWithoutAsking()
    {
        var dialog = await NewEntryDialogAsync(Today);
        dialog.AmountText = "10";

        await dialog.SaveCommand.ExecuteAsync(null);

        Assert.Empty(Dialogs.Questions);
        Assert.Single(await StoredEntriesAsync());
    }

    [Fact]
    public async Task TheType_IsTwoPills_ExpenseFirst()
    {
        var dialog = await NewEntryDialogAsync();
        Assert.True(dialog.IsExpense);
        Assert.False(dialog.IsIncome);

        dialog.IsIncome = true;
        Assert.Equal(Saldo.Core.Enums.EntryType.Income, dialog.Type);
        Assert.False(dialog.IsExpense);

        // The other pill letting go changes nothing by itself.
        dialog.IsExpense = false;
        Assert.Equal(Saldo.Core.Enums.EntryType.Income, dialog.Type);

        dialog.IsExpense = true;
        Assert.Equal(Saldo.Core.Enums.EntryType.Expense, dialog.Type);
        Assert.False(dialog.IsIncome);
    }
}
