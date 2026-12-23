using Saldo.Core.Diagnostics;
using Saldo.Core.Services;
using Saldo.Presentation.Services;
using Saldo.Presentation.Tests.TestSupport;
using Saldo.Presentation.ViewModels;

namespace Saldo.Presentation.Tests;

/// <summary>
/// A phone's Back: from any page other than the Ledger to the Ledger (0.4.0); never out of the app,
/// and from a drill-down back to where it came from, the Ledger's filters cleared (0.6.0).
/// </summary>
public class PhoneBackTests : ViewModelTest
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

    [Fact]
    public async Task OnTheLedger_BackEndsPickingEntries_First()
    {
        var shell = Shell();
        await shell.StartAsync();
        shell.LedgerViewModel.StartSelectingCommand.Execute(null);

        Assert.True(shell.BackToLedger());

        Assert.False(shell.LedgerViewModel.IsSelecting);
        Assert.False(shell.LedgerViewModel.ShowsSelectionBar);
    }

    [Fact]
    public async Task OnTheLedger_BackNeverLeavesTheApp()
    {
        var shell = Shell();
        await shell.StartAsync();

        Assert.True(shell.BackToLedger());
        Assert.True(shell.BackToLedger());
        Assert.Same(shell.LedgerViewModel, shell.CurrentViewModel);
    }

    [Fact]
    public async Task OnTheLedger_BackClearsAFilterFirst()
    {
        var food = await CategoryAsync("Food");
        await EntryAsync(food, 25m, date: Today);
        var shell = Shell();
        await shell.StartAsync();
        var ledger = shell.LedgerViewModel;
        await Until.TrueAsync(ledger, () => ledger.HasEntries && !ledger.IsLoading, "the entry");
        ledger.FilterByCategoryCommand.Execute(ledger.Entries.Single());
        Assert.True(ledger.HasFilter);

        Assert.True(shell.BackToLedger());

        Assert.False(ledger.HasFilter);
        Assert.Same(ledger, shell.CurrentViewModel);
    }

    [Fact]
    public async Task FromAnyOtherPage_BackGoesStraightToTheLedger_NotThroughTheHistory()
    {
        var shell = Shell();
        await shell.StartAsync();
        shell.NavigateCommand.Execute(Item(shell, "Analytics"));
        shell.NavigateCommand.Execute(Item(shell, "Investments"));
        shell.NavigateCommand.Execute(Item(shell, "Settings"));

        Assert.True(shell.BackToLedger());

        Assert.Same(shell.LedgerViewModel, shell.CurrentViewModel);
        Assert.True(Item(shell, "Ledger").IsSelected);
        Assert.False(Item(shell, "Settings").IsSelected);
    }

    [Fact]
    public async Task FromADrillThrough_BackReturnsToAnalytics_AndTheLedgerDropsItsFilters()
    {
        var food = await CategoryAsync("Food");
        await EntryAsync(food, 25m, date: Today);
        await EntryAsync(food, 10m, date: Today.AddMonths(-3));
        var shell = Shell();
        await shell.StartAsync();
        var ledger = shell.LedgerViewModel;
        await Until.TrueAsync(ledger, () => !ledger.IsLoading, "the Ledger loaded");
        shell.NavigateCommand.Execute(Item(shell, "Analytics"));
        var analytics = shell.AnalyticsViewModel;
        await Until.TrueAsync(analytics, () => analytics.HasRows && !analytics.IsLoading, "the pivot loaded");
        analytics.RequestDrillDown(analytics.Rows.Single(), 0);
        Assert.Same(ledger, shell.CurrentViewModel);
        Assert.True(ledger.IsDrillDown);
        Assert.True(ledger.CanClearFilters);

        Assert.True(shell.BackToLedger());

        Assert.Same(analytics, shell.CurrentViewModel);
        Assert.False(ledger.IsDrillDown);
        Assert.False(ledger.CanClearFilters);
        Assert.Equal(DateRangePreset.Month, ledger.Preset);

        // The Ledger, opened again, shows its whole past month.
        Assert.True(shell.BackToLedger());
        await Until.TrueAsync(ledger, () => !ledger.IsLoading && ledger.Entries.Count == 1, "the past month");
        Assert.Equal((Today.AddMonths(-1).AddDays(1), Today), (ledger.FromDate, ledger.ToDate));
    }

    [Fact]
    public async Task ClearFilters_OnADrillThrough_ShowsThePeriodFromBefore()
    {
        var food = await CategoryAsync("Food");
        await EntryAsync(food, 25m, date: Today);
        var shell = Shell();
        await shell.StartAsync();
        var ledger = shell.LedgerViewModel;
        ledger.SelectPresetCommand.Execute(DateRangePreset.Year);
        await Until.TrueAsync(ledger, () => !ledger.IsLoading && ledger.Preset == DateRangePreset.Year, "the past year");
        shell.NavigateCommand.Execute(Item(shell, "Analytics"));
        var analytics = shell.AnalyticsViewModel;
        await Until.TrueAsync(analytics, () => analytics.HasRows && !analytics.IsLoading, "the pivot loaded");
        analytics.RequestDrillDown(analytics.Rows.Single(), 0);

        await ledger.ClearFilterCommand.ExecuteAsync(null);

        Assert.False(ledger.IsDrillDown);
        Assert.Equal(DateRangePreset.Year, ledger.Preset);
        Assert.Equal((Today.AddYears(-1).AddDays(1), Today), (ledger.FromDate, ledger.ToDate));
        Assert.Same(ledger, shell.CurrentViewModel);
    }
}
