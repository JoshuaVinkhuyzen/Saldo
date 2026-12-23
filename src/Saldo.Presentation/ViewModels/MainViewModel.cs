using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Saldo.Core.Services;
using Saldo.Presentation.Services;

namespace Saldo.Presentation.ViewModels;

public partial class MainViewModel : ObservableObject
{
    [ObservableProperty]
    private ObservableObject _currentViewModel;

    public ObservableCollection<NavItem> NavItems { get; } = [];

    public LedgerViewModel LedgerViewModel { get; }

    public AnalyticsViewModel AnalyticsViewModel { get; }

    public EmergencyFundViewModel EmergencyFundViewModel { get; }

    public InvestmentViewModel InvestmentViewModel { get; }

    public DebtViewModel DebtViewModel { get; }

    public SettingsViewModel SettingsViewModel { get; }

    /// <summary>Sits at the foot of the sidebar, where the File/Edit/Tools/Help menus used to be.</summary>
    public NavItem SettingsNavItem { get; }

    public MainViewModel(
        LedgerViewModel ledgerViewModel,
        AnalyticsViewModel analyticsViewModel,
        EmergencyFundViewModel emergencyFundViewModel,
        InvestmentViewModel investmentViewModel,
        DebtViewModel debtViewModel,
        SettingsViewModel settingsViewModel,
        ICategoryService categories,
        IDialogService dialogs)
    {
        _categories = categories;
        _dialogs = dialogs;
        LedgerViewModel = ledgerViewModel;
        AnalyticsViewModel = analyticsViewModel;
        EmergencyFundViewModel = emergencyFundViewModel;
        InvestmentViewModel = investmentViewModel;
        DebtViewModel = debtViewModel;
        SettingsViewModel = settingsViewModel;
        _currentViewModel = LedgerViewModel;

        NavItems.Add(new NavItem("Ledger", "Ledger", LedgerViewModel) { IsSelected = true });
        NavItems.Add(new NavItem("Analytics", "Analytics", AnalyticsViewModel));
        NavItems.Add(new NavItem("Investments", "Investments", InvestmentViewModel));
        NavItems.Add(new NavItem("Debt", "Debt", DebtViewModel));
        NavItems.Add(new NavItem("Emergency fund", "EmergencyFund", EmergencyFundViewModel));

        // Categories moved into Settings (a tab) on 2026-11-11.
        SettingsNavItem = new NavItem("Settings", "Settings", SettingsViewModel);

        // The pivot asks to be taken to the Ledger when a cell is double-clicked.
        AnalyticsViewModel.DrillDownRequested += OnDrillDownRequested;
        DebtViewModel.DrillDownRequested += OnDrillDownRequested;

        // The Ledger's drill-down banner has a way back, and Investments a way to the categories.
        LedgerViewModel.BackRequested += (_, _) => GoBack();
        InvestmentViewModel.CategoriesRequested += (_, _) => ShowCategories();
        DebtViewModel.CategoriesRequested += (_, _) => ShowCategories();
    }

    /// <summary>Where Back goes. Capped, since nobody walks back fifty screens.</summary>
    private const int HistoryLimit = 50;

    private readonly List<ObservableObject> _history = [];

    /// <summary>True when there is somewhere to go back to: the Ledger shows its "Back" link then.</summary>
    public bool CanGoBack => _history.Count > 0;

    private readonly ICategoryService _categories;

    private readonly IDialogService _dialogs;

    /// <summary>
    /// Shows the page the app opens on. Called once the window is up and any first-time setup has
    /// closed: the built-in categories are made sure of first, in the language now in use.
    /// </summary>
    public async Task StartAsync()
    {
        await BuiltInCategories.EnsureAsync(_categories);

        if (CurrentViewModel is PageViewModel page)
        {
            await page.ActivateAsync();
        }
    }

    [RelayCommand]
    private void Navigate(NavItem item)
    {
        if (ReferenceEquals(item.Target, CurrentViewModel))
        {
            return;
        }

        Remember(CurrentViewModel);
        Select(item.Target);
    }

    /// <summary>Backspace and the mouse back button: return to the previous destination.</summary>
    [RelayCommand]
    private void GoBack()
    {
        if (_history.Count == 0)
        {
            return;
        }

        var previous = _history[^1];
        _history.RemoveAt(_history.Count - 1);
        LeaveDrillDown(previous);
        Select(previous);
    }

    /// <summary>
    /// Going back from a drill-down to the page it came from ends it (0.6.0): the Ledger's
    /// filters are cleared, so it shows its whole period when it is opened again.
    /// </summary>
    private void LeaveDrillDown(ObservableObject destination)
    {
        if (ReferenceEquals(CurrentViewModel, LedgerViewModel) && !ReferenceEquals(destination, LedgerViewModel))
        {
            LedgerViewModel.EndDrillDown();
        }
    }

