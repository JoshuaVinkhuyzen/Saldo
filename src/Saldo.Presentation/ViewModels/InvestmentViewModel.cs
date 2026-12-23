using System.Collections.ObjectModel;
using System.Globalization;
using Saldo.Presentation.Charts;
using Saldo.Presentation.Localization;
using Saldo.Presentation.Messages;
using Saldo.Presentation.Services;
using Saldo.Core.Dtos;
using Saldo.Core.Entities;
using Saldo.Core.Formatting;
using Saldo.Core.Rates;
using Saldo.Core.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;

namespace Saldo.Presentation.ViewModels;

/// <summary>
/// The Investments page: what was paid in against what it is worth, per holding (each broker,
/// fund or scheme is a subcategory), over time, and three estimated futures — conservative,
/// expected and aggressive — at rates the user sets. Estimates, never promises.
/// </summary>
public partial class InvestmentViewModel : PageViewModel
{
    private const int DefaultProjectionYears = 10;
    private const decimal DefaultConservative = 3m;
    private const decimal DefaultExpected = 6m;
    private const decimal DefaultAggressive = 9m;
    private const string ShowForecastKey = "Investments.ShowForecast";

    private readonly IInvestmentService _investmentService;
    private readonly ICategoryService _categoryService;
    private readonly ISettingsService _settings;
    private readonly IDialogService _dialogs;
    private readonly IValueFormatter _format;
    private readonly IDateTimeProvider _clock;
    private readonly IExchangeRates? _rates;
    private List<PortfolioValuation> _allValuations = [];

    // A slider drag fires a value per step: the chart follows after a short pause, and the
    // choices are written to the database only once they have settled — in one write, not four.
    private readonly Debouncer _redraw = new(TimeSpan.FromMilliseconds(150));
    private readonly Debouncer _remember = new(TimeSpan.FromMilliseconds(900));

    // The Undo offer after adding, changing or deleting a valuation lasts as long as the Ledger's.
    private readonly Debouncer _undoTimer = new(TimeSpan.FromSeconds(6));
    private Func<Task>? _undo;
    private PortfolioOverview? _overview;

    // The scope shown, set from the pill that was clicked. Reading "the selected pill" instead
    // races the radio group, which unticks the old pill only after ticking the new one.
    private ScopeOption? _scope;
    private bool _settingsLoaded;
    private bool _suspend;
    private bool _suspendFilter;
    private int _loadVersion;

    /// <summary>Raised by "Manage holdings": the shell opens Settings on the Categories tab.</summary>
    public event EventHandler? CategoriesRequested;

    public InvestmentViewModel(
        IInvestmentService investmentService,
        ICategoryService categoryService,
        ISettingsService settings,
        IDialogService dialogs,
        IValueFormatter formatter,
        IDateTimeProvider clock,
        IExchangeRates? rates = null)
        : base(clock)
    {
        _rates = rates;
        _investmentService = investmentService;
        _categoryService = categoryService;
        _settings = settings;
        _dialogs = dialogs;
        _format = formatter;
        _clock = clock;
    }

    // ---- undo, as in the Ledger -------------------------------------------------------------

    [ObservableProperty]
    private bool _showUndo;

    [ObservableProperty]
    private string _undoMessage = string.Empty;

    private void OfferUndo(string message, Func<Task> undo)
    {
        _undo = undo;
        UndoMessage = message;
        ShowUndo = true;
        _undoTimer.Run(DismissUndo);
    }

