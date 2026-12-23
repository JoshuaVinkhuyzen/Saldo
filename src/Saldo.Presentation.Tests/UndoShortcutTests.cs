using Microsoft.EntityFrameworkCore;
using Saldo.Core.Diagnostics;
using Saldo.Core.Entities;
using Saldo.Core.Services;
using Saldo.Presentation.Services;
using Saldo.Presentation.Tests.TestSupport;
using Saldo.Presentation.ViewModels;

namespace Saldo.Presentation.Tests;

/// <summary>
/// Ctrl+Z (after 0.6.0): takes back what the page on screen offers to undo, as its Undo button
/// does, and nothing else; and the Ledger's offer after an entry is added or changed, which
/// makes Ctrl+Z useful right after a slip in the entry dialog.
/// </summary>
public class UndoShortcutTests : ViewModelTest
{
    private MainViewModel Shell() => new(
        new LedgerViewModel(Db.Entries, Db.Categories, Db.Analytics, Db.StartingBalance, Db.BalanceChecks, Dialogs, Db.Settings, Format, Clock),
        new AnalyticsViewModel(Db.Analytics, Format, Clock),
        new EmergencyFundViewModel(Db.EmergencyFund, Db.StartingBalance, Db.BalanceChecks, Dialogs, Format, Clock),
        new InvestmentViewModel(Db.Investments, Db.Categories, Db.Settings, Dialogs, Format, Clock),
        new DebtViewModel(Db.Debts, Db.Categories, Dialogs, Format, Clock),
        new SettingsViewModel(
            new FormatSettingsService(Db.Settings), Format, Db.Settings, Db.Backups, Dialogs, Platform, Theme,
            Db.Paths, new StartupState(), NullLog.Instance, Clock, new CategoryManagementViewModel(Db.Categories)),
        Db.Categories, Dialogs);

    private static NavItem Item(MainViewModel shell, string pageKey) =>
        shell.NavItems.Append(shell.SettingsNavItem).Single(i => i.PageKey == pageKey);

    private static Task LoadedAsync(LedgerViewModel ledger, Func<bool> condition, string what) =>
        Until.TrueAsync(ledger, () => !ledger.IsLoading && condition(), what);

    private async Task<Entry?> StoredAsync(int id)
    {
        await using var context = await Db.ContextFactory.CreateDbContextAsync();
        return await context.Entries.AsNoTracking().SingleOrDefaultAsync(e => e.Id == id);
    }

    private async Task<MainViewModel> ShellWithLedgerAsync()
    {
        var shell = Shell();
        await shell.StartAsync();
        await shell.LedgerViewModel.Settled;
        return shell;
    }

    [Fact]
    public async Task AfterADelete_CtrlZ_BringsTheEntryBack()
    {
        var food = await CategoryAsync("Food");
        var stored = await EntryAsync(food, 12.50m);
        var shell = await ShellWithLedgerAsync();
        var ledger = shell.LedgerViewModel;
        await LoadedAsync(ledger, () => ledger.Entries.Count == 1, "the entry shown");

        await ledger.DeleteEntryCommand.ExecuteAsync(ledger.Entries.Single());
        await LoadedAsync(ledger, () => ledger.Entries.Count == 0, "the entry gone");
        Assert.True(ledger.ShowUndo);

        await shell.UndoCommand.ExecuteAsync(null);

        await LoadedAsync(ledger, () => ledger.Entries.Count == 1, "the entry back");
        Assert.Equal(stored.Id, ledger.Entries.Single().Id);
        Assert.False(ledger.ShowUndo);
    }

    [Fact]
    public async Task WithNothingOnOffer_CtrlZ_ChangesNothing()
    {
        var food = await CategoryAsync("Food");
        await EntryAsync(food, 12.50m);
        var shell = await ShellWithLedgerAsync();
        var ledger = shell.LedgerViewModel;
        await LoadedAsync(ledger, () => ledger.Entries.Count == 1, "the entry shown");

        await shell.UndoCommand.ExecuteAsync(null);

        Assert.Single(ledger.Entries);
        Assert.Empty(Dialogs.Shown);
        Assert.Empty(Dialogs.Questions);
    }

