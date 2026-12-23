using Saldo.Core.Diagnostics;
using Saldo.Core.Services;
using Saldo.Presentation.Services;
using Saldo.Presentation.Tests.TestSupport;
using Saldo.Presentation.ViewModels;

namespace Saldo.Presentation.Tests;

/// <summary>
/// What Ctrl+N and Ctrl+F run (0.5.0): the shell's "a new entry from any page" and "the filter,
/// going to the Ledger first", and the rule that neither opens a dialog on top of one. The keys
/// themselves are read by <c>ShellView</c>; there is nothing to test of them without a window.
/// </summary>
public class KeyboardShortcutTests : ViewModelTest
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

    // ---- Ctrl+N --------------------------------------------------------------------------------

    [Fact]
    public async Task NewEntry_OnTheLedger_OpensTheEntryDialog()
    {
        var shell = Shell();
        await shell.StartAsync();

        await shell.NewEntryCommand.ExecuteAsync(null);

        Assert.IsType<EntryEditViewModel>(Assert.Single(Dialogs.Shown));
        Assert.Same(shell.LedgerViewModel, shell.CurrentViewModel);
    }

    [Theory]
    [InlineData("Analytics")]
    [InlineData("Investments")]
    [InlineData("Debt")]
    [InlineData("EmergencyFund")]
    [InlineData("Settings")]
    public async Task NewEntry_FromAnyOtherPage_OpensTheEntryDialog_AndStaysOnThatPage(string page)
    {
        var shell = Shell();
        await shell.StartAsync();
        shell.NavigateCommand.Execute(Item(shell, page));
        var current = shell.CurrentViewModel;

        await shell.NewEntryCommand.ExecuteAsync(null);

        Assert.IsType<EntryEditViewModel>(Assert.Single(Dialogs.Shown));
        Assert.Same(current, shell.CurrentViewModel);
    }

    [Fact]
    public async Task NewEntry_WhileADialogIsOpen_OpensNothing()
    {
        var shell = Shell();
        await shell.StartAsync();
        Dialogs.IsDialogOpen = true;

        await shell.NewEntryCommand.ExecuteAsync(null);

        Assert.Empty(Dialogs.Shown);
    }

    [Fact]
    public async Task NewEntry_PressedAgainWhileOpening_OpensOneDialog_AndFilterOpensNothingOnTop()
    {
        var shell = Shell();
        await shell.StartAsync();
        var release = new TaskCompletionSource<bool>();
        Dialogs.OnShow = _ => release.Task;

        var first = shell.NewEntryCommand.ExecuteAsync(null);
        await Until.TrueAsync(shell.LedgerViewModel, () => Dialogs.Shown.Count == 1, "the dialog");
        shell.NewEntryCommand.Execute(null); // the key held down: the command is still running
        Dialogs.IsDialogOpen = true; // what the real dialog layer says while the entry dialog is up
        shell.ShowFilterCommand.Execute(null);
        release.SetResult(false);
        await first;

        Assert.Single(Dialogs.Shown);
    }

    // ---- Ctrl+F --------------------------------------------------------------------------------

    [Fact]
    public async Task ShowFilter_OnTheLedger_OpensTheFilterDialog()
    {
        var shell = Shell();
        await shell.StartAsync();

        await shell.ShowFilterCommand.ExecuteAsync(null);

        Assert.IsType<EntryFilterViewModel>(Assert.Single(Dialogs.Shown));
        Assert.Same(shell.LedgerViewModel, shell.CurrentViewModel);
        Assert.False(shell.CanGoBack);
    }

    [Theory]
    [InlineData("Analytics")]
    [InlineData("Investments")]
    [InlineData("Debt")]
    [InlineData("EmergencyFund")]
    [InlineData("Settings")]
    public async Task ShowFilter_FromAnotherPage_GoesToTheLedgerFirst(string page)
    {
        var shell = Shell();
        await shell.StartAsync();
        shell.NavigateCommand.Execute(Item(shell, page));
        Assert.NotSame(shell.LedgerViewModel, shell.CurrentViewModel);

        await shell.ShowFilterCommand.ExecuteAsync(null);

        Assert.Same(shell.LedgerViewModel, shell.CurrentViewModel);
        Assert.True(Item(shell, "Ledger").IsSelected);
        Assert.IsType<EntryFilterViewModel>(Assert.Single(Dialogs.Shown));
        Assert.True(shell.CanGoBack, "Back returns to the page the shortcut was pressed on");
    }

    [Fact]
    public async Task ShowFilter_WhileADialogIsOpen_OpensNothing_AndStaysOnThePage()
    {
        var shell = Shell();
        await shell.StartAsync();
        shell.NavigateCommand.Execute(Item(shell, "Analytics"));
        Dialogs.IsDialogOpen = true;

        await shell.ShowFilterCommand.ExecuteAsync(null);

        Assert.Empty(Dialogs.Shown);
        Assert.Same(shell.AnalyticsViewModel, shell.CurrentViewModel);
    }

    [Fact]
    public async Task ShowFilter_AppliedFromAnotherPage_FiltersTheLedger()
    {
        var food = await CategoryAsync("Food");
        var shell = Shell();
        await shell.StartAsync();
        shell.NavigateCommand.Execute(Item(shell, "Settings"));
        Dialogs.OnShow = dialog =>
        {
            var filter = (EntryFilterViewModel)dialog;
            filter.Categories.Single(c => c.Id == food.Id).IsSelected = true;
            filter.ApplyCommand.Execute(null);
            return Task.FromResult(true);
        };

        await shell.ShowFilterCommand.ExecuteAsync(null);

        Assert.True(shell.LedgerViewModel.HasFilter);
        Assert.Same(shell.LedgerViewModel, shell.CurrentViewModel);
    }

    // ---- Settings → Help -----------------------------------------------------------------------

    [Fact]
    public async Task Help_ListsTheShortcuts_OnlyWhereThereIsAKeyboard()
    {
        var shell = Shell();
        await shell.StartAsync();
        Assert.True(shell.SettingsViewModel.HasKeyboard);

        Platform.HasKeyboard = false;

        Assert.False(shell.SettingsViewModel.HasKeyboard);
    }
}
