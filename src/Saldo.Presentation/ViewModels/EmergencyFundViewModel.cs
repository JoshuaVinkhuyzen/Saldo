using System.Collections.ObjectModel;
using Saldo.Presentation.Localization;
using Saldo.Presentation.Messages;
using Saldo.Presentation.Services;
using Saldo.Core.Dtos;
using Saldo.Core.Formatting;
using Saldo.Core.Rates;
using Saldo.Core.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Saldo.Core;

namespace Saldo.Presentation.ViewModels;

/// <summary>
/// The emergency fund: what a buffer should hold, from the user's own recent spending, set against
/// a guess at what is saved (the Ledger's running total as of today; always called a guess). The
/// average month comes from the last year — or from as much history as there is — and the months
/// slider only says how many such months to cover: it moves the target and nothing else. Both
/// choices apply live and are remembered.
/// </summary>
public partial class EmergencyFundViewModel : PageViewModel
{
    public const int MinimumMonths = EmergencyFundService.MinimumMonths;
    public const int MaximumMonths = EmergencyFundService.MaximumMonths;

    // Theme brushes (keys in Themes/Saldo.xaml), so a dark theme recolours them. Everyday spending
    // wears the brand accent, one-offs the expense colour, Investment and Pension a neutral —
    // they are saving rather than spending.
    private const string OrdinaryBrush = "Accent";
    private const string OneOffBrush = "Expense";
    private const string PortfolioBrush = "Saving";

    private readonly IEmergencyFundService _emergencyFundService;
    private readonly IStartingBalanceService _startingBalances;
    private readonly IBalanceCheckService _balanceChecks;
    private readonly IDialogService _dialogs;
    private readonly IValueFormatter _format;
    private readonly IDateTimeProvider _clock;

    // The slider moves only the target, which is worked out again from what is loaded on every
    // step, so the page follows the thumb (Joshua, 2026-11-20: never held until release). The
    // one-offs switch changes what is counted and needs the entries: it waits a moment. Either
    // choice is written down only once it has settled.
    private readonly Debouncer _recalculate = new(TimeSpan.FromMilliseconds(120));
    private readonly Debouncer _remember = new(TimeSpan.FromMilliseconds(900));

    // A rate being typed applies once the typing pauses, and is written down once it has settled.
    private readonly Debouncer _rateTyped = new(TimeSpan.FromMilliseconds(400));
    private readonly Debouncer _rememberRate = new(TimeSpan.FromMilliseconds(900));
    private YearlyRate? _rate;
    private EmergencyFundResult? _lastFund;
    private SavedEstimate? _lastSaved;
    private bool _choicesLoaded;
    private bool _suspend;
    private readonly IExchangeRates? _rates;
    private int _loadVersion;

    public int MinimumMonthsValue => MinimumMonths;

    public int MaximumMonthsValue => MaximumMonths;

    [ObservableProperty]
    private int _months = 6;

    [ObservableProperty]
    private bool _includeOneOffs;

    [ObservableProperty]
    private string _targetText = string.Empty;

    [ObservableProperty]
    private string _monthlyText = string.Empty;

    [ObservableProperty]
    private string _weeklyText = string.Empty;

    [ObservableProperty]
    private string _monthsLabel = string.Empty;

    /// <summary>"Enough for 6 months at € 2.406,00 a month."</summary>
    [ObservableProperty]
    private string _targetNote = string.Empty;

    /// <summary>What the average rests on: a year of spending, or the few days there are so far.</summary>
    [ObservableProperty]
    private string _basisText = string.Empty;

    /// <summary>Under "per month" and "per week": over how long the average was taken.</summary>
    [ObservableProperty]
    private string _averageNote = string.Empty;

    /// <summary>True while the ledger does not reach back a year: the figures then rest on less, and say so.</summary>
    [ObservableProperty]
    private bool _isShortHistory;

    [ObservableProperty]
    private string _oneOffNote = string.Empty;

    [ObservableProperty]
    private bool _hasSpending;

    [ObservableProperty]
    private string? _errorMessage;

    /// <summary>Everyday, one-offs, Investment &amp; Pension: what the period's expenses were.</summary>
    public ObservableCollection<BreakdownPart> Breakdown { get; } = [];