    [RelayCommand]
    private async Task UndoAsync()
    {
        var undo = _undo;
        DismissUndo();
        if (undo is null)
        {
            return;
        }

        try
        {
            await undo();
        }
        catch (Exception ex)
        {
            ErrorMessage = Errors.Describe(ex);
        }

        await ReloadAsync();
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

    /// <summary>An opening balance is a Ledger entry, so the other pages hear about it.</summary>
    private static void EntriesChanged() => WeakReferenceMessenger.Default.Send(new DataChangedMessage(DataKind.Entries));

    // ---- scope: one portfolio, or both together -------------------------------------------

    public ObservableCollection<ScopeOption> Scopes { get; } = [];

    // ---- figures ----------------------------------------------------------------------

    [ObservableProperty]
    private string _paidInText = string.Empty;

    [ObservableProperty]
    private string _paidInNote = string.Empty;

    [ObservableProperty]
    private string _worthText = string.Empty;

    [ObservableProperty]
    private string _gainText = string.Empty;

    [ObservableProperty]
    private string _gainPercentText = string.Empty;

    [ObservableProperty]
    private bool _gainIsLoss;

    [ObservableProperty]
    private string _pastRateText = string.Empty;

    [ObservableProperty]
    private string _pastRateNote = string.Empty;

    [ObservableProperty]
    private bool _hasPastRate;

    [ObservableProperty]
    private string _worthNote = string.Empty;

    public ObservableCollection<HoldingRow> Holdings { get; } = [];

    // ---- chart and scenarios ----------------------------------------------------------

    [ObservableProperty]
    private GrowthChartData _chart = GrowthChartData.Empty;

    [ObservableProperty]
    private bool _hasChart;

    /// <summary>
    /// Whether the chart runs on into the estimates. Off, it shows the real history alone, at full
    /// width — with ten years ahead, three years of valuations are squeezed into the left fifth.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HistoryOnly))]
    private bool _showForecast = true;

    /// <summary>The other pill of the pair.</summary>
    public bool HistoryOnly
    {
        get => !ShowForecast;
        set => ShowForecast = !value;
    }

    public int MinimumProjectionYears => PortfolioProjector.MinimumYears;

    public int MaximumProjectionYears => PortfolioProjector.MaximumYears;

    [ObservableProperty]
    private int _projectionYears = DefaultProjectionYears;

    [ObservableProperty]
    private string _projectionYearsLabel = string.Empty;

    [ObservableProperty]
    private string _conservativeRateText = string.Empty;

    [ObservableProperty]
    private string _expectedRateText = string.Empty;

    [ObservableProperty]
    private string _aggressiveRateText = string.Empty;

    [ObservableProperty]
    private string _monthlyText = string.Empty;

    [ObservableProperty]
    private string _monthlyHint = string.Empty;

    // A box that cannot be used is outlined, as well as explained in the line under the boxes.
    [ObservableProperty]
    private bool _conservativeInvalid;

    [ObservableProperty]
    private bool _expectedInvalid;

    [ObservableProperty]
    private bool _aggressiveInvalid;

    [ObservableProperty]
    private bool _monthlyInvalid;

    [ObservableProperty]
    private string _conservativeEnd = string.Empty;

    [ObservableProperty]
    private string _expectedEnd = string.Empty;

    [ObservableProperty]
    private string _aggressiveEnd = string.Empty;

    [ObservableProperty]
    private string _paidInEnd = string.Empty;

    [ObservableProperty]
    private string _projectionHeading = string.Empty;

    [ObservableProperty]
    private string? _scenarioError;

    // ---- valuations -------------------------------------------------------------------

    public BulkObservableCollection<ValuationRow> Valuations { get; } = [];

    /// <summary>The holdings of the scope shown, offered by the Add valuation dialog.</summary>
    private List<HoldingOption> _holdingOptions = [];

    // ---- the valuations filter: holding and a date range ----------------------------------

    public ObservableCollection<HoldingFilterOption> FilterHoldings { get; } = [];

    [ObservableProperty]
    private HoldingFilterOption? _filterHolding;

    [ObservableProperty]
    private DateOnly? _filterFrom;

    [ObservableProperty]
    private DateOnly? _filterTo;

    [ObservableProperty]
    private string _valuationCountText = string.Empty;

    [ObservableProperty]
    private bool _isValuationFilterSet;

    [ObservableProperty]
    private bool _hasValuations;

    partial void OnFilterHoldingChanged(HoldingFilterOption? value) => ApplyValuationFilter();

    partial void OnFilterFromChanged(DateOnly? value) => ApplyValuationFilter();

    partial void OnFilterToChanged(DateOnly? value) => ApplyValuationFilter();

    [RelayCommand]
    private void ClearValuationFilter()
    {
        FilterHolding = FilterHoldings.FirstOrDefault();
        FilterFrom = null;
        FilterTo = null;
    }

    public string AmountHint => _format.FormatAmountForEditing(0m);

    /// <summary>Under the rate boxes after a suggestion: where the three numbers came from.</summary>
    [ObservableProperty]
    private string? _suggestionNote;

    [ObservableProperty]
    private string? _errorMessage;

    public override async Task LoadAsync()
    {
        ErrorMessage = null;
        try
        {
            if (!_settingsLoaded)
            {
                await LoadScenarioSettingsAsync();
            }

            // The pills are the two built-in categories by their current names, and "Both". Only
            // their names are needed for that — not, as before, a whole overview of each.
            var portfolios = await _categoryService.GetPortfolioCategoriesAsync();
            var wanted = portfolios.Select(c => (Id: (int?)c.Id, c.Name)).Append((Id: null, Name: Loc.T("Both"))).ToList();

            if (!Scopes.Select(s => (s.CategoryId, s.Label)).SequenceEqual(wanted.Select(w => (w.Id, w.Name))))
            {
                var selected = _scope?.CategoryId;
                var hadSelection = _scope is not null;
                foreach (var scope in Scopes)
                {
                    scope.PropertyChanged -= OnScopeChanged;
                }

                Scopes.Clear();
                foreach (var (id, name) in wanted)
                {
                    Scopes.Add(new ScopeOption(name, id));
                }

                _scope = (hadSelection ? Scopes.FirstOrDefault(s => s.CategoryId == selected) : null) ?? Scopes[0];
                _scope.IsSelected = true;
                foreach (var scope in Scopes)
                {
                    scope.PropertyChanged += OnScopeChanged;
                }
            }

            await ReloadAsync();
        }
        catch (Exception ex)
        {
            ErrorMessage = Errors.Describe(ex);
        }
    }

    private void OnScopeChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ScopeOption.IsSelected) && sender is ScopeOption { IsSelected: true } picked && picked != _scope)
        {
            _scope = picked;
            _ = ReloadAsync();
        }
    }

    private bool IsBoth => _scope is { CategoryId: null };

    private async Task ReloadAsync()
    {
        // The reads happen off this thread, so a second pill can be clicked before the first has
        // answered: only the newest answer is shown.
        var version = ++_loadVersion;
        try
        {
            var scope = _scope;
            var overviewTask = _investmentService.GetPortfolioOverviewAsync(scope?.CategoryId);
            var valuationsTask = _investmentService.GetAllValuationsAsync(scope?.CategoryId);
            await Task.WhenAll(overviewTask, valuationsTask);
            if (version != _loadVersion)
            {
                return;
            }

            var overview = _overview = overviewTask.Result;
            ProjectionYearsLabel = Loc.Plural(ProjectionYears, "{0} year", "{0} years");

            // The rates are shared by every scope; a note saying they came from this portfolio's
            // history stops being true once another portfolio is shown.
            SuggestionNote = null;
            ShowFigures(overview);
            ShowHoldings(overview);
            ShowValuations(overview, valuationsTask.Result);

            // A new scope starts from what it has been paying in lately.
            _suspend = true;
            MonthlyText = _format.FormatAmountForEditing(overview.AverageMonthlyContribution);
            MonthlyHint = DescribeMonthly(overview);
            _suspend = false;
            Project();
        }
        catch (Exception ex)
        {
            if (version == _loadVersion)
            {
                ErrorMessage = Errors.Describe(ex);
            }
        }
    }

    private string DescribeMonthly(PortfolioOverview o)
    {
        var average = _format.FormatMoney(o.AverageMonthlyContribution);

        // Honest about what it rests on: a ledger three months old is not "the last 12 months".
        return o.ContributionMonths >= 12m
            ? Loc.F("The last 12 months averaged {0} a month.", average)
            : Loc.F("Since your first payment, {0} ago, you have averaged {1} a month.",
                Loc.Plural((int)Math.Max(Math.Round(o.ContributionMonths), 1), "{0} month", "{0} months"), average);
    }

    private void ShowFigures(PortfolioOverview o)
    {
        PaidInText = _format.FormatMoney(o.PaidIn);
        PaidInNote = o.TakenOut > 0m
            ? Loc.F("{0} put in, {1} taken out", _format.FormatMoney(o.PaidIn + o.TakenOut), _format.FormatMoney(o.TakenOut))
            : Loc.T("everything you put in");

        WorthText = o.CurrentValue is { } value ? _format.FormatMoney(value) : Loc.T("No valuation yet");
        WorthNote = o.LatestValuationDate is not { } date
            ? Loc.T("Add a valuation below.")
            : o.AtCost > 0m
                ? Loc.F("Last valued {0}. Includes {1} not valued yet, counted at what you paid.", _format.FormatMediumDate(date), _format.FormatMoney(o.AtCost))
                : Loc.F("Last valued {0}", _format.FormatMediumDate(date));

        GainText = o.Gain is { } gain ? _format.FormatSignedMoney(gain) : "–";
        GainPercentText = o.GainPercent is { } percent
            ? Loc.F("{0} % on what you paid in", (percent >= 0 ? "+" : string.Empty) + _format.FormatNumber(percent, 1))
            : string.Empty;
        GainIsLoss = o.Gain < 0;

        HasPastRate = o.RateStatus == GrowthRateStatus.Estimated;
        PastRateText = HasPastRate ? $"{_format.FormatNumber((decimal)(o.AnnualGrowthRate!.Value * 100), 1)} %" : "–";
        PastRateNote = o.RateStatus switch
        {
            GrowthRateStatus.Estimated =>
                Loc.F("a year since {0}, with what you paid in taken out so it isn't counted as growth", _format.FormatMediumDate(o.FirstValuationDate!.Value)),
            GrowthRateStatus.TooShort =>
                Loc.F("Needs {0} years of valuations; there are {1}.", PortfolioProjector.MinimumHistoryYears, DescribeSpan(o.FirstValuationDate!.Value, o.LatestValuationDate!.Value)),
            GrowthRateStatus.NoRate => Loc.T("These valuations don't give a usable rate."),
            _ => Loc.F("Needs {0} years of valuations.", PortfolioProjector.MinimumHistoryYears),
        };
    }

    private void ShowHoldings(PortfolioOverview o)
    {
        Holdings.Clear();
        foreach (var h in o.Holdings)
        {
            var name = h.SubcategoryName ?? (o.Holdings.Count(x => x.CategoryId == h.CategoryId) > 1 ? Loc.T("Not in a subcategory") : h.CategoryName);
            Holdings.Add(new HoldingRow(
                name,
                IsBoth || h.SubcategoryName is not null ? h.CategoryName : string.Empty,
                _format.FormatMoney(h.PaidIn),

                // Never valued: worth is what was paid in, and the row says that is all it is.
                h.IsValued || h.PaidIn != 0m ? _format.FormatMoney(h.Worth) : "–",
                h.Gain is { } g ? _format.FormatSignedMoney(g) : "–",
                h.GainPercent is { } p ? $"{(p >= 0 ? "+" : string.Empty)}{_format.FormatNumber(p, 1)} %" : string.Empty,
                h.Gain < 0,
                h.LatestValueDate is { } d ? _format.FormatDate(d) : Loc.T("never"),
                !h.IsValued && h.PaidIn != 0m
                    ? Loc.T("Not valued yet: counted at what you paid in.")
                    : h.IsValued && h.PaidInSinceValuation != 0m
                        ? Loc.F("Includes {0} paid in since, counted at what you paid.", _format.FormatMoney(h.PaidInSinceValuation))
                        : string.Empty));
        }
    }

    private void ShowValuations(PortfolioOverview o, IReadOnlyList<PortfolioValuation> valuations)
    {
        _holdingOptions = o.Holdings
            .Select(h => new HoldingOption(h.DisplayName, h.CategoryId, h.SubcategoryId))
            .ToList();

        // Every holding can be valued, including a category's loose money.
        foreach (var category in o.Holdings.Select(h => (h.CategoryId, h.CategoryName)).Distinct().ToList())
        {
            if (!_holdingOptions.Any(v => v.CategoryId == category.CategoryId && v.SubcategoryId is null))
            {
                _holdingOptions.Add(new HoldingOption(Loc.F("{0} (not in a subcategory)", category.CategoryName), category.CategoryId, null));
            }
        }

        // A portfolio with no subcategories and nothing booked has no holdings yet, but its
        // own money can still be valued.
        if (_holdingOptions.Count == 0)
        {
            _holdingOptions.AddRange(Scopes
                .Where(s => s.CategoryId is not null && (IsBoth || s == _scope))
                .Select(s => new HoldingOption(s.Label, s.CategoryId!.Value, null)));
        }

        var previous = FilterHolding?.Holding;
        _suspendFilter = true;
        FilterHoldings.Clear();
        FilterHoldings.Add(new HoldingFilterOption(Loc.T("All holdings"), null));
        foreach (var option in _holdingOptions)
        {
            FilterHoldings.Add(new HoldingFilterOption(option.Name, option));
        }

        FilterHolding = FilterHoldings.FirstOrDefault(f => f.Holding == previous) ?? FilterHoldings[0];
        _suspendFilter = false;

        _allValuations = valuations.OrderByDescending(v => v.Date).ThenBy(v => v.Subcategory?.Name).ToList();
        ApplyValuationFilter();
    }

    private void ApplyValuationFilter()
    {
        if (_suspendFilter)
        {
            return;
        }

        var holding = FilterHolding?.Holding;
        var shown = _allValuations
            .Where(v => holding is null || (v.CategoryId == holding.CategoryId && v.SubcategoryId == holding.SubcategoryId))
            .Where(v => FilterFrom is null || v.Date >= FilterFrom)
            .Where(v => FilterTo is null || v.Date <= FilterTo)
            .ToList();

        var today = _clock.Today;
        Valuations.ReplaceAll(shown.Select(v =>
        {
            var name = v.Subcategory is null ? v.Category!.Name : $"{v.Category!.Name} › {v.Subcategory.Name}";
            var note = v.Notes ?? string.Empty;

            // A valuation dated ahead is listed, but is not part of "worth now": say so on its row.
            if (v.Date > today)
            {
                note = note.Length == 0 ? Loc.T("Dated in the future: not counted yet.") : note + " · " + Loc.T("Dated in the future: not counted yet.");
            }

            return new ValuationRow(v, v.Date, _format.FormatDate(v.Date), name, v.Value, _format.FormatMoney(v.Value), note, _format.OriginalText(v));
        }));

        HasValuations = Valuations.Count > 0;
        IsValuationFilterSet = holding is not null || FilterFrom is not null || FilterTo is not null;
        ValuationCountText = IsValuationFilterSet
            ? Loc.F("{0} of {1} valuations", shown.Count, _allValuations.Count)
            : Loc.Plural(_allValuations.Count, "{0} valuation", "{0} valuations");
    }

    [RelayCommand]
    private async Task AddValuationAsync()
    {
        ErrorMessage = null;
        if (_holdingOptions.Count == 0)
        {
            ErrorMessage = Loc.T("There is nothing to value yet.");
            return;
        }

        try
        {
            var dialog = new ValuationEditViewModel(_investmentService, _dialogs, _format, _clock, _holdingOptions, FilterHolding?.Holding, rates: _rates);
            await _dialogs.ShowAsync(dialog);
            var saves = dialog.Saves.ToList();
            if (saves.Count == 0)
            {
                return;
            }

            var bookedOpening = saves.Any(s => s.Saved.OpeningEntryId is not null);
            await AfterChangeAsync(bookedOpening);
            OfferUndo(
                // One per holding per day: saving on a day that has one replaces it, and says so (W-L4).
                saves.Count == 1
                    ? saves[0].Saved.ReplacedExisting
                        ? Loc.F("Valuation replaced the one on that day: {0}", saves[0].Description)
                        : Loc.F("Valuation added: {0}", saves[0].Description)
                    : saves.Any(s => s.Saved.ReplacedExisting)
                        ? Loc.F("{0} valuations saved, {1} replacing one on the same day", saves.Count, saves.Count(s => s.Saved.ReplacedExisting))
                        : Loc.F("{0} valuations added", saves.Count),
                async () =>
                {
                    // Newest first, so a value replaced twice comes back as it was.
                    for (var i = saves.Count - 1; i >= 0; i--)
                    {
                        await _investmentService.UndoValuationSaveAsync(saves[i].Saved);
                    }

                    if (bookedOpening)
                    {
                        EntriesChanged();
                    }
                });
        }
        catch (Exception ex)
        {
            ErrorMessage = Errors.Describe(ex);
        }
    }

    /// <summary>After something changed: an opening balance is news for every page, a valuation only for this one.</summary>
    private Task AfterChangeAsync(bool entriesChanged)
    {
        if (!entriesChanged)
        {
            return ReloadAsync();
        }

        // This page is on screen, so the message reloads it too.
        EntriesChanged();
        return Task.CompletedTask;
    }

    [RelayCommand]
    private async Task DeleteValuationAsync(ValuationRow row)
    {
        ErrorMessage = null;
        try
        {
            var removed = await _investmentService.DeleteValuationAsync(row.Source.Id);
            await ReloadAsync();
            OfferUndo(
                Loc.F("Valuation deleted: {0}, {1} on {2}", row.Holding, row.ValueText, row.DateText),
                () => _investmentService.AddValuationAsync(removed.CategoryId, removed.SubcategoryId, removed.Date, removed.Value, removed.Notes, originalValue: removed.OriginalAmount, originalCurrency: removed.OriginalCurrency));
        }
        catch (Exception ex)
        {
            ErrorMessage = Errors.Describe(ex);
        }
    }

    /// <summary>Opens a valuation for editing, as double-clicking an entry does in the Ledger.</summary>
    [RelayCommand]
    public async Task EditValuationAsync(ValuationRow row)
    {
        ErrorMessage = null;
        try
        {
            var dialog = new ValuationEditViewModel(_investmentService, _dialogs, _format, _clock, _holdingOptions, null, row.Source, _rates);
            if (await _dialogs.ShowAsync(dialog) && dialog.Original is { } before)
            {
                await ReloadAsync();
                OfferUndo(
                    Loc.F("Valuation changed: {0}", dialog.LastDescription),
                    () => _investmentService.UpdateValuationAsync(before.Id, before.CategoryId, before.SubcategoryId, before.Date, before.Value, before.Notes, before.OriginalAmount, before.OriginalCurrency));
            }
        }
        catch (Exception ex)
        {
            ErrorMessage = Errors.Describe(ex);
        }
    }

    /// <summary>
    /// A new broker, fund or scheme, without leaving the page: a holding is a subcategory of
    /// Investment or Pension, and that used to mean a trip to Settings.
    /// </summary>
    [RelayCommand]
    private async Task AddHoldingAsync()
    {
        ErrorMessage = null;
        var parents = Scopes.Where(s => s.CategoryId is not null).Select(s => new NameOption(s.CategoryId!.Value, s.Label)).ToList();
        if (parents.Count == 0)
        {
            return;
        }

        // Under the portfolio being looked at; with "Both", the dialog asks which.
        var preselected = parents.FirstOrDefault(p => p.Id == _scope?.CategoryId) ?? parents[0];
        NewNameViewModel? dialog = null;
        dialog = new NewNameViewModel(
            Loc.T("New holding"),
            IsBoth ? Loc.T("A broker, a fund or a pension scheme.") : Loc.F("Under {0}", preselected.Label),
            async (name, _) => await _categoryService.CreateSubcategoryAsync((dialog!.SelectedParent ?? preselected).Id, name))
        {
            Parents = IsBoth ? parents : [],
            SelectedParent = preselected,
        };

        try
        {
            if (await _dialogs.ShowAsync(dialog))
            {
                // A holding is a subcategory, so the entry dialog and the Categories tab know it too.
                WeakReferenceMessenger.Default.Send(new DataChangedMessage(DataKind.Categories));
            }
        }
        catch (Exception ex)
        {
            ErrorMessage = Errors.Describe(ex);
        }
    }

    [RelayCommand]
    private void ManageHoldings() => CategoriesRequested?.Invoke(this, EventArgs.Empty);

    // ---- scenarios ----------------------------------------------------------------------

    partial void OnProjectionYearsChanged(int value)
    {
        ProjectionYearsLabel = Loc.Plural(value, "{0} year", "{0} years");
        if (_suspend || !_settingsLoaded)
        {
            return;
        }

        // The projection needs no database: it follows the thumb on every step. Only saving waits.
        _redraw.Cancel();
        Project();
        _remember.Run(SaveScenarioSettingsAsync);
    }

    partial void OnConservativeRateTextChanged(string value) => RateTyped();

    partial void OnExpectedRateTextChanged(string value) => RateTyped();

    partial void OnAggressiveRateTextChanged(string value) => RateTyped();

    partial void OnShowForecastChanged(bool value)
    {
        if (_suspend || !_settingsLoaded)
        {
            return;
        }

        Project();
        _remember.Run(SaveScenarioSettingsAsync);
    }

    private void RateTyped()
    {
        if (!_suspend)
        {
            SuggestionNote = null;
        }

        Restart();
    }

    partial void OnMonthlyTextChanged(string value) => Restart();

    private void Restart()
    {
        if (_suspend || !_settingsLoaded)
        {
            return;
        }

        _redraw.Run(Project);
        _remember.Run(SaveScenarioSettingsAsync);
    }

    /// <summary>
    /// Fills all three rates from the portfolio's own history: its past rate as expected, and one
    /// typical year's swing below and above it (see <see cref="PortfolioProjector.SuggestRates"/>).
    /// </summary>
    [RelayCommand]
    private void SuggestRates()
    {
        if (_overview?.AnnualGrowthRate is not { } rate)
        {
            return;
        }

        var (conservative, expected, aggressive) = PortfolioProjector.SuggestRates(rate, _overview.YearlyVolatility);
        ConservativeRateText = _format.FormatNumber(conservative, 1);
        ExpectedRateText = _format.FormatNumber(expected, 1);
        AggressiveRateText = _format.FormatNumber(aggressive, 1);

        var spread = _format.FormatNumber(expected - conservative, 1);
        SuggestionNote = _overview.YearlyVolatility is null
            ? Loc.F("From your history: your past rate, {0} points either side (too few valuations to measure how much a year swings).", spread)
            : Loc.F("From your history: your past rate, and {0} points either side — how much a typical year swung around it.", spread);
    }

    /// <summary>The three rates and the monthly amount, read from their boxes; null where a box cannot be used.</summary>
    private (decimal? Conservative, decimal? Expected, decimal? Aggressive, decimal? Monthly) ReadScenario()
    {
        // Rates are plain numbers, read with either decimal point. They used to go through the
        // money parser, where "2.5" is twenty-five with a comma as the decimal separator.
        decimal? Rate(string text) => _format.TryParseNumber(text, out var rate) ? rate : null;

        decimal? monthly = string.IsNullOrWhiteSpace(MonthlyText) ? 0m
            : _format.TryParseAmount(MonthlyText, out var amount) && amount >= 0m && amount <= Core.Money.Largest ? amount
            : null;

        return (Rate(ConservativeRateText), Rate(ExpectedRateText), Rate(AggressiveRateText), monthly);
    }

    private void Project()
    {
        var o = _overview;
        ProjectionHeading = Loc.F("In {0}", ProjectionYearsLabel);

        var history = o?.History ?? [];
        HasChart = history.Count > 0;

        // What was typed is checked first, whether or not there is anything to project yet: a
        // box that is wrong says so at once, rather than only once a valuation exists.
        var (conservative, expected, aggressive, monthly) = ReadScenario();
        bool Usable(decimal? rate) => rate is >= PortfolioProjector.LowestRate and <= PortfolioProjector.HighestRate;

        ConservativeInvalid = !Usable(conservative);
        ExpectedInvalid = !Usable(expected);
        AggressiveInvalid = !Usable(aggressive);
        MonthlyInvalid = monthly is null;

        string? problem = null;
        if (ConservativeInvalid || ExpectedInvalid || AggressiveInvalid)
        {
            problem = Loc.F("Enter each rate as a percentage between {0} and {1}.", PortfolioProjector.LowestRate, PortfolioProjector.HighestRate);
        }
        else if (PortfolioProjector.ValidateRates(conservative!.Value, expected!.Value, aggressive!.Value) is { } order)
        {
            // In range, but out of order: say which way round they belong, and mark all three.
            problem = Loc.T(order);
            ConservativeInvalid = ExpectedInvalid = AggressiveInvalid = true;
        }
        else if (MonthlyInvalid)
        {
            problem = Loc.T("Enter the monthly amount as a number of zero or more, or leave it empty for none.");
        }

        ScenarioError = problem;
        if (problem is not null || o?.CurrentValue is not { } value)
        {
            // Nothing to project, or nothing usable to project with: the past alone.
            Chart = new GrowthChartData(history, []);
            ConservativeEnd = ExpectedEnd = AggressiveEnd = PaidInEnd = "–";
            return;
        }

        // From today, at today's worth: "in ten years" is ten years from now, not from whenever
        // the portfolio was last valued.
        var rates = new[] { conservative!.Value, expected!.Value, aggressive!.Value };
        var names = new[] { Loc.T("Conservative"), Loc.T("Expected"), Loc.T("Aggressive") };
        var dashes = new IReadOnlyList<double>?[] { [4, 3], null, [1, 3] };
        var thickness = new[] { 1.5, 2.25, 1.5 };
        var scenarios = rates
            .Select((rate, i) => new GrowthScenario(
                $"{names[i]} ({_format.FormatNumber(rate, 1)} %)",
                PortfolioProjector.Project(o.AsOf, value, o.PaidIn, monthly!.Value, (double)(rate / 100m), ProjectionYears),
                dashes[i],
                thickness[i]))
            .ToList();

        Chart = new GrowthChartData(history, ShowForecast ? scenarios : []);
        ConservativeEnd = _format.FormatMoney(scenarios[0].Points[^1].Value);
        ExpectedEnd = _format.FormatMoney(scenarios[1].Points[^1].Value);
        AggressiveEnd = _format.FormatMoney(scenarios[2].Points[^1].Value);
        PaidInEnd = _format.FormatMoney(scenarios[1].Points[^1].PaidIn);
    }

    private async Task LoadScenarioSettingsAsync()
    {
        // One read for the lot.
        var stored = await _settings.GetAllAsync("Investments.");
        T Read<T>(string key, T fallback) where T : IParsable<T> => SettingsService.Parse(stored.GetValueOrDefault(key), fallback);

        _suspend = true;
        ProjectionYears = Math.Clamp(Read(SettingKeys.ProjectionYears, DefaultProjectionYears), MinimumProjectionYears, MaximumProjectionYears);
        ProjectionYearsLabel = Loc.Plural(ProjectionYears, "{0} year", "{0} years");
        ConservativeRateText = _format.FormatNumber(Read(SettingKeys.ConservativeRate, DefaultConservative), 1);
        ExpectedRateText = _format.FormatNumber(Read(SettingKeys.ExpectedRate, DefaultExpected), 1);
        AggressiveRateText = _format.FormatNumber(Read(SettingKeys.AggressiveRate, DefaultAggressive), 1);
        ShowForecast = Read(ShowForecastKey, true);
        _suspend = false;
        _settingsLoaded = true;
    }

    /// <summary>Remembers the choices, once they are usable and have stopped changing: one write.</summary>
    private async Task SaveScenarioSettingsAsync()
    {
        var (conservative, expected, aggressive, _) = ReadScenario();
        var values = new Dictionary<string, string>
        {
            [SettingKeys.ProjectionYears] = SettingsService.ToText(ProjectionYears),
            [ShowForecastKey] = SettingsService.ToText(ShowForecast),
        };

        if (conservative is { } c && expected is { } e && aggressive is { } a && PortfolioProjector.ValidateRates(c, e, a) is null)
        {
            values[SettingKeys.ConservativeRate] = SettingsService.ToText(c);
            values[SettingKeys.ExpectedRate] = SettingsService.ToText(e);
            values[SettingKeys.AggressiveRate] = SettingsService.ToText(a);
        }

        try
        {
            await _settings.SetManyAsync(values);
        }
        catch (Exception ex)
        {
            Errors.Note("The projection settings could not be saved.", ex);
        }
    }

    private static string DescribeSpan(DateOnly from, DateOnly to)
    {
        var months = (to.Year - from.Year) * 12 + to.Month - from.Month - (to.Day < from.Day ? 1 : 0);
        var (years, rest) = (months / 12, months % 12);

        string Months(int n) => Loc.Plural(n, "{0} month", "{0} months");
        string Years(int n) => Loc.Plural(n, "{0} year", "{0} years");

        return (years, rest) switch
        {
            (0, 0) => Loc.T("less than a month"),
            (0, _) => Months(rest),
            (_, 0) => Years(years),
            _ => Loc.F("{0} and {1}", Years(years), Months(rest)),
        };
    }
}