    [Fact]
    public async Task AnOfferGoneByHand_IsNotTakenBackByCtrlZ()
    {
        var food = await CategoryAsync("Food");
        await EntryAsync(food, 12.50m);
        var shell = await ShellWithLedgerAsync();
        var ledger = shell.LedgerViewModel;
        await LoadedAsync(ledger, () => ledger.Entries.Count == 1, "the entry shown");
        await ledger.DeleteEntryCommand.ExecuteAsync(ledger.Entries.Single());
        await LoadedAsync(ledger, () => ledger.Entries.Count == 0, "the entry gone");

        ledger.DismissUndoCommand.Execute(null);
        await shell.UndoCommand.ExecuteAsync(null);

        await ledger.Settled;
        Assert.Empty(ledger.Entries);
    }

    [Fact]
    public async Task OnAnotherPage_CtrlZ_LeavesTheLedgersOfferAlone()
    {
        var food = await CategoryAsync("Food");
        await EntryAsync(food, 12.50m);
        var shell = await ShellWithLedgerAsync();
        var ledger = shell.LedgerViewModel;
        await LoadedAsync(ledger, () => ledger.Entries.Count == 1, "the entry shown");
        await ledger.DeleteEntryCommand.ExecuteAsync(ledger.Entries.Single());
        await LoadedAsync(ledger, () => ledger.Entries.Count == 0, "the entry gone");

        shell.NavigateCommand.Execute(Item(shell, "Analytics"));
        await shell.UndoCommand.ExecuteAsync(null);

        Assert.True(ledger.ShowUndo);
        shell.NavigateCommand.Execute(Item(shell, "Ledger"));
        await ledger.Settled;
        Assert.Empty(ledger.Entries);
    }

    [Fact]
    public async Task WhileADialogIsOpen_CtrlZ_DoesNothing()
    {
        var food = await CategoryAsync("Food");
        await EntryAsync(food, 12.50m);
        var shell = await ShellWithLedgerAsync();
        var ledger = shell.LedgerViewModel;
        await LoadedAsync(ledger, () => ledger.Entries.Count == 1, "the entry shown");
        await ledger.DeleteEntryCommand.ExecuteAsync(ledger.Entries.Single());
        await LoadedAsync(ledger, () => ledger.Entries.Count == 0, "the entry gone");

        Dialogs.IsDialogOpen = true;
        await shell.UndoCommand.ExecuteAsync(null);

        Assert.True(ledger.ShowUndo);
        await ledger.Settled;
        Assert.Empty(ledger.Entries);
    }

    [Fact]
    public async Task AnAddedEntry_IsOffered_AndCtrlZ_TakesItBack()
    {
        var food = await CategoryAsync("Food");
        var shell = await ShellWithLedgerAsync();
        var ledger = shell.LedgerViewModel;
        Dialogs.OnShow = async dialog =>
        {
            var entry = (EntryEditViewModel)dialog;
            entry.Date = Today;
            entry.SelectedCategory = entry.AvailableCategories.Single(c => c.Id == food.Id);
            entry.AmountText = "12,50";
            await entry.SaveCommand.ExecuteAsync(null);
            return true;
        };

        await shell.NewEntryCommand.ExecuteAsync(null);
        await LoadedAsync(ledger, () => ledger.Entries.Count == 1, "the new entry shown");
        var id = ledger.Entries.Single().Id;
        Assert.True(ledger.ShowUndo);
        Assert.Equal("Entry added: " + Format.FormatMoney(12.50m) + " · Food", ledger.UndoMessage);

        await shell.UndoCommand.ExecuteAsync(null);

        await LoadedAsync(ledger, () => ledger.Entries.Count == 0, "the new entry taken back");
        Assert.Null(await StoredAsync(id));
    }