    public ObservableCollection<SliceBar> Slices { get; } = [];

    public ObservableCollection<TopCategory> TopCategories { get; } = [];

    /// <summary>Where the dashed monthly-average line sits: a fraction of the plot's height, from the baseline.</summary>
    [ObservableProperty]
    private double _averageLine;

    [ObservableProperty]
    private string _averageLineLabel = string.Empty;

    [ObservableProperty]
    private string _firstSliceLabel = string.Empty;

    [ObservableProperty]
    private string _lastSliceLabel = string.Empty;

    // ---- what is saved, set against the fund ----------------------------------------------------

    /// <summary>The guess at what is saved, as money; empty when the Ledger has no entries yet.</summary>
    [ObservableProperty]
    private string _savedText = string.Empty;

    /// <summary>False when there is no guess to show a figure for (an empty Ledger).</summary>
    [ObservableProperty]
    private bool _hasSavedFigure;

    /// <summary>Where the guess stands: "About 4 of your 6 months covered." and the like.</summary>
    [ObservableProperty]
    private string _savedHeadline = string.Empty;

    /// <summary>How far there is to go, or what is spare; empty when neither applies.</summary>
    [ObservableProperty]
    private string _savedDetail = string.Empty;

    /// <summary>Saved as a share of the target, in words beside the bar: "75 % of € 6.000,00".</summary>
    [ObservableProperty]
    private string _savedShareText = string.Empty;

    /// <summary>Why it is only a guess, and since when it counts.</summary>
    [ObservableProperty]
    private string _savedNote = string.Empty;

    /// <summary>True when there is something saved and a target to set it against, so the bar is drawn.</summary>
    [ObservableProperty]
    private bool _showsCoverage;

    /// <summary>Where the guess stands, for a view that words or draws the cases differently.</summary>
    [ObservableProperty]
    private FundState _savedState = FundState.NoEntries;

    /// <summary>
    /// True when the ledger has no starting balance: the card then offers one, since without it
    /// the guess leaves out everything from before the first entry.
    /// </summary>
    [ObservableProperty]
    private bool _offersStartingBalance;

    // ---- the rate on savings, for looking ahead ------------------------------------------------

    /// <summary>The savings account's yearly rate, as typed; empty means none.</summary>
    [ObservableProperty]
    private string _rateText = string.Empty;

    [ObservableProperty]
    private bool _rateInvalid;

    /// <summary>Why the rate typed can't be used, when it can't.</summary>
    [ObservableProperty]
    private string? _rateError;

    /// <summary>"At 2,5 % this earns about € 410 a year."; empty without a rate or anything saved.</summary>
    [ObservableProperty]
    private string _interestText = string.Empty;

    /// <summary>When the fund is reached at this pace: "At this pace, about March 2027."; empty once it is.</summary>
    [ObservableProperty]
    private string _paceText = string.Empty;

    /// <summary>What the pace is worked out from, and that it is an estimate.</summary>
    [ObservableProperty]
    private string _paceNote = string.Empty;

    /// <summary>The rate field is shown once there is a guess at what is saved.</summary>
    [ObservableProperty]
    private bool _showsRate;

    public string RateHint => _format.FormatNumber(0m, 1);

    /// <summary>One part per month of coverage chosen, each filled as far as the guess reaches (0–1).</summary>
    public BulkObservableCollection<CoverageMonth> Coverage { get; } = [];

    public EmergencyFundViewModel(
        IEmergencyFundService emergencyFundService,
        IStartingBalanceService startingBalances,
        IBalanceCheckService balanceChecks,
        IDialogService dialogs,
        IValueFormatter formatter,
        IDateTimeProvider clock,
        IExchangeRates? rates = null)
        : base(clock)
    {
        _emergencyFundService = emergencyFundService;
        _startingBalances = startingBalances;
        _balanceChecks = balanceChecks;
        _dialogs = dialogs;
        _format = formatter;
        _clock = clock;
        _rates = rates;
    }

    // Nothing here depends on valuations.
    protected override bool Concerns(DataKind kind) => kind != DataKind.Valuations;

