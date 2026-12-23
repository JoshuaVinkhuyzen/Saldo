using Saldo.Presentation.Localization;
using Saldo.Presentation.Messages;
using Saldo.Presentation.Services;
using Saldo.Core;
using Saldo.Core.Analytics;
using Saldo.Core.Dtos;
using Saldo.Core.Formatting;
using Saldo.Core.Rates;
using Saldo.Core.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;

namespace Saldo.Presentation.ViewModels;

public partial class LedgerViewModel : PageViewModel
{
    private const string ChartCollapsedKey = "Ledger.ChartCollapsed";

    /// <summary>
    /// The running total's scale (0.6.0): "Fitted" or "FromZero" (the default, as before). Kept on
    /// this device only: not exported and not synced, as the rotation isn't.
    /// </summary>
    public const string ScaleKey = "Ledger.RunningTotalScale";

    private readonly IEntryService _entryService;
    private readonly ICategoryService _categoryService;
    private readonly IAnalyticsService _analyticsService;
    private readonly IStartingBalanceService _startingBalances;
    private readonly IBalanceCheckService _balanceChecks;
    private readonly IDialogService _dialogService;
    private readonly ISettingsService _settings;
    private readonly IValueFormatter _format;
    private readonly IDateTimeProvider _clock;
    private readonly IExchangeRates? _rates;

    // The running total over the whole history, read once and cut to each period shown. It is
    // only read again when an entry changes — it used to be read on every change of period.
    private CumulativeSeries? _wholeSeries;
    private int _seriesGeneration;
    private CumulativeSeries _series = CumulativeSeries.Empty;
    private DateOnly _curveFrom;
    private DateOnly _curveTo;

    // Set by a drill-down; cleared as soon as the user touches the normal filters.
    private int? _drillCategoryId;
    private int? _drillSubcategoryId;
    private bool _drillWithoutSubcategory;

    // The filter a drill-down brought (Analytics' search), dropped with the drill-down unless the
    // user has changed the filter since: "Pick a period to see everything again" means everything.
    private EntryFilter? _drillFilter;

    // What the Ledger showed before a drill-down, put back when the drill-down ends (Back, or
    // Clear filters): the period the user had, not the figure's.
    private (DateRangePreset Preset, DateOnly Anchor, DateOnly? From, DateOnly? To)? _beforeDrill;
    private bool _suppressReload;
    private bool _settingsLoaded;

    // Each load gets a number; a slower, older load must not overwrite a newer one.
    private int _loadVersion;

    // The day the range was last worked out on, to notice that it has turned (FollowTheDay).
    private DateOnly _rangeDay;

    // An entry just added, edited or restored: pointed out once the reload that shows it is done.
    private int? _highlightEntryId;

    // The Undo offer lasts this long after an add, an edit, a delete or a change of date.
    private readonly Debouncer _undoTimer = new(TimeSpan.FromSeconds(6));
    private Func<Task>? _undo;

    /// <summary>Raised after a reload that shows an entry just saved or restored, so the view can make it glow.</summary>
    public event EventHandler<EntryRow>? EntryHighlightRequested;

    /// <summary>Raised by the drill-down banner's "Back" link; the shell goes back to where it came from.</summary>
    public event EventHandler? BackRequested;

    /// <summary>
    /// Set by the view: awaited before an entry is deleted, so its row can fade out first rather
    /// than vanish. Null (no view) just deletes.
    /// </summary>
    public Func<EntryRow, Task>? RemovingEntry { get; set; }

    /// <summary>The rows shown, swapped in one go on every load so the table hears of one change and keeps its sort.</summary>
    public BulkObservableCollection<EntryRow> Entries { get; } = [];

    public bool HasEntries => Entries.Count > 0;

    /// <summary>Category, subcategory, type, amount and one-off filter, set in the filter dialog.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFilter), nameof(FilterButtonText), nameof(CanClearFilters))]
    private EntryFilter _filter = EntryFilter.None;

    /// <summary>The filter in words, shown beside the Filter button.</summary>
    [ObservableProperty]
    private string _filterSummary = string.Empty;

    public bool HasFilter => !Filter.IsEmpty;

    /// <summary>
    /// Anything narrows the entries: a filter, or a drill-down from Analytics or Debt. The Ledger
    /// then offers Clear filters beside the Filter button (0.6.0), not only in the dialog.
    /// </summary>
    public bool CanClearFilters => HasFilter || IsDrillDown;

    public string FilterButtonText => Filter.IsEmpty ? Loc.T("Filter") : Loc.F("Filter · {0}", Filter.ActiveCount);