    [Fact]
    public async Task EntriesAddedOneAfterAnother_AreTakenBackTogether_ButNotOneAlreadyTakenBack()
    {
        var food = await CategoryAsync("Food");
        var kept = await EntryAsync(food, 5m);
        var shell = await ShellWithLedgerAsync();
        var ledger = shell.LedgerViewModel;
        Dialogs.OnShow = async dialog =>
        {
            var entry = (EntryEditViewModel)dialog;
            entry.Date = Today;
            entry.SelectedCategory = entry.AvailableCategories.Single(c => c.Id == food.Id);
            foreach (var amount in new[] { "1", "2", "3" })
            {
                entry.AmountText = amount;
                await entry.SaveAndAddAnotherCommand.ExecuteAsync(null);
            }

            await entry.UndoLastCommand.ExecuteAsync(null);
            return false;
        };

        await shell.NewEntryCommand.ExecuteAsync(null);
        await LoadedAsync(ledger, () => ledger.Entries.Count == 3, "two new entries shown");
        Assert.Equal("2 entries added", ledger.UndoMessage);

        await shell.UndoCommand.ExecuteAsync(null);

        await LoadedAsync(ledger, () => ledger.Entries.Count == 1, "both taken back");
        Assert.Equal(kept.Id, ledger.Entries.Single().Id);
    }

    [Fact]
    public async Task AChangedEntry_IsOffered_AndCtrlZ_PutsEveryFieldBack()
    {
        var food = await CategoryAsync("Food");
        var lunch = await SubcategoryAsync(food, "Lunch");
        var travel = await CategoryAsync("Travel");
        var stored = await EntryAsync(food, 12.50m, date: Today.AddDays(-3), subcategory: lunch, oneOff: true, description: "Sandwich");
        var shell = await ShellWithLedgerAsync();
        var ledger = shell.LedgerViewModel;
        await LoadedAsync(ledger, () => ledger.Entries.Count == 1, "the entry shown");
        Dialogs.OnShow = async dialog =>
        {
            var entry = (EntryEditViewModel)dialog;
            entry.Date = Today;
            entry.SelectedCategory = entry.AvailableCategories.Single(c => c.Id == travel.Id);
            entry.AmountText = "40";
            entry.Description = "Train";
            await entry.SaveCommand.ExecuteAsync(null);
            return true;
        };

        await ledger.EditEntryCommand.ExecuteAsync(ledger.Entries.Single());
        await LoadedAsync(ledger, () => ledger.TotalExpense == 40m, "the change counted");
        Assert.Equal("Entry changed: " + Format.FormatMoney(40m) + " · Travel", ledger.UndoMessage);

        await shell.UndoCommand.ExecuteAsync(null);

        await LoadedAsync(ledger, () => ledger.TotalExpense == 12.50m, "the change taken back");
        var back = await StoredAsync(stored.Id);
        Assert.NotNull(back);
        Assert.Equal(Today.AddDays(-3), back.Date);
        Assert.Equal(12.50m, back.Amount);
        Assert.Equal(food.Id, back.CategoryId);
        Assert.Equal(lunch.Id, back.SubcategoryId);
        Assert.Equal("Sandwich", back.Description);
        Assert.True(back.IsOneTimeBigExpense);
    }

    [Fact]
    public async Task ACancelledEdit_OffersNothing()
    {
        var food = await CategoryAsync("Food");
        await EntryAsync(food, 12.50m);
        var shell = await ShellWithLedgerAsync();
        var ledger = shell.LedgerViewModel;
        await LoadedAsync(ledger, () => ledger.Entries.Count == 1, "the entry shown");
        Dialogs.OnShow = _ => Task.FromResult(false);

        await ledger.EditEntryCommand.ExecuteAsync(ledger.Entries.Single());

        Assert.False(ledger.ShowUndo);
    }

    [Fact]
    public async Task OnTheDebtPage_CtrlZ_TakesBackANewDebt()
    {
        await Db.Categories.EnsureFixedCategoriesAsync();
        var shell = await ShellWithLedgerAsync();
        shell.NavigateCommand.Execute(Item(shell, "Debt"));
        var page = shell.DebtViewModel;
        await page.Settled;
        Dialogs.OnShow = async dialog =>
        {
            var add = Assert.IsType<DebtEditViewModel>(dialog);
            add.Name = add.Suggestions[1];
            add.OwedText = "8.000";
            await add.SaveCommand.ExecuteAsync(null);
            return true;
        };
        await page.AddDebtCommand.ExecuteAsync(null);
        await Until.TrueAsync(page, () => page.HasDebts, "the new debt shown");

        await shell.UndoCommand.ExecuteAsync(null);

        await Until.TrueAsync(page, () => !page.HasDebts, "the debt taken back");
    }
}