    // A new decimal sign rewrites the rate in the field; anything else leaves what is typed alone.
    protected override void OnDataChanged(DataKind kind)
    {
        if (kind == DataKind.Formats && _rate is { } rate && !RateInvalid)
        {
            _suspend = true;
            RateText = FormatRate(rate);
            _suspend = false;
        }
    }

    public override async Task LoadAsync()
    {
        ErrorMessage = null;
        try
        {
            if (!_choicesLoaded)
            {
                var months = await _emergencyFundService.GetConfiguredMonthsAsync();
                var includeOneOffs = await _emergencyFundService.GetIncludeOneOffsAsync();
                var rate = await _emergencyFundService.GetSavingsRateAsync();

                _suspend = true;
                Months = Math.Clamp(months, MinimumMonths, MaximumMonths);
                IncludeOneOffs = includeOneOffs;
                _rate = rate;
                RateText = rate is { } r ? FormatRate(r) : string.Empty;
                _suspend = false;
                _choicesLoaded = true;
            }

            MonthsLabel = Loc.Plural(Months, "{0} month", "{0} months");
            await CalculateAsync();
        }
        catch (Exception ex)
        {
            _suspend = false;
            ErrorMessage = Errors.Describe(ex);
        }
    }

    /// <summary>One month less: a phone's − beside the slider, where a month is a few pixels of track (A-L8, 0.4.0).</summary>
    [RelayCommand(CanExecute = nameof(CanFewerMonths))]
    private void FewerMonths() => Months = Math.Max(Months - 1, MinimumMonths);

    private bool CanFewerMonths() => Months > MinimumMonths;

    /// <summary>One month more: the phone's +.</summary>
    [RelayCommand(CanExecute = nameof(CanMoreMonths))]
    private void MoreMonths() => Months = Math.Min(Months + 1, MaximumMonths);

    private bool CanMoreMonths() => Months < MaximumMonths;

    partial void OnMonthsChanged(int value)
    {
        FewerMonthsCommand.NotifyCanExecuteChanged();
        MoreMonthsCommand.NotifyCanExecuteChanged();
        MonthsLabel = Loc.Plural(value, "{0} month", "{0} months");
        if (_suspend || !_choicesLoaded)
        {
            return;
        }

        if (_lastFund is { } fund && _lastSaved is { } saved)
        {
            // No database: the average month is known, only the multiplication changes.
            ShowFund(fund.ForMonths(value), saved);
        }
        else
        {
            _recalculate.Run(CalculateAsync);
        }

        _remember.Run(RememberAsync);
    }

    partial void OnIncludeOneOffsChanged(bool value)
    {
        if (_suspend || !_choicesLoaded)
        {
            return;
        }

        _recalculate.Run(CalculateAsync);
        _remember.Run(RememberAsync);
    }

    private async Task RememberAsync()
    {
        try
        {
            await _emergencyFundService.SaveChoicesAsync(Months, IncludeOneOffs);
        }
        catch (Exception ex)
        {
            Errors.Note("The emergency fund choices could not be saved.", ex);
        }
    }

    private async Task CalculateAsync()
    {
        // The calculation runs off this thread: the slider can move on before it answers, and
        // only the newest answer is shown.
        var version = ++_loadVersion;
        try
        {
            var result = await _emergencyFundService.CalculateTargetAsync(Months, IncludeOneOffs);
            var saved = await _emergencyFundService.EstimateSavedAsync();
            if (version == _loadVersion)
            {
                ErrorMessage = null;
                Show(result);

                // The slider may have moved while this was on its way: show the months it is on now.
                ShowFund(result.ForMonths(Months), saved);
                await FollowRatesAsync(version, result, saved);
            }
        }
        catch (Exception ex)
        {
            if (version == _loadVersion)
            {
                ErrorMessage = Errors.Describe(ex);
            }
        }
    }

    /// <summary>
    /// Money kept in other currencies is worth what today's rates say. The page shows without
    /// waiting for them, and follows once they are in; offline it stays at the check's own rates.
    /// </summary>
    private async Task FollowRatesAsync(int version, EmergencyFundResult result, SavedEstimate saved)
    {
        if (_rates is null || saved.LatestCheck is not { } check || _format.Settings.ListedCurrency is not { } main)
        {
            return;
        }

        try
        {
            var moved = await RateMovement.SinceAsync(_rates, check.Parts, main.Code, saved.AsOf);
            if (moved != 0m && version == _loadVersion)
            {
                ShowFund(result.ForMonths(Months), saved with { LatestCheck = check with { RateMovement = moved } });
            }
        }
        catch (Exception ex)
        {
            Errors.Note("What exchange rates did to the savings could not be worked out.", ex);
        }
    }