/// <summary>A scope pill: one portfolio, or both (CategoryId null).</summary>
public partial class ScopeOption(string label, int? categoryId) : ObservableObject
{
    public string Label { get; } = label;

    public int? CategoryId { get; } = categoryId;

    [ObservableProperty]
    private bool _isSelected;

    public override string ToString() => Label;
}

public sealed record HoldingRow(
    string Name,
    string Context,
    string PaidIn,
    string Worth,
    string Gain,
    string GainPercent,
    bool IsLoss,
    string LastValued,
    string Note)
{
    public bool HasNote => Note.Length > 0;

    public override string ToString() => Name;
}

public sealed record HoldingOption(string Name, int CategoryId, int? SubcategoryId)
{
    public override string ToString() => Name;
}

/// <summary>A valuation as its table shows it: each column's text, and what that column sorts by.</summary>
public sealed record ValuationRow(
    PortfolioValuation Source,
    DateOnly Date,
    string DateText,
    string Holding,
    decimal Value,
    string ValueText,
    string Note,
    string? OriginalText = null)
{
    // What a screen reader announces for the row, rather than the record's code-like default.
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{DateText}, {Holding}, {ValueText}");
}

/// <summary>A choice in the valuations filter; <see cref="Holding"/> null means every holding.</summary>
public sealed record HoldingFilterOption(string Name, HoldingOption? Holding)
{
    public override string ToString() => Name;
}
