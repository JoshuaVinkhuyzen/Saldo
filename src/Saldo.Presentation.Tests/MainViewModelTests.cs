using Saldo.Core.Diagnostics;
using Saldo.Core.Enums;
using Saldo.Core.Services;
using Saldo.Presentation.Services;
using Saldo.Presentation.Tests.TestSupport;
using Saldo.Presentation.ViewModels;

namespace Saldo.Presentation.Tests;

/// <summary>
/// The shell: the five destinations and Settings, Back, the drill-down from Analytics to the
/// Ledger and back, and Getting started's list of what it can explain.
/// </summary>
public class MainViewModelTests : ViewModelTest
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
    public async Task Starting_MakesTheBuiltIns_AndShowsTheLedger()
    {
        var shell = Shell();

        await shell.StartAsync();

        Assert.Same(shell.LedgerViewModel, shell.CurrentViewModel);
        Assert.Equal("Ledger", shell.CurrentPageKey);
        Assert.True(Item(shell, "Ledger").IsSelected);
        Assert.False(shell.CanGoBack);
        var builtIns = await Db.Categories.GetPortfolioCategoriesAsync();
        Assert.Equal([PortfolioCategory.Investment, PortfolioCategory.Pension], builtIns.Select(c => c.PortfolioCategory).Order());
        Assert.Equal(["Ledger", "Analytics", "Investments", "Debt", "Emergency fund"], shell.NavItems.Select(i => i.Label));
    }

    [Fact]
    public async Task Navigating_ShowsThePage_MarksItsItem_AndCanGoBack()
    {
        var shell = Shell();
        await shell.StartAsync();

        shell.NavigateCommand.Execute(Item(shell, "Analytics"));

        Assert.Same(shell.AnalyticsViewModel, shell.CurrentViewModel);
        Assert.Equal("Analytics", shell.CurrentPageKey);
        Assert.Equal(["Analytics"], shell.NavItems.Append(shell.SettingsNavItem).Where(i => i.IsSelected).Select(i => i.PageKey));
        Assert.True(shell.CanGoBack);

        shell.GoBackCommand.Execute(null);

        Assert.Same(shell.LedgerViewModel, shell.CurrentViewModel);
        Assert.True(Item(shell, "Ledger").IsSelected);
        Assert.False(Item(shell, "Analytics").IsSelected);
        Assert.False(shell.CanGoBack);
    }

    [Fact]
    public async Task NavigatingToThePageAlreadyShown_IsNoStepToGoBackTo()
    {
        var shell = Shell();
        await shell.StartAsync();

        shell.NavigateCommand.Execute(Item(shell, "Ledger"));

        Assert.False(shell.CanGoBack);
    }

    [Fact]
    public async Task GoingBackWithNowhereToGo_StaysPut()
    {
        var shell = Shell();
        await shell.StartAsync();

        shell.GoBackCommand.Execute(null);

        Assert.Same(shell.LedgerViewModel, shell.CurrentViewModel);
    }

    [Fact]
    public async Task NavigateTo_TakesAGuidesPageName()
    {
        var shell = Shell();
        await shell.StartAsync();

        shell.NavigateTo("EmergencyFund");
        Assert.Same(shell.EmergencyFundViewModel, shell.CurrentViewModel);

        shell.NavigateTo("Settings");
        Assert.Same(shell.SettingsViewModel, shell.CurrentViewModel);
        Assert.True(shell.SettingsNavItem.IsSelected);

        shell.NavigateTo("Nowhere");
        Assert.Same(shell.SettingsViewModel, shell.CurrentViewModel);
    }

    [Fact]
    public async Task ADoubleClickedFigure_OpensTheLedgerOnItsEntries_AndBackReturnsToAnalytics()
    {
        var food = await CategoryAsync("Food");
        await EntryAsync(food, 25m, date: new DateOnly(2026, 2, 3));
        await EntryAsync(food, 90m, date: Today);
        var shell = Shell();
        await shell.StartAsync();
        shell.NavigateCommand.Execute(Item(shell, "Analytics"));
        var analytics = shell.AnalyticsViewModel;
        await Until.TrueAsync(analytics, () => analytics.HasRows && !analytics.IsLoading, "the pivot loaded");

        analytics.RequestDrillDown(analytics.Rows.Single(), 0);

        var ledger = shell.LedgerViewModel;
        Assert.Same(ledger, shell.CurrentViewModel);
        await Until.TrueAsync(ledger, () => !ledger.IsLoading && ledger.Entries.Count == 1, "February's food alone");
        Assert.True(ledger.IsDrillDown);
        Assert.Equal("Food · Feb 2026", ledger.PeriodLabel);

        // The banner's "Back to Analytics".
        ledger.GoBackCommand.Execute(null);

        Assert.Same(analytics, shell.CurrentViewModel);
    }

    [Fact]
    public async Task ManageHoldings_OpensSettingsOnItsCategoriesTab()
    {
        var shell = Shell();
        await shell.StartAsync();
        shell.NavigateCommand.Execute(Item(shell, "Investments"));

        shell.InvestmentViewModel.ManageHoldingsCommand.Execute(null);

        Assert.Same(shell.SettingsViewModel, shell.CurrentViewModel);
        Assert.Equal(SettingsTab.Categories, shell.SettingsViewModel.Tab);

        shell.GoBackCommand.Execute(null);
        Assert.Same(shell.InvestmentViewModel, shell.CurrentViewModel);
    }

    // ---- Getting started -----------------------------------------------------------------------

    [Fact]
    public void GettingStarted_OffersEveryPagesGuide_AndTheSetup()
    {
        var pageKeys = GuideChooserViewModel.Choices.Select(c => c.Key).Where(k => k != GuideChooserViewModel.SetupKey).ToList();

        Assert.Equal(Guides.Pages.Keys.Order(), pageKeys.Order());
        Assert.Contains(GuideChooserViewModel.Choices, c => c.Key == GuideChooserViewModel.SetupKey);

        // Every choice is a page the shell can go to by that name.
        var shell = Shell();
        Assert.All(pageKeys, key => Assert.Single(shell.NavItems.Append(shell.SettingsNavItem), i => i.PageKey == key));
    }

    [Fact]
    public void ChoosingAGuide_ClosesWithIt_AndCancelClosesWithNothing()
    {
        var chooser = new GuideChooserViewModel();
        bool? closedWith = null;
        chooser.RequestClose += (_, done) => closedWith = done;
        var analytics = GuideChooserViewModel.Choices.Single(c => c.Key == "Analytics");

        chooser.ChooseCommand.Execute(analytics);

        Assert.True(closedWith);
        Assert.Same(analytics, chooser.Chosen);

        var other = new GuideChooserViewModel();
        other.RequestClose += (_, done) => closedWith = done;
        other.CancelCommand.Execute(null);
        Assert.False(closedWith);
        Assert.Null(other.Chosen);
    }
}