    /// <summary>What depends on the months chosen: the target, what is saved set against it, and the pace.</summary>
    private void ShowFund(EmergencyFundResult result, SavedEstimate saved)
    {
        (_lastFund, _lastSaved) = (result, saved);
        TargetText = _format.FormatMoney(result.TargetAmount);
        TargetNote = Loc.F("Enough for {0} at {1} a month.", Loc.Plural(result.Months, "{0} month", "{0} months"), _format.FormatMoney(result.MonthlyAverage));
        ShowSaved(result, saved);
        ShowPace();
    }

    /// <summary>What the months chosen don't change: the average, what it rests on, the breakdown and the bars.</summary>
    private void Show(EmergencyFundResult result)
    {
        MonthlyText = _format.FormatMoney(result.MonthlyAverage);
        WeeklyText = _format.FormatMoney(result.WeeklyAverage);
        HasSpending = result.CountedAmount > 0;
        IsShortHistory = result.IsShortHistory && HasSpending;

        var span = _format.FormatDateRange(result.FromDate.AddDays(1), result.ToDate);
        if (IsShortHistory)
        {
            // Honest about how little it rests on, rather than a confident figure from a week of entries.
            var days = Loc.Plural(result.HistoryDays, "{0} day", "{0} days");
            BasisText = Loc.F("Worked out from the {0} of entries you have so far ({1}). It gets steadier as your history grows.", days, span);
            AverageNote = Loc.F("from {0} of entries", days);
        }
        else
        {
            BasisText = Loc.F("Worked out from what you spent in the last 12 months ({0}).", span);
            AverageNote = Loc.T("on average, over the last 12 months");
        }

        OneOffNote = result.OneOffAmount == 0m
            ? Loc.T("There were no one-off purchases in this period.")
            : result.IncludesOneOffs
                ? Loc.F("One-off purchases ({0}) are counted, as if they could happen again.", _format.FormatMoney(result.OneOffAmount))
                : Loc.F("One-off purchases ({0}) are left out, as they are not everyday costs.", _format.FormatMoney(result.OneOffAmount));

        BuildBreakdown(result);
        BuildSlices(result);
        BuildTopCategories(result);
    }