    /// <summary>
    /// A phone's Back, once no dialog or guide is up. It never closes Saldo (0.6.0,
    /// feedback-2026-11-27; until then Back on the Ledger left the app), so the answer is always
    /// true (handled):
    /// <list type="bullet">
    /// <item>from a drill-down, back to the page it came from (Analytics, Debt), the Ledger's
    /// filters cleared;</item>
    /// <item>from any other page, to the Ledger (A-M8, 0.4.0);</item>
    /// <item>on the Ledger, picking entries ends first (the selection bar goes);</item>
    /// <item>on the Ledger, a filter is cleared if there is one; otherwise nothing happens. The
    /// phone's Home leaves Saldo.</item>
    /// </list>
    /// Windows keeps <see cref="GoBack"/>.
    /// </summary>
    public bool BackToLedger()
    {
        if (ReferenceEquals(CurrentViewModel, LedgerViewModel))
        {
            if (LedgerViewModel.ShowsSelectionBar)
            {
                LedgerViewModel.EndSelectingCommand.Execute(null);
            }
            else if (LedgerViewModel.IsDrillDown && _history.Count > 0 && !ReferenceEquals(_history[^1], LedgerViewModel))
            {
                GoBack();
            }
            else if (LedgerViewModel.CanClearFilters)
            {
                LedgerViewModel.ClearFilterCommand.Execute(null);
            }

            return true;
        }

        Navigate(NavItems[0]);
        return true;
    }

    /// <summary>
    /// Ctrl+N (0.5.0): the Add entry dialog from any page, as the Ledger's + opens it. The page on
    /// screen stays where it is; a save shows in the Ledger when it is next opened. Does nothing
    /// while a dialog is up.
    /// </summary>
    [RelayCommand]
    private async Task NewEntryAsync()
    {
        if (_dialogs.IsDialogOpen || _shortcutRunning)
        {
            return;
        }

        _shortcutRunning = true;
        try
        {
            await LedgerViewModel.AddEntryCommand.ExecuteAsync(null);
        }
        finally
        {
            _shortcutRunning = false;
        }
    }

    /// <summary>
    /// Ctrl+F (0.5.0): the Ledger's filter dialog. From another page it goes to the Ledger first,
    /// so that Apply lands on the entries it filters. Does nothing while a dialog is up.
    /// </summary>
    [RelayCommand]
    private async Task ShowFilterAsync()
    {
        if (_dialogs.IsDialogOpen || _shortcutRunning)
        {
            return;
        }

        _shortcutRunning = true;
        try
        {
            if (!ReferenceEquals(CurrentViewModel, LedgerViewModel))
            {
                Navigate(NavItems[0]);
            }

            await LedgerViewModel.OpenFilterCommand.ExecuteAsync(null);
        }
        finally
        {
            _shortcutRunning = false;
        }
    }

    /// <summary>
    /// Ctrl+Z (after 0.6.0): takes back what the page on screen offers to undo, as its Undo button
    /// does: a deleted entry, an entry added or changed, a change of date, a valuation, a debt's
    /// balance update. Only while the offer stands, and only on the page on screen: nothing is
    /// undone out of sight. Does nothing while a dialog is up.
    /// </summary>
    [RelayCommand]
    private async Task UndoAsync()
    {
        if (_dialogs.IsDialogOpen || _shortcutRunning || CurrentViewModel is not PageViewModel page)
        {
            return;
        }

        _shortcutRunning = true;
        try
        {
            await page.UndoFromShortcutAsync();
        }
        finally
        {
            _shortcutRunning = false;
        }
    }

    /// <summary>
    /// True from a shortcut's key press until its dialog is closed. A key held down, or Ctrl+F
    /// pressed while the entry dialog is still being made, must not open a second dialog before the
    /// first has reached the screen (when <see cref="IDialogService.IsDialogOpen"/> turns true).
    /// </summary>
    private bool _shortcutRunning;

    private void Remember(ObservableObject destination)
    {
        _history.Add(destination);
        if (_history.Count > HistoryLimit)
        {
            _history.RemoveAt(0);
        }
    }

    /// <summary>
    /// Makes a page the one on screen. The page decides for itself whether it has to load: only
    /// when something changed since it was last shown (see <see cref="PageViewModel"/>). Every
    /// visit used to load the page twice, once from here and once from the view.
    /// </summary>
    private void Select(ObservableObject target)
    {
        (CurrentViewModel as PageViewModel)?.Deactivate();
        CurrentViewModel = target;
        foreach (var item in NavItems.Append(SettingsNavItem))
        {
            item.IsSelected = ReferenceEquals(item.Target, target);
        }

        OnPropertyChanged(nameof(CanGoBack));
        _ = (target as PageViewModel)?.ActivateAsync();
    }

    /// <summary>The current page's name for guides: "Ledger", "Analytics", "Investments", "Debt", "EmergencyFund", "Settings".</summary>
    public string CurrentPageKey => NavItems.Append(SettingsNavItem).FirstOrDefault(i => ReferenceEquals(i.Target, CurrentViewModel))?.PageKey ?? string.Empty;

    /// <summary>Goes to a page by its guide name, as Getting started does.</summary>
    public void NavigateTo(string pageKey)
    {
        var item = NavItems.Append(SettingsNavItem).FirstOrDefault(i => i.PageKey == pageKey);
        if (item is not null)
        {
            Navigate(item);
        }
    }

    private void ShowCategories()
    {
        SettingsViewModel.Tab = SettingsTab.Categories;
        Navigate(SettingsNavItem);
    }

    private void OnDrillDownRequested(object? sender, DrillDownRequest request)
    {
        Remember(CurrentViewModel);
        LedgerViewModel.PrepareDrillDown(request);
        Select(LedgerViewModel);
    }
}