    public IReadOnlyList<DateRangePreset> Presets { get; } = Enum.GetValues<DateRangePreset>();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsAnchorPicker), nameof(ShowsRangeLine), nameof(ShowsCustomRange), nameof(PickerMode))]
    private DateRangePreset _preset = DateRangePreset.Month;

    /// <summary>
    /// The last day of the Week/Month/Year presets, chosen with the date picker in the header:
    /// today, unless another day is picked. The period is the week, month or year up to it.
    /// </summary>
    [ObservableProperty]
    private DateOnly _anchorDate;

    /// <summary>True while entries and totals are being fetched; the figures flip meanwhile.</summary>
    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private DateOnly? _fromDate;

    [ObservableProperty]
    private DateOnly? _toDate;

    [ObservableProperty]
    private decimal _totalIncome;

    [ObservableProperty]
    private decimal _totalExpense;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NetIsNegative))]
    private decimal _net;

    /// <summary>More went out than came in: "Left over" is then written in the expense colour.</summary>
    public bool NetIsNegative => Net < 0m;

    [ObservableProperty]
    private string? _errorMessage;

    /// <summary>Names the selection — "This month", "March 2025", or what a drill-down shows.</summary>
    [ObservableProperty]
    private string _periodLabel = string.Empty;

    /// <summary>Set while the Ledger shows the entries behind an Analytics figure.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDrillDown), nameof(ShowsRunningTotal), nameof(CanClearFilters))]
    private string? _drillDownNotice;

    public bool IsDrillDown => DrillDownNotice is not null;

    /// <summary>False only for Lifetime with no entries at all: there is no range to show.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsRangeLine))]
    private bool _hasRange = true;

    /// <summary>Nothing has ever been recorded: the page then invites a first entry instead of talking about filters.</summary>
    [ObservableProperty]
    private bool _isLedgerEmpty;

    /// <summary>Why the table is empty, when it is: nothing in the period, or nothing matching the filter.</summary>
    [ObservableProperty]
    private string _emptyText = string.Empty;

    /// <summary>The period picker is shown for every preset that ends on a date.</summary>
    public bool ShowsAnchorPicker => Preset is DateRangePreset.Week or DateRangePreset.Month or DateRangePreset.Year;

    public bool ShowsCustomRange => Preset == DateRangePreset.Custom && !IsDrillDown;

    /// <summary>
    /// What the period picker lets the user choose: the period's last day. A past week, month or
    /// year can end on any day, so the calendar picks a day whatever the preset.
    /// </summary>
    public PeriodPickerMode PickerMode => PeriodPickerMode.Day;

    /// <summary>The chosen period in words, on the picker: "9 – 15 November 2026", "March 2025".</summary>
    [ObservableProperty]
    private string _pickerLabel = string.Empty;

    /// <summary>
    /// Only Lifetime says its span in words: it comes from the data and is shown nowhere else.
    /// Every other period's dates are on the picker or in the From/To fields.
    /// </summary>
    public bool ShowsRangeLine => HasRange && Preset == DateRangePreset.Lifetime;

    /// <summary>"All entries, from 1 January 2024 to 8 November 2026".</summary>
    [ObservableProperty]
    private string _rangeText = string.Empty;

    // ---- the running total ---------------------------------------------------------------------

    /// <summary>
    /// The line, as fractions of the plot: X from 0 (left) to 1, Y from 0 (top) to 1. The view
    /// scales it to whatever size the plot has; the view model knows nothing of pixels.
    /// </summary>
    [ObservableProperty]
    private IReadOnlyList<CurvePoint> _curve = [];

    /// <summary>Where zero sits, as a fraction from the top.</summary>
    [ObservableProperty]
    private double _zeroLine = 1;

    [ObservableProperty]
    private bool _hasCurve;

    /// <summary>The top of the scale, at the plot's top left.</summary>
    [ObservableProperty]
    private string _curveHigh = string.Empty;

    /// <summary>The bottom of the scale, at the plot's bottom left.</summary>
    [ObservableProperty]
    private string _curveLow = string.Empty;

    /// <summary>The balance at the end of the period.</summary>
    [ObservableProperty]
    private string _curveEnd = string.Empty;

    /// <summary>The dates at either end of the time axis.</summary>
    [ObservableProperty]
    private string _curveStartDate = string.Empty;

    [ObservableProperty]
    private string _curveEndDate = string.Empty;

    /// <summary>
    /// The running total's scale fits the line (0.6.0, feedback-2026-11-27): from its lowest to
    /// its highest point in the period, so a week's changes on a large balance can be seen. Off,
    /// the scale runs from zero (or the lowest point below it) to the highest, as it always did.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ScaleText))]
    private bool _isScaleFitted;

    /// <summary>The scale's button under the chart, naming the scale in use.</summary>
    public string ScaleText => IsScaleFitted ? Loc.T("Scale: fitted") : Loc.T("Scale: from zero");

    /// <summary>The user folded the chart away, to give the entries the room.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsRunningTotal))]
    private bool _isChartCollapsed;

    /// <summary>
    /// The running total is the whole ledger's balance, so beside "Food in March" it would only
    /// mislead: in a drill-down the card is left out.
    /// </summary>
    public bool ShowsRunningTotal => !IsDrillDown;

    /// <summary>True when the ledger has a starting balance: the running total starts from it.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StartingBalanceButtonText), nameof(OffersStartingBalance))]
    private bool _hasStartingBalance;

    /// <summary>
    /// Where the running total starts, under its title: "Starts from € 4.000,00 on 2026-01-01
    /// (starting balance)." Without one, that the line starts from zero.
    /// </summary>
    [ObservableProperty]
    private string _startingBalanceText = string.Empty;

    public string StartingBalanceButtonText => HasStartingBalance ? Loc.T("Change") : Loc.T("Add starting balance");

    /// <summary>The empty Ledger offers a starting balance beside its first entry, until there is one.</summary>
    public bool OffersStartingBalance => !HasStartingBalance;

    /// <summary>
    /// The latest balance check under the running total's title: "Last balance check: € 5.230,00 on
    /// 24 November 2026 (+€ 120,00 against Saldo's count)." Empty when there is none.
    /// </summary>
    [ObservableProperty]
    private string _balanceCheckText = string.Empty;

    /// <summary>True when the ledger has a balance check: the list of them is offered.</summary>
    [ObservableProperty]
    private bool _hasBalanceChecks;

    /// <summary>
    /// Select mode, for a phone: a tap on an entry's card picks it rather than opening it.
    /// A wide window needs none (Ctrl- and Shift-click pick rows), but has the same button.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsSelectionBar))]
    private bool _isSelecting;

    /// <summary>How many entries are picked.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsSelectionBar), nameof(SelectionText), nameof(HasSelection))]
    [NotifyCanExecuteChangedFor(nameof(ChangeDateOfSelectedCommand))]
    private int _selectedCount;

    public bool HasSelection => SelectedCount > 0;

    /// <summary>
    /// The bar over the entries that acts on the picked ones: in select mode, or once two or more
    /// rows of the table are picked (one picked row is just the row the keyboard is on).
    /// </summary>
    public bool ShowsSelectionBar => IsSelecting || SelectedCount >= 2;

    /// <summary>"3 entries selected".</summary>
    public string SelectionText => SelectedCount == 0
        ? Loc.T("Pick the entries to change")
        : Loc.Plural(SelectedCount, "{0} entry selected", "{0} entries selected");

    /// <summary>True for a few seconds after a delete, while it can still be undone.</summary>
    [ObservableProperty]
    private bool _showUndo;

    /// <summary>"Entry deleted: 12,50 Groceries".</summary>
    [ObservableProperty]
    private string _undoMessage = string.Empty;

    public LedgerViewModel(
        IEntryService entryService,
        ICategoryService categoryService,
        IAnalyticsService analyticsService,
        IStartingBalanceService startingBalances,
        IBalanceCheckService balanceChecks,
        IDialogService dialogService,
        ISettingsService settings,
        IValueFormatter formatter,
        IDateTimeProvider clock,
        IExchangeRates? rates = null)
        : base(clock)
    {
        _rates = rates;
        _entryService = entryService;
        _categoryService = categoryService;
        _analyticsService = analyticsService;
        _startingBalances = startingBalances;
        _balanceChecks = balanceChecks;
        _dialogService = dialogService;
        _settings = settings;
        _format = formatter;
        _clock = clock;

        _suppressReload = true;
        AnchorDate = clock.Today;
        _suppressReload = false;
        _rangeDay = clock.Today;
        RecomputeRange();

        // The heading and the date field are words ("This month", "november 2026"): rewrite them
        // when the language changes, without waiting for the reload.
        Loc.Changed += (_, _) =>
        {
            OnPropertyChanged(nameof(FilterButtonText));
            OnPropertyChanged(nameof(StartingBalanceButtonText));
            OnPropertyChanged(nameof(ScaleText));
            if (!IsDrillDown)
            {
                RecomputeRange();
            }
        };
    }

    protected override void OnDataChanged(DataKind kind)
    {
        if (kind == DataKind.Entries)
        {
            _wholeSeries = null;
            _seriesGeneration++;
        }
    }

    partial void OnPresetChanged(DateRangePreset value)
    {
        if (_suppressReload)
        {
            return;
        }

        ClearDrillDown();
        RecomputeRangeAndReload();
    }

    partial void OnAnchorDateChanged(DateOnly value)
    {
        if (_suppressReload)
        {
            return;
        }

        ClearDrillDown();
        RecomputeRangeAndReload();
    }

    // The From and To fields of a custom range apply as soon as they hold a date.
    partial void OnFromDateChanged(DateOnly? value) => CustomRangeChanged();

    partial void OnToDateChanged(DateOnly? value) => CustomRangeChanged();

    private void CustomRangeChanged()
    {
        if (_suppressReload || Preset != DateRangePreset.Custom || IsDrillDown)
        {
            return;
        }

        _ = LoadAsync();
    }

    /// <summary>
    /// Called by the shell before it shows the Ledger for a double-clicked Analytics figure: the
    /// entries behind that figure, and nothing else.
    /// </summary>
    public void PrepareDrillDown(DrillDownRequest request)
    {
        _drillCategoryId = request.CategoryId;
        _drillSubcategoryId = request.SubcategoryId;
        _drillWithoutSubcategory = request.WithoutSubcategory;

        // Remember the period being looked at, unless this drill-down replaces another.
        if (!IsDrillDown)
        {
            _beforeDrill = (Preset, AnchorDate, FromDate, ToDate);
        }

        _suppressReload = true;
        try
        {
            Preset = DateRangePreset.Custom;
            FromDate = request.From;
            ToDate = request.To;
        }
        finally
        {
            _suppressReload = false;
        }

        // The heading says what is shown: "Food · March 2024".
        PeriodLabel = request.Label;
        DrillDownNotice = request.CategoryId is null && request.Search.Length > 0
            ? Loc.T("The entries your search found. Pick a period to see everything again.")
            : Loc.T("The entries behind the figure you opened. Pick a period to see everything again.");
        OnPropertyChanged(nameof(ShowsCustomRange));

        // A drill-down replaces the filter rather than being narrowed by it. A search the figure
        // was counted under comes along as the filter's text, shown and clearable like any filter.
        Filter = request.Search.Length == 0 ? EntryFilter.None : new EntryFilter { Text = request.Search };
        FilterSummary = Filter.IsEmpty ? string.Empty : EntryFilterViewModel.DescribeText(Filter.Text);
        _drillFilter = Filter.IsEmpty ? null : Filter;
        MarkStale();
    }

    [RelayCommand]
    private void GoBack() => BackRequested?.Invoke(this, EventArgs.Empty);

    /// <summary>
    /// Leaving a drill-down by going back to where it came from (0.6.0, feedback-2026-11-27): the
    /// Ledger drops the drill-down and every filter, and returns to the period it showed before, so
    /// the next visit shows the whole period again. Reloads when next shown. Does nothing outside
    /// a drill-down.
    /// </summary>
    public void EndDrillDown()
    {
        if (!IsDrillDown)
        {
            return;
        }

        var before = _beforeDrill;
        ClearDrillDown();
        Filter = EntryFilter.None;
        FilterSummary = string.Empty;
        RestorePeriod(before);
        RecomputeRange();
        MarkStale();
    }

    private void RestorePeriod((DateRangePreset Preset, DateOnly Anchor, DateOnly? From, DateOnly? To)? period)
    {
        if (period is not { } before)
        {
            return;
        }

        _suppressReload = true;
        try
        {
            Preset = before.Preset;
            AnchorDate = before.Anchor;
            if (before.Preset == DateRangePreset.Custom)
            {
                FromDate = before.From;
                ToDate = before.To;
            }
        }
        finally
        {
            _suppressReload = false;
        }

        OnPropertyChanged(nameof(ShowsCustomRange));
    }

    private void ClearDrillDown()
    {
        _drillCategoryId = null;
        _drillSubcategoryId = null;
        _drillWithoutSubcategory = false;
        if (_drillFilter is not null && ReferenceEquals(Filter, _drillFilter))
        {
            Filter = EntryFilter.None;
            FilterSummary = string.Empty;
        }

        _drillFilter = null;
        _beforeDrill = null;
        DrillDownNotice = null;
        OnPropertyChanged(nameof(ShowsCustomRange));
    }

    [RelayCommand]
    private void SelectPreset(DateRangePreset preset)
    {
        // Every pill means the one up to today: the past week, month or year; one ending on
        // another day is picked with the period picker beside them.
        _suppressReload = true;
        try
        {
            AnchorDate = Today;
        }
        finally
        {
            _suppressReload = false;
        }

        if (Preset == preset)
        {
            // Re-clicking the selected pill still applies it: it returns to today, and a
            // drill-down is cleared.
            ClearDrillDown();
            RecomputeRangeAndReload();
            return;
        }

        Preset = preset;
    }

    /// <summary>Switches the running total between its two scales, and remembers the choice.</summary>
    [RelayCommand]
    private Task ToggleScaleAsync() => UseScaleAsync(!IsScaleFitted);

    /// <summary>Sets the running total's scale, redraws the line, and remembers the choice on this device.</summary>
    private async Task UseScaleAsync(bool fitted)
    {
        IsScaleFitted = fitted;
        BuildCurve();
        try
        {
            await _settings.SetAsync(ScaleKey, IsScaleFitted ? "Fitted" : "FromZero");
        }
        catch (Exception ex)
        {
            Errors.Note("The running total's scale could not be saved.", ex);
        }
    }

    [RelayCommand]
    private async Task ToggleChartAsync()
    {
        IsChartCollapsed = !IsChartCollapsed;
        try
        {
            await _settings.SetAsync(ChartCollapsedKey, IsChartCollapsed);
        }
        catch (Exception ex)
        {
            Errors.Note("The chart's folded state could not be saved.", ex);
        }
    }

    public override async Task LoadAsync()
    {
        ErrorMessage = null;
        var version = ++_loadVersion;
        IsLoading = true;
        try
        {
            if (!_settingsLoaded)
            {
                _settingsLoaded = true;
                IsChartCollapsed = await _settings.GetAsync(ChartCollapsedKey, false);
                IsScaleFitted = await _settings.GetAsync(ScaleKey) == "Fitted";
            }

            if (!IsDrillDown && Preset != DateRangePreset.Custom)
            {
                FollowTheDay();
                RecomputeRange();
            }

            IReadOnlyCollection<int>? categoryFilter = null;
            IReadOnlyCollection<int>? subcategoryFilter = null;
            if (_drillCategoryId is not null)
            {
                categoryFilter = [_drillCategoryId.Value];
                subcategoryFilter = _drillSubcategoryId is null ? null : [_drillSubcategoryId.Value];
            }

            var filter = Filter;
            var generation = _seriesGeneration;

            // Lifetime queries open-ended so a newly added entry outside the previous bounds is
            // still found; the real first and last dates are shown once they are known.
            var isLifetime = Preset == DateRangePreset.Lifetime;
            var beginsAtKnown = false;
            DateOnly from, to;
            if (isLifetime)
            {
                (from, to) = (DateOnly.MinValue, DateOnly.MaxValue);
            }
            else if (FromDate is { } chosenFrom && ToDate is { } chosenTo)
            {
                if (chosenFrom > chosenTo)
                {
                    ErrorMessage = Loc.T("The From date is after the To date.");
                    return;
                }

                (from, to) = (chosenFrom, chosenTo);
            }
            else
            {
                ErrorMessage = Loc.T("Choose a From and a To date.");
                return;
            }

            // The services do their work off this thread, so the window stays alive meanwhile.
            var boundsTask = _entryService.GetDateBoundsAsync();
            var entriesTask = _entryService.GetEntriesAsync(from, to, categoryFilter, null, subcategoryFilter);
            var seriesTask = _wholeSeries is { } known ? Task.FromResult(known) : _analyticsService.GetCumulativeAsync();
            var startTask = _startingBalances.GetAsync();
            await Task.WhenAll(boundsTask, entriesTask, seriesTask, startTask);

            if (version != _loadVersion)
            {
                return;
            }

            var bounds = boundsTask.Result;
            var whole = seriesTask.Result;
            var start = startTask.Result;
            if (generation == _seriesGeneration)
            {
                // Still current: an entry that changed meanwhile would have moved the generation on.
                _wholeSeries = whole;
            }

            // The filter is applied in memory: it mixes categories with subcategories, amounts
            // and one-offs, and a period's entries are few. The totals follow the filter.
            var shown = filter.Apply(entriesTask.Result)
                .Where(e => !_drillWithoutSubcategory || e.SubcategoryId is null)
                .ToList();

            if (isLifetime)
            {
                HasRange = bounds is not null;
                if (bounds is { } b)
                {
                    RangeText = Loc.F("All entries, from {0} to {1}", _format.FormatMediumDate(b.First), _format.FormatMediumDate(b.Last));
                    (from, to) = (b.First, b.Last);
                }

                // Everything includes where the running total starts: a starting balance dated
                // before the first entry (or one with no entries yet) widens the line to its date.
                // So does a balance check before every entry.
                if (whole.Points.FirstOrDefault(p => p.Check is not null) is { } firstCheck && (bounds is null || firstCheck.Date < from)
                    && (start is null || firstCheck.Date < start.Date))
                {
                    from = firstCheck.Date;
                    to = bounds is null ? Today : to;
                }

                // Without a starting balance, the first balance check is the first balance Saldo
                // knows: the entries before it were counted from a zero that never was, so the line
                // begins at the check rather than rising from zero (feedback-2026-11-27: "I want it
                // to start at the initial balance check"). The table still lists every entry.
                else if (start is null && bounds is { } listed && whole.Points.FirstOrDefault(p => p.Check is not null && p.Date <= Today) is { } check
                    && check.Date > listed.First)
                {
                    from = check.Date;
                    to = to < from ? from : to;
                    beginsAtKnown = true;
                    RangeText = Loc.F("All entries, from {0} to {1}; the line starts at your first balance check, on {2}",
                        _format.FormatMediumDate(listed.First), _format.FormatMediumDate(listed.Last), _format.FormatMediumDate(check.Date));
                }

                // The same with a starting balance dated after the first entry (history entered or
                // imported from before the day Saldo was set up): the entries before it were counted
                // from a zero that never was, so the line rose from zero and leapt on the starting
                // balance's day. It begins there instead, at that day's total; a balance check can't
                // come before a starting balance, so this is also the first balance the user gave.
                else if (start is not null && bounds is { } earlier && start.Date > earlier.First)
                {
                    from = start.Date;
                    to = to < from ? from : to;
                    beginsAtKnown = true;
                    RangeText = Loc.F("All entries, from {0} to {1}; the line starts at your starting balance, on {2}",
                        _format.FormatMediumDate(earlier.First), _format.FormatMediumDate(earlier.Last), _format.FormatMediumDate(start.Date));
                }

                if (start is not null && (bounds is null || start.Date < from))
                {
                    from = start.Date;
                    to = bounds is null ? Today : to;

                    // The span is still the entries', and says why the line begins earlier (0.4.0).
                    if (bounds is { } entries)
                    {
                        RangeText = Loc.F("All entries, from {0} to {1}, after a starting balance on {2}",
                            _format.FormatMediumDate(entries.First), _format.FormatMediumDate(entries.Last), _format.FormatMediumDate(start.Date));
                    }
                }
            }
            else
            {
                HasRange = true;
            }

            Entries.ReplaceAll(shown.Select(e => new EntryRow(e, _format)));
            OnPropertyChanged(nameof(HasEntries));
            SelectedCount = 0;

            var summary = LedgerSummary.Of(shown);
            TotalIncome = summary.TotalIncome;
            TotalExpense = summary.TotalExpense;
            Net = summary.Net;

            // Nothing recorded: no entry at all. A starting balance alone still leaves the Ledger empty.
            IsLedgerEmpty = bounds is null && !IsDrillDown;
            ShowStartingBalance(start);
            ShowBalanceChecks(whole);
            EmptyText = !filter.IsEmpty
                ? Loc.T("No entries in this period match the filter.")
                : Loc.T("No entries in this period.");

            // The running total ignores the category filter on purpose: it is the whole picture,
            // cropped to the chosen window, not a per-category line. Like everything else it is
            // as of today: an entry dated ahead is listed, but not in the balance until its day.
            _series = isLifetime && bounds is null && start is null && !HasBalanceChecks ? CumulativeSeries.Empty : whole.Crop(null, Today).Crop(from, to);
            (_curveFrom, _curveTo) = (from, to);
            _startingBalance = start is null ? null : (start.Date, start.Amount);
            _nothingBefore = !whole.Points.Any(p => p.Date < from);
            _beginsAtKnown = beginsAtKnown;
            BuildCurve();

            if (_highlightEntryId is { } highlightId)
            {
                _highlightEntryId = null;
                if (Entries.FirstOrDefault(e => e.Id == highlightId) is { } saved)
                {
                    EntryHighlightRequested?.Invoke(this, saved);
                }
            }
        }
        catch (Exception ex)
        {
            if (version == _loadVersion)
            {
                ErrorMessage = Errors.Describe(ex);
            }
        }
        finally
        {
            if (version == _loadVersion)
            {
                IsLoading = false;
            }
        }
    }

    private void ShowStartingBalance(Saldo.Core.Entities.StartingBalance? start)
    {
        HasStartingBalance = start is not null;
        StartingBalanceText = start is null
            ? Loc.T("No starting balance: the line starts from zero.")
            : Loc.F("Starts from {0} on {1} (starting balance).", _format.FormatMoney(start.Amount), _format.FormatDate(start.Date));
        StartingBalanceMenuText = start is null ? Loc.T("Add starting balance…") : Loc.T("Change starting balance…");
        ShowRunningNote();
    }

    /// <summary>The latest balance check up to today, from the running total itself.</summary>
    private void ShowBalanceChecks(CumulativeSeries whole)
    {
        var checks = whole.Points.Where(p => p.Check is not null && p.Date <= Today).ToList();
        HasBalanceChecks = checks.Count > 0;
        BalanceCheckText = checks.Count == 0
            ? string.Empty
            : checks[^1] is var last && last.Check!.Difference == 0m
                ? Loc.F("Last balance check: {0} on {1}, as Saldo counted.", _format.FormatMoney(last.Running), _format.FormatMediumDate(last.Date))
                : Loc.F("Last balance check: {0} on {1} ({2} against Saldo's count).",
                    _format.FormatMoney(last.Running), _format.FormatMediumDate(last.Date), _format.FormatSignedMoney(last.Check.Difference));
        ShowRunningNote();
    }

    /// <summary>"On this date all my money together is € X": a new balance check, for today unless the user picks another day.</summary>
    [RelayCommand]
    private async Task CheckBalanceAsync()
    {
        ErrorMessage = null;
        try
        {
            await BalanceCheckEditViewModel.OpenAsync(_balanceChecks, _dialogService, _format, _clock, rates: _rates);
        }
        catch (Exception ex)
        {
            ErrorMessage = Errors.Describe(ex);
        }
    }

    /// <summary>Every balance check, to change or remove one.</summary>
    [RelayCommand]
    private async Task ShowBalanceChecksAsync()
    {
        ErrorMessage = null;
        try
        {
            await BalanceChecksViewModel.OpenAsync(_balanceChecks, _dialogService, _format, _clock, _rates);
        }
        catch (Exception ex)
        {
            ErrorMessage = Errors.Describe(ex);
        }
    }

    /// <summary>
    /// Adds the starting balance, or changes or removes the one there is: from the running total,
    /// or from the empty Ledger.
    /// </summary>
    [RelayCommand]
    private async Task EditStartingBalanceAsync()
    {
        ErrorMessage = null;
        try
        {
            await StartingBalanceEditViewModel.OpenAsync(_startingBalances, _dialogService, _format, _clock);
        }
        catch (Exception ex)
        {
            ErrorMessage = Errors.Describe(ex);
        }
    }

    // Turns the series into a line across the plot. Kept here rather than in the view so the
    // scaling can be reasoned about (and tested); the view only stretches it to its size.
    private (DateOnly Date, decimal Amount)? _startingBalance;

    // True when the whole running total has nothing before the period: no balance was known
    // before its first point, so the line need not rise to it from zero.
    private bool _nothingBefore;

    // True when Lifetime begins at the first balance the user gave (the first balance check, or a
    // starting balance), with entries before it: the line starts at that day's total.
    private bool _beginsAtKnown;

    private void BuildCurve()
    {
        var points = _series.Points;
        var today = _clock.Today;

        // A period with nothing in it still has a balance — the one carried into it — so there is
        // a line to draw as soon as anything at all has been recorded.
        HasCurve = points.Count > 0 || _series.Opening != 0m;
        if (!HasCurve)
        {
            Curve = [];
            ZeroLine = 1;
            CurveHigh = CurveLow = CurveEnd = CurveStartDate = CurveEndDate = string.Empty;
            return;
        }

        var (from, to) = (_curveFrom, _curveTo);
        var lastKnown = points.Count > 0 ? points[^1].Date : from;

        // The line runs to today, or to the period's end when that has passed — not into days
        // that have not happened yet.
        // (The series stops at today, so no point lies beyond it.)
        var lineEnd = to < today ? to : (today < from ? from : today);
        if (lineEnd > to)
        {
            lineEnd = to;
        }

        var days = Math.Max(to.DayNumber - from.DayNumber, 1);

        // A balance check's day has two heights: what Saldo counted, then the check. Both are in the scale.
        var heights = points.Select(p => p.Running).Concat(points.Where(p => p.Check is not null).Select(p => p.Check!.Counted)).ToList();
        var highest = Math.Max(heights.Count > 0 ? heights.Max() : _series.Opening, _series.Opening);
        var lowest = Math.Min(heights.Count > 0 ? heights.Min() : _series.Opening, _series.Opening);
        if (!IsScaleFitted)
        {
            // From zero: zero is always in sight, so the line's sign is readable.
            highest = Math.Max(highest, 0m);
            lowest = Math.Min(lowest, 0m);
        }
        else
        {
            // Fitted: the line's own lowest and highest, with a little room above and below so it
            // never runs along the edge. A level line gets room of its own, so it sits mid-plot.
            var room = (highest - lowest) / 10m;
            if (room == 0m)
            {
                room = Math.Max(Math.Abs(highest) / 100m, 1m);
            }

            highest = Money.Round(highest + room);
            lowest = Money.Round(lowest - room);
        }

        // Never divide by nothing.
        var span = highest - lowest;
        if (span == 0m)
        {
            span = 1m;
        }

        double X(DateOnly date) => to == from ? 1 : Math.Clamp((date.DayNumber - from.DayNumber) / (double)days, 0, 1);
        double Y(decimal value) => 1 - (double)((value - lowest) / span);

        // It starts at the left edge with the balance carried in, steps through each day's
        // closing balance, and ends level where the line ends. So one entry, or several on one
        // day, already draw a line: from where the balance stood to where it stands.
        // But where the line's first point is the first balance Saldo knows, it begins there:
        // - a starting balance with nothing before it (W-M5, 0.4.0), on any day of the period, its
        //   first day included (0.6.1: it rose from zero when it shared the first entry's day,
        //   which is how Lifetime always shows it). It begins at the starting balance itself, then
        //   that day's entries take it to the day's close. An empty ledger with one draws it level
        //   from its date to today.
        // - a balance check with nothing before it, or the first check Lifetime begins at
        //   (0.6.1): it begins at the check, not with a jump from what Saldo had counted.
        // - a starting balance Lifetime begins at, after earlier entries (0.6.1): it begins at that
        //   day's total, which already holds the entries before it.
        var first = points.Count > 0 ? points[0] : null;
        var beginsAtFirst = first is not null && (
            _beginsAtKnown && first.Date == from
            || first.Check is not null && _nothingBefore && _series.Opening == 0m
            || _nothingBefore && _series.Opening == 0m && _startingBalance is { } begins && begins.Date == first.Date);
        var curve = new List<CurvePoint>(points.Count + 3);
        if (!beginsAtFirst)
        {
            curve.Add(new CurvePoint(0, Y(_series.Opening), from, _series.Opening));
        }
        else if (!_beginsAtKnown && first!.Check is null && _startingBalance is { } opening && opening.Amount != first.Running)
        {
            curve.Add(new CurvePoint(X(first.Date), Y(opening.Amount), first.Date, opening.Amount) { StartsLine = true });
        }

        foreach (var point in points)
        {
            // A balance check is a jump on its day: up (or down) from what Saldo counted to the check.
            if (point.Check is { } check && !(beginsAtFirst && ReferenceEquals(point, first)) && (curve.Count > 0 || check.Counted != 0m))
            {
                curve.Add(new CurvePoint(X(point.Date), Y(check.Counted), point.Date, check.Counted) { BeforeCheck = true });
            }

            curve.Add(new CurvePoint(X(point.Date), Y(point.Running), point.Date, point.Running) { Check = point.Check });
        }

        var closing = _series.Closing;
        if (to != from && lineEnd > lastKnown)
        {
            curve.Add(new CurvePoint(X(lineEnd), Y(closing), lineEnd, closing));
        }

        // A line of one point (begun today) is drawn as a dot.
        if (curve.Count == 1)
        {
            curve.Add(curve[0]);
        }

        Curve = curve;

        // Fitted, zero may lie off the plot: the chart then draws no zero line (CurveChart).
        ZeroLine = Y(0m);
        CurveHigh = _format.FormatMoney(highest);
        CurveLow = _format.FormatMoney(lowest);
        CurveEnd = _format.FormatMoney(closing);
        CurveStartDate = _format.FormatMediumDate(from);
        CurveEndDate = to == from ? string.Empty : _format.FormatMediumDate(to);
    }

    /// <summary>
    /// The point of the running total nearest a horizontal position in the plot (0 at the left
    /// edge, 1 at the right), for the hover marker: where it is, and its date and balance in
    /// words. Null when there is no line.
    /// </summary>
    public CurveHover? HoverAt(double x)
    {
        var curve = Curve;
        if (curve.Count < 2)
        {
            return null;
        }

        // The points run left to right, so a binary search finds the neighbours of x.
        int low = 0, high = curve.Count - 1;
        while (high - low > 1)
        {
            var mid = (low + high) / 2;
            if (curve[mid].X <= x)
            {
                low = mid;
            }
            else
            {
                high = mid;
            }
        }

        var nearestIndex = Math.Abs(curve[low].X - x) <= Math.Abs(curve[high].X - x) ? low : high;

        // A balance check's day has two points at one place: the hover tells the check's.
        // So does a starting balance's day: the hover tells the day's close.
        if ((curve[nearestIndex].BeforeCheck || curve[nearestIndex].StartsLine) && nearestIndex + 1 < curve.Count)
        {
            nearestIndex++;
        }

        var nearest = curve[nearestIndex];
        var note = nearest.Check is { } check
            ? check.Difference == 0m
                ? Loc.T("Balance check, as Saldo counted")
                : Loc.F("Balance check: {0} (Saldo counted {1})", _format.FormatSignedMoney(check.Difference), _format.FormatMoney(check.Counted))
            : null;
        return new CurveHover(nearest.X, nearest.Y, _format.FormatMediumDate(nearest.Date), _format.FormatMoney(nearest.Balance)) { Note = note };
    }

    /// <summary>Opens the filter dialog on the current filter; Apply reloads with the new one.</summary>
    [RelayCommand]
    private async Task OpenFilterAsync()
    {
        ErrorMessage = null;
        try
        {
            // One read for every category and its subcategories.
            var tree = await _categoryService.GetCategoryTreeAsync();
            var dialog = new EntryFilterViewModel(Filter, tree, _format);
            if (await _dialogService.ShowAsync(dialog))
            {
                ClearDrillDownKeepingRange();
                Filter = dialog.Result;
                FilterSummary = dialog.Summary;
                await LoadAsync();
            }
        }
        catch (Exception ex)
        {
            ErrorMessage = Errors.Describe(ex);
        }
    }

    /// <summary>Clicking a category or subcategory in the table shows only that one.</summary>
    [RelayCommand]
    private async Task FilterByCategoryAsync(EntryRow row)
    {
        ClearDrillDownKeepingRange();
        Filter = new EntryFilter { CategoryIds = new HashSet<int> { row.Source.CategoryId } };
        FilterSummary = row.CategoryName;
        await LoadAsync();
    }

    [RelayCommand]
    private async Task FilterBySubcategoryAsync(EntryRow row)
    {
        if (row.Source.SubcategoryId is not { } subcategoryId)
        {
            return;
        }

        ClearDrillDownKeepingRange();
        Filter = new EntryFilter { SubcategoryIds = new HashSet<int> { subcategoryId } };
        FilterSummary = $"{row.CategoryName} › {row.SubcategoryName}";
        await LoadAsync();
    }

    /// <summary>A filter replaces a drill-down's category, but stays on the dates being looked at.</summary>
    private void ClearDrillDownKeepingRange()
    {
        if (!IsDrillDown)
        {
            return;
        }

        ClearDrillDown();
        PeriodLabel = Loc.T("Custom range");
    }

    /// <summary>
    /// Clear filters, on the Ledger itself (0.6.0) as in the filter dialog. A filter goes first (a
    /// drill-down's search included, which leaves the figure's whole category); with none left, a
    /// drill-down goes, back to the period shown before it.
    /// </summary>
    [RelayCommand]
    private async Task ClearFilterAsync()
    {
        if (IsDrillDown && !HasFilter)
        {
            var before = _beforeDrill;
            ClearDrillDown();
            RestorePeriod(before);
            RecomputeRange();
        }

        Filter = EntryFilter.None;
        FilterSummary = string.Empty;
        await LoadAsync();
    }

    [RelayCommand]
    private async Task AddEntryAsync()
    {
        ErrorMessage = null;
        try
        {
            var viewModel = new EntryEditViewModel(_entryService, _categoryService, _dialogService, _format, _clock, rates: _rates);
            Follow(viewModel);
            await viewModel.InitializeAsync();
            await _dialogService.ShowAsync(viewModel);

            // What the dialog added can be taken back for a few seconds, as a delete can (Ctrl+Z).
            var added = viewModel.AddedIds.ToList();
            if (added.Count > 0)
            {
                OfferUndo(
                    added.Count == 1
                        ? Loc.F("Entry added: {0}", viewModel.SavedText)
                        : Loc.Plural(added.Count, "{0} entry added", "{0} entries added"),
                    async () =>
                    {
                        foreach (var id in added)
                        {
                            await _entryService.DeleteEntryAsync(id);
                        }
                    });
            }
        }
        catch (Exception ex)
        {
            ErrorMessage = Errors.Describe(ex);
        }
    }

    [RelayCommand]
    private async Task EditEntryAsync(EntryRow row)
    {
        ErrorMessage = null;
        try
        {
            // As it was, before the dialog changes anything: what Undo puts back.
            var before = row.Source;
            var id = before.Id;
            var draft = new EntryDraft
            {
                Date = before.Date,
                Amount = before.Amount,
                OriginalAmount = before.OriginalAmount,
                OriginalCurrency = before.OriginalCurrency,
                Type = before.Type,
                CategoryId = before.CategoryId,
                SubcategoryId = before.SubcategoryId,
                Description = before.Description,
                IsOneTimeBigExpense = before.IsOneTimeBigExpense,
                IsOpeningBalance = before.IsOpeningBalance,
            };

            var viewModel = new EntryEditViewModel(_entryService, _categoryService, _dialogService, _format, _clock, row.Source, _rates);
            Follow(viewModel);
            await viewModel.InitializeAsync();
            await _dialogService.ShowAsync(viewModel);

            if (viewModel.EditSaved)
            {
                OfferUndo(Loc.F("Entry changed: {0}", viewModel.SavedText), async () =>
                {
                    await _entryService.UpdateEntryAsync(id, draft);
                    _highlightEntryId = id;
                });
            }
        }
        catch (Exception ex)
        {
            ErrorMessage = Errors.Describe(ex);
        }
    }

    /// <summary>
    /// Every save in the entry dialog shows at once in the Ledger behind it, the saved entry
    /// pointed out — also after "Save and add another", while the dialog is still open.
    /// </summary>
    private void Follow(EntryEditViewModel dialog) => dialog.EntriesChanged += (_, savedId) =>
    {
        _highlightEntryId = savedId;
        WeakReferenceMessenger.Default.Send(new DataChangedMessage(DataKind.Entries));
    };

    [RelayCommand]
    private async Task DeleteEntryAsync(EntryRow row)
    {
        // No confirmation dialog: the delete can be undone for a few seconds instead, which is
        // safer (a reflexive "Yes" protects nothing) and does not interrupt.
        ErrorMessage = null;
        try
        {
            if (RemovingEntry is not null)
            {
                await RemovingEntry(row);
            }

            await _entryService.DeleteEntryAsync(row.Id);

            OfferUndo(Loc.F("Entry deleted: {0}", row.Summary), async () =>
            {
                await _entryService.RestoreEntryAsync(row.Id);
                _highlightEntryId = row.Id;
            });

            WeakReferenceMessenger.Default.Send(new DataChangedMessage(DataKind.Entries));
        }
        catch (Exception ex)
        {
            ErrorMessage = Errors.Describe(ex);
        }
    }

    /// <summary>Shows the Undo bar for a few seconds; Undo (or Ctrl+Z) then runs <paramref name="undo"/>.</summary>
    private void OfferUndo(string message, Func<Task> undo)
    {
        _undo = undo;
        UndoMessage = message;
        ShowUndo = true;
        _undoTimer.Run(DismissUndo);
    }

    /// <summary>Takes back the last add, edit, delete or change of date, while its offer stands.</summary>
    [RelayCommand]
    private async Task UndoAsync()
    {
        if (_undo is not { } undo)
        {
            return;
        }

        DismissUndo();
        ErrorMessage = null;
        try
        {
            await undo();
            WeakReferenceMessenger.Default.Send(new DataChangedMessage(DataKind.Entries));
        }
        catch (Exception ex)
        {
            ErrorMessage = Errors.Describe(ex);
        }
    }

    [RelayCommand]
    private void DismissUndo()
    {
        _undoTimer.Cancel();
        _undo = null;
        ShowUndo = false;
    }

    /// <summary>Ctrl+Z: the Undo on offer, if there is one.</summary>
    public override async Task<bool> UndoFromShortcutAsync()
    {
        if (!ShowUndo || _undo is null)
        {
            return false;
        }

        await UndoCommand.ExecuteAsync(null);
        return true;
    }

    // ---- several entries at once --------------------------------------------------------

    /// <summary>The table's selection, as the view reports it: those rows are picked, no others.</summary>
    public void SetSelection(IEnumerable<EntryRow> rows)
    {
        var picked = rows.ToHashSet();
        foreach (var row in Entries)
        {
            row.IsSelected = picked.Contains(row);
        }

        SelectedCount = Entries.Count(r => r.IsSelected);
    }

    /// <summary>A phone in select mode: a tap picks the card, or puts it back.</summary>
    public void ToggleSelected(EntryRow row)
    {
        row.IsSelected = !row.IsSelected;
        SelectedCount = Entries.Count(r => r.IsSelected);
    }

    public IReadOnlyList<EntryRow> SelectedEntries => Entries.Where(r => r.IsSelected).ToList();

    /// <summary>Select mode, with nothing picked yet (not even the row the keyboard was on).</summary>
    [RelayCommand]
    private void StartSelecting()
    {
        SetSelection([]);
        IsSelecting = true;
    }

    /// <summary>Every entry shown: what the period and the filter leave.</summary>
    [RelayCommand]
    private void SelectAll()
    {
        IsSelecting = true;
        SetSelection(Entries);
    }

    /// <summary>Done: nothing picked, and a tap opens an entry again.</summary>
    [RelayCommand]
    private void EndSelecting()
    {
        IsSelecting = false;
        SetSelection([]);
    }

    /// <summary>
    /// Moves the picked entries to one date (an entry saved on the wrong day, a few times over),
    /// with Undo after. Only their date changes, all in one go.
    /// </summary>
    [RelayCommand(CanExecute = nameof(HasSelection))]
    private async Task ChangeDateOfSelectedAsync()
    {
        var rows = SelectedEntries;
        if (rows.Count == 0)
        {
            return;
        }

        ErrorMessage = null;
        try
        {
            var dialog = new ChangeDatesViewModel(_entryService, _dialogService, _format, _clock, rows);
            if (!await _dialogService.ShowAsync(dialog) || dialog.SavedDate is not { } date)
            {
                return;
            }

            IsSelecting = false;
            var previous = dialog.PreviousDates;
            if (previous.Count > 0)
            {
                OfferUndo(
                    Loc.Plural(previous.Count, "{0} entry moved to {1}", "{0} entries moved to {1}", _format.FormatMediumDate(date)),
                    () => _entryService.SetDatesAsync(previous));
            }

            WeakReferenceMessenger.Default.Send(new DataChangedMessage(DataKind.Entries));
        }
        catch (Exception ex)
        {
            ErrorMessage = Errors.Describe(ex);
        }
    }

    /// <summary>
    /// "This month" on a page left open overnight means the new month once it reloads. The range
    /// is worked out from <see cref="AnchorDate"/>, which still holds the day before: when the
    /// period shown held that day, the anchor moves on to today. A period picked on purpose, one
    /// that did not hold it, stays where it is.
    /// </summary>
    private void FollowTheDay()
    {
        var today = Today;
        if (today == _rangeDay)
        {
            return;
        }

        if (FromDate <= _rangeDay && _rangeDay <= ToDate)
        {
            _suppressReload = true;
            try
            {
                AnchorDate = today;
            }
            finally
            {
                _suppressReload = false;
            }
        }

        _rangeDay = today;
    }

    private void RecomputeRangeAndReload()
    {
        RecomputeRange();
        _ = LoadAsync();
    }

    private void RecomputeRange()
    {
        var today = Today;
        var (pastFrom, pastTo) = PastRange(Preset, AnchorDate);

        PickerLabel = _format.FormatDateRange(pastFrom, pastTo);

        // The picker says which dates; the heading names the period.
        var upToToday = AnchorDate == today;
        PeriodLabel = Preset switch
        {
            DateRangePreset.Week => upToToday ? Loc.T("Past week") : Loc.F("The week up to {0}", _format.FormatLongDate(AnchorDate)),
            DateRangePreset.Month => upToToday ? Loc.T("Past month") : Loc.F("The month up to {0}", _format.FormatLongDate(AnchorDate)),
            DateRangePreset.Year => upToToday ? Loc.T("Past year") : Loc.F("The year up to {0}", _format.FormatLongDate(AnchorDate)),
            DateRangePreset.Lifetime => Loc.T("Everything"),
            _ => Loc.T("Custom range"),
        };

        if (Preset == DateRangePreset.Custom)
        {
            // A custom range starts from whatever was being looked at.
            if (FromDate is null || ToDate is null)
            {
                SetRange(today.AddMonths(-1).AddDays(1), today);
            }

            return;
        }

        var range = Preset switch
        {
            DateRangePreset.Week or DateRangePreset.Month or DateRangePreset.Year => (pastFrom, pastTo),

            // Lifetime keeps what was there: its real span is looked up when it loads.
            _ => (FromDate ?? today, ToDate ?? today),
        };
        SetRange(range.Item1, range.Item2);
    }

    /// <summary>
    /// The past week, month or year up to and including <paramref name="last"/>: seven days, a
    /// month (from the same day of the month before, a day later) or twelve months. So the past
    /// month on 6 December runs from 7 November; on 31 March, from 1 March (no 31 February).
    /// </summary>
    public static (DateOnly From, DateOnly To) PastRange(DateRangePreset preset, DateOnly last) => preset switch
    {
        DateRangePreset.Week => (last.AddDays(-6), last),
        DateRangePreset.Month => (last.AddMonths(-1).AddDays(1), last),
        DateRangePreset.Year => (last.AddYears(-1).AddDays(1), last),
        _ => (last, last),
    };

    private void SetRange(DateOnly from, DateOnly to)
    {
        var before = _suppressReload;
        _suppressReload = true;
        try
        {
            FromDate = from;
            ToDate = to;
        }
        finally
        {
            _suppressReload = before;
        }
    }
}

/// <summary>A point of the running total: where it sits in the plot (fractions, Y from the top) and what it stands for.</summary>
public sealed record CurvePoint(double X, double Y, DateOnly Date, decimal Balance)
{
    /// <summary>The balance check on this day, when the point is the check: the chart marks it.</summary>
    public CheckMark? Check { get; init; }

    /// <summary>The point before a check's jump, at what Saldo counted; the check's own point follows at the same place.</summary>
    public bool BeforeCheck { get; init; }

    /// <summary>The starting balance itself, before its day's entries; that day's close follows at the same place.</summary>
    public bool StartsLine { get; init; }
}

/// <summary>A point on the running total under the mouse: where it is (fractions of the plot), and what it says.</summary>
public sealed record CurveHover(double X, double Y, string Date, string Balance)
{
    /// <summary>"Balance check: +€ 120,00 (Saldo counted € 5.110,00)" on a check's day; null on any other.</summary>
    public string? Note { get; init; }
}