    private void ShowSaved(EmergencyFundResult result, SavedEstimate saved)
    {
        var standing = FundStanding.Of(result, saved);
        SavedState = standing.State;
        HasSavedFigure = saved.HasAnything;
        SavedText = saved.HasAnything ? _format.FormatMoney(standing.Saved) : string.Empty;
        ShowsCoverage = standing.State is FundState.Short or FundState.Reached;
        // From a balance check on, the guess no longer rests on the starting balance: it isn't offered.
        OffersStartingBalance = !saved.HasStartingBalance && !saved.HasCheck;

        var months = Loc.Plural(result.Months, "{0} month", "{0} months");

        // Every case keeps it a guess: "about", "by Saldo's count", and the note under the figure.
        // With a starting balance the guess starts from it; without, it says what it leaves out.
        SavedNote = saved switch
        {
            { LatestCheck: { } check } => Loc.F(
                "A guess: your balance check of {0} on {1}, plus what came in minus what went out in your Ledger since. It is only as good as your Ledger is complete.",
                _format.FormatMoney(check.Amount),
                _format.FormatDate(check.Date)),
            { StartingAmount: { } amount, StartingDate: { } date } => Loc.F(
                "A guess: your starting balance of {0} on {1}, plus what came in minus what went out in your Ledger. It is only as good as your Ledger is complete.",
                _format.FormatMoney(amount),
                _format.FormatDate(date)),
            { Since: { } first } => Loc.F(
                "A guess: what came in minus what went out in your Ledger since {0}. Money you had before then isn't in it unless you add it as a starting balance.",
                _format.FormatDate(first)),
            _ => string.Empty,
        };
        if (saved.LatestCheck is { RateMovement: not 0m } moved)
        {
            SavedNote += " " + Loc.F("Exchange rates since then changed it by {0}.", _format.FormatSignedMoney(moved.RateMovement));
        }

        switch (standing.State)
        {
            case FundState.NoEntries:
                SavedHeadline = Loc.T("Nothing to go on yet.");
                SavedDetail = Loc.T("Once your Ledger has entries, or a starting balance, Saldo can guess from them what you have saved.");
                break;

            case FundState.NothingSaved:
                SavedHeadline = standing.Saved < 0m
                    ? Loc.T("Your Ledger shows more going out than coming in.")
                    : Loc.T("Your Ledger shows as much going out as coming in.");

                // Most likely money from before the first entry is missing, not that nothing is saved.
                SavedDetail = saved.HasCheck
                    ? Loc.T("So Saldo can't guess what you have saved. Most likely something is missing from your Ledger since your balance check.")
                    : saved.HasStartingBalance
                    ? Loc.T("So Saldo can't guess what you have saved. Most likely something is missing from your Ledger, or the starting balance is too low.")
                    : Loc.T("So Saldo can't guess what you have saved. Most likely what you had before your first entry is missing: add it as a starting balance.");
                break;

            case FundState.NoSpending:
                SavedHeadline = Loc.T("There is no spending yet to set it against.");
                SavedDetail = string.Empty;
                break;

            case FundState.Short:
                // Whole months, rounded down: 5,8 months is not yet 6 of 6.
                var whole = (int)Math.Floor(standing.MonthsCovered);
                SavedHeadline = whole < 1
                    ? Loc.T("Not yet one month covered, by Saldo's count.")
                    : Loc.F("About {0} of your {1} covered, by Saldo's count.", whole, months);
                SavedDetail = Loc.F("About {0} to go.", _format.FormatWholeMoney(standing.ToGo));
                break;

            case FundState.Reached:
                SavedHeadline = Loc.F("Enough for your {0}, by Saldo's count.", months);
                SavedDetail = standing.Spare >= 1m
                    ? Loc.F("About {0} more than the fund needs.", _format.FormatWholeMoney(standing.Spare))
                    : string.Empty;
                break;
        }

        SavedShareText = ShowsCoverage
            ? Loc.F("{0} of the fund ({1})", _format.FormatShare(standing.Share), _format.FormatMoney(standing.Target))
            : string.Empty;

        // One change for the bar, not one per month: it is redrawn on every step of the slider.
        Coverage.ReplaceAll(ShowsCoverage
            ? Enumerable.Range(0, result.Months).Select(month =>
            {
                var filled = (double)Math.Clamp(standing.MonthsCovered - month, 0m, 1m);
                return new CoverageMonth(filled, 1 - filled);
            })
            : []);
    }

    /// <summary>"Not right? Enter what you have": a balance check for today, from the "What you have saved" card.</summary>
    [RelayCommand]
    private async Task CheckBalanceAsync()
    {
        ErrorMessage = null;
        try
        {
            await BalanceCheckEditViewModel.OpenAsync(_balanceChecks, _dialogs, _format, _clock, rates: _rates);
        }
        catch (Exception ex)
        {
            ErrorMessage = Errors.Describe(ex);
        }
    }

    /// <summary>Adds the starting balance, or changes it: from the "What you have saved" card.</summary>
    [RelayCommand]
    private async Task EditStartingBalanceAsync()
    {
        ErrorMessage = null;
        try
        {
            await StartingBalanceEditViewModel.OpenAsync(_startingBalances, _dialogs, _format, _clock);
        }
        catch (Exception ex)
        {
            ErrorMessage = Errors.Describe(ex);
        }
    }

    partial void OnRateTextChanged(string value)
    {
        RateInvalid = false;
        RateError = null;
        if (_suspend || !_choicesLoaded)
        {
            return;
        }

        _rateTyped.Run(ApplyTypedRateAsync);
    }

    /// <summary>The rate typed, once typing pauses: read leniently, checked, shown, and then remembered.</summary>
    private Task ApplyTypedRateAsync()
    {
        YearlyRate? rate = null;
        if (!string.IsNullOrWhiteSpace(RateText))
        {
            if (!_format.TryParseNumber(RateText, out var typed)
                || !new YearlyRate(typed).IsWithin(YearlyRate.LowestSavingsRate, YearlyRate.HighestSavingsRate))
            {
                RateInvalid = true;
                RateError = Loc.F("Enter the rate as a percentage between {0} and {1}.", YearlyRate.LowestSavingsRate, YearlyRate.HighestSavingsRate);

                // The lines beside the box must not go on quoting the rate it no longer shows.
                ShowPace();
                return Task.CompletedTask;
            }

            rate = new YearlyRate(Math.Round(typed, 2, MidpointRounding.AwayFromZero));
        }

        _rate = rate;
        ShowPace();
        _rememberRate.Run(RememberRateAsync);
        return Task.CompletedTask;
    }

    private async Task RememberRateAsync()
    {
        try
        {
            await _emergencyFundService.SaveSavingsRateAsync(_rate?.Percent);
        }
        catch (Exception ex)
        {
            Errors.Note("The savings rate could not be saved.", ex);
        }
    }

    // As typed, without trailing zeros: "2", "2,5", "2,25".
    private string FormatRate(YearlyRate rate) =>
        _format.FormatNumber(rate.Percent, rate.Percent == Math.Round(rate.Percent) ? 0 : rate.Percent == Math.Round(rate.Percent, 1) ? 1 : 2);

    /// <summary>
    /// What the rate earns, and when the fund is reached at this pace: the guess at what is saved
    /// growing at the rate plus the average monthly left over. Saldo adds no interest itself; this
    /// is only looking ahead, and says it is an estimate.
    /// </summary>
    private void ShowPace()
    {
        InterestText = PaceText = PaceNote = string.Empty;
        if (_lastFund is not { } fund || _lastSaved is not { } saved)
        {
            ShowsRate = false;
            return;
        }

        var standing = FundStanding.Of(fund, saved);
        ShowsRate = saved.HasAnything;

        // A rate the box outlines as unusable is not used: until it is put right, the page looks
        // ahead without one, and says nothing about what a rate would earn. What is remembered
        // stays the last usable rate.
        var usable = RateInvalid ? null : _rate;
        var projection = SavingsProjector.ToTarget(Today, standing.Saved, standing.Target, fund.MonthlyLeftOver, usable);
        if (usable is { } rate && standing.Saved > 0m)
        {
            InterestText = Loc.F("At {0} % this earns about {1} a year.", FormatRate(rate), _format.FormatWholeMoney(projection.YearlyInterest));
        }

        // Only while short of the target: once reached, there is nothing to say about when.
        if (standing.State != FundState.Short)
        {
            return;
        }

        var perMonth = _format.FormatWholeMoney(fund.MonthlyLeftOver);
        var leftOver = fund.IsShortHistory
            ? Loc.F("{0} left over in an average month so far", perMonth)
            : Loc.F("{0} left over in an average month of the last 12", perMonth);
        // "plus -€ 500 left over" says nothing: going backwards is said as such.
        PaceNote = fund.MonthlyLeftOver < 0m
            ? Loc.F("An estimate: in an average month, about {0} more went out than came in.", _format.FormatWholeMoney(-fund.MonthlyLeftOver))
            : usable is { } r
            ? Loc.F("An estimate: what you have saved now, plus {0}, plus {1} % a year. Rates and spending change.", leftOver, FormatRate(r))
            : Loc.F("An estimate: what you have saved now, plus {0}. Rates and spending change.", leftOver);

        PaceText = projection.Pace switch
        {
            SavingsPace.Reached => Loc.F("At this pace, about {0}.", _format.FormatMonth(projection.ReachedOn!.Value)),
            SavingsPace.TooLong => Loc.T("At this pace, not within 50 years."),
            _ when fund.MonthlyLeftOver <= 0m && usable is not null => Loc.T("At this pace it isn't reached: nothing is left over in an average month, and the interest alone won't get there."),
            _ when fund.MonthlyLeftOver <= 0m => Loc.T("At this pace it isn't reached: nothing is left over in an average month."),
            _ => Loc.T("At this pace it isn't reached."),
        };
    }

    private void BuildBreakdown(EmergencyFundResult result)
    {
        Breakdown.Clear();
        var whole = result.OrdinaryAmount + result.OneOffAmount + result.PortfolioAmount;
        if (whole == 0m)
        {
            return;
        }

        void Add(string name, string brushKey, decimal amount, bool counted)
        {
            Breakdown.Add(new BreakdownPart(
                name,
                brushKey,
                _format.FormatMoney(amount),
                counted ? Loc.T("counted") : Loc.T("left out"),
                counted,
                (double)(amount / whole),
                amount > 0));
        }

        Add(Loc.T("Everyday spending"), OrdinaryBrush, result.OrdinaryAmount, true);
        Add(Loc.T("One-off purchases"), OneOffBrush, result.OneOffAmount, result.IncludesOneOffs);
        Add(Loc.T("Investment & Pension"), PortfolioBrush, result.PortfolioAmount, false);
    }

    private void BuildSlices(EmergencyFundResult result)
    {
        Slices.Clear();
        if (result.Slices.Count == 0)
        {
            return;
        }

        // One scale for every bar: the tallest, one-offs included, so the switch never rescales —
        // and at least the average, so its line always fits.
        var largest = Math.Max(result.Slices.Max(s => s.Ordinary + s.OneOff), result.MonthlyAverage);
        if (largest == 0m)
        {
            largest = 1m;
        }

        foreach (var slice in result.Slices)
        {
            var range = _format.FormatDateRange(slice.From.AddDays(1), slice.To);
            var tip = slice.OneOff == 0m
                ? $"{range}: {_format.FormatMoney(slice.Ordinary)}"
                : Loc.F("{0}: {1} everyday, {2} one-off", range, _format.FormatMoney(slice.Ordinary), _format.FormatMoney(slice.OneOff))
                  + (result.IncludesOneOffs ? string.Empty : " " + Loc.T("(left out)"));

            Slices.Add(new SliceBar(
                tip,
                (double)(slice.Ordinary / largest),
                (double)(slice.OneOff / largest),
                result.IncludesOneOffs));
        }

        AverageLine = (double)(result.MonthlyAverage / largest);
        AverageLineLabel = Loc.F("Average {0}", _format.FormatMoney(result.MonthlyAverage));
        FirstSliceLabel = _format.FormatMediumDate(result.Slices[0].From.AddDays(1));
        LastSliceLabel = Loc.T("Today");
    }

    private void BuildTopCategories(EmergencyFundResult result)
    {
        TopCategories.Clear();
        if (result.CountedAmount == 0m)
        {
            return;
        }

        foreach (var category in result.TopCategories)
        {
            var share = (double)(category.Amount / result.CountedAmount);

            // Per month, like every other figure on the page: the category's share of the average
            // month. (It used to be the total over the whole period, beside a caption about a month.)
            var perMonth = Saldo.Core.Money.Round(category.Amount * result.MonthlyAverage / result.CountedAmount);
            TopCategories.Add(new TopCategory(
                category.Name,
                category.Color,
                _format.FormatMoney(perMonth),
                _format.FormatShare(share),
                share,
                1 - share));
        }
    }
}

/// <summary>One part of what was spent: its share of the whole as a fraction, for the stacked bar.</summary>
public sealed record BreakdownPart(
    string Name,
    string BrushKey,
    string Amount,
    string Status,
    bool IsCounted,
    double Share,
    bool HasAmount)
{
    // What a screen reader says for the item; a record's own text would be its field list.
    public override string ToString() => $"{Name}: {Amount}, {Status}";
}

/// <summary>A month-long slice: everyday spending, with its one-offs stacked on top, as fractions of the plot's height.</summary>
public sealed record SliceBar(string ToolTip, double Ordinary, double OneOff, bool OneOffCounted)
{
    public bool HasOneOff => OneOff > 0;

    // What a screen reader says for the item; a record's own text would be its field list.
    public override string ToString() => ToolTip;
}

/// <summary>One month of the coverage chosen: how much of it the guess at what is saved would pay for, as a fraction.</summary>
public sealed record CoverageMonth(double Filled, double Rest);

public sealed record TopCategory(string Name, string Color, string Amount, string Share, double Filled, double Rest)
{
    // What a screen reader says for the item; a record's own text would be its field list.
    public override string ToString() => $"{Name}: {Amount} ({Share})";
}
