using System.Collections.ObjectModel;
using System.Globalization;
using Saldo.Presentation.Charts;
using Saldo.Presentation.Localization;
using Saldo.Presentation.Messages;
using Saldo.Presentation.Services;
using Saldo.Core;
using Saldo.Core.Dtos;
using Saldo.Core.Entities;
using Saldo.Core.Enums;
using Saldo.Core.Formatting;
using Saldo.Core.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;

namespace Saldo.Presentation.ViewModels;

/// <summary>
/// The Debt page, built like Investments: what is owed now, what was repaid and what the debt has
/// cost, per debt (each a subcategory of Debt) or all together; a chart of what is owed falling,
/// and an estimate of when it is paid off — with a second line for paying a little more. Repayments
/// are Ledger entries; balance updates bring in interest and fees. Estimates, never promises.
/// </summary>
public partial class DebtViewModel : PageViewModel
{
    private readonly IDebtService _debts;
    private readonly ICategoryService _categories;
    private readonly IDialogService _dialogs;
    private readonly IValueFormatter _format;
    private readonly IDateTimeProvider _clock;

    // The chart follows typing after a short pause, as Investments' does.
    private readonly Debouncer _redraw = new(TimeSpan.FromMilliseconds(150));
    private readonly Debouncer _undoTimer = new(TimeSpan.FromSeconds(6));
    private Func<Task>? _undo;

    // The scope shown, set from the pill that was clicked (see InvestmentViewModel for why).
    private ScopeOption? _scope;
    private DebtOverview? _all;
    private DebtOverview? _shown;
    private bool _suspend;
    private int _loadVersion;

    /// <summary>Raised by "Rename or remove": the shell opens Settings on the Categories tab.</summary>
    public event EventHandler? CategoriesRequested;

    /// <summary>Raised by "Open them in the Ledger": the Debt entries with no debt chosen (bug W-H3, 0.4.0).</summary>
    public event EventHandler<DrillDownRequest>? DrillDownRequested;

    private Category? _debtCategory;

    // A debt just added: the page switches to it once it is in the list.
    private int? _pendingScope;

    public DebtViewModel(
        IDebtService debts,
        ICategoryService categories,
        IDialogService dialogs,
        IValueFormatter formatter,
        IDateTimeProvider clock)
        : base(clock)
    {
        _debts = debts;
        _categories = categories;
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

    /// <summary>A debt is a subcategory: the entry dialog, the Ledger's filter and Settings hear about it.</summary>
    private static void CategoriesChanged() => WeakReferenceMessenger.Default.Send(new DataChangedMessage(DataKind.Categories));

    // ---- what the page shows ------------------------------------------------------------------

    /// <summary>"All debts", then each debt. The id is the debt's (its subcategory's).</summary>
    public ObservableCollection<ScopeOption> Scopes { get; } = [];

    /// <summary>False until there is a debt: the page then shows how to begin instead.</summary>
    [ObservableProperty]
    private bool _hasDebts;

    /// <summary>The guide explains figures, a line and a list that only a debt brings.</summary>
    public override bool HasGuideSubject => HasDebts;

    /// <summary>"Repay a debt in the Ledger: an expense in Debt, …", with the category's own name.</summary>
    [ObservableProperty]
    private string _repaymentHowTo = string.Empty;

    [ObservableProperty]
    private string? _unassignedNote;

    [ObservableProperty]
    private string _owedText = string.Empty;

    [ObservableProperty]
    private string _owedNote = string.Empty;

    /// <summary>Nothing owed: the figure is not drawn in the expense colour, and says so in words.</summary>
    [ObservableProperty]
    private bool _isPaidOff;

    [ObservableProperty]
    private string _repaidText = string.Empty;

    [ObservableProperty]
    private string _repaidNote = string.Empty;

    [ObservableProperty]
    private string _costText = string.Empty;

    [ObservableProperty]
    private string _costNote = string.Empty;

    [ObservableProperty]
    private string _payoffText = string.Empty;

    [ObservableProperty]
    private string _payoffNote = string.Empty;

    public ObservableCollection<DebtRow> DebtRows { get; } = [];

    // ---- the chart and the estimate -------------------------------------------------------

    [ObservableProperty]
    private DebtChartData _chart = DebtChartData.Empty;

    [ObservableProperty]
    private bool _hasChart;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HistoryOnly))]
    private bool _showForecast = true;

    public bool HistoryOnly
    {
        get => !ShowForecast;
        set => ShowForecast = !value;
    }

    /// <summary>One debt is shown (or there is only one): its repayment can be changed and "paying more" tried.</summary>
    [ObservableProperty]
    private bool _canTryRepayments;

    [ObservableProperty]
    private string _repaymentText = string.Empty;

    [ObservableProperty]
    private string _repaymentHint = string.Empty;

    [ObservableProperty]
    private bool _repaymentInvalid;

    [ObservableProperty]
    private string _extraText = string.Empty;

    [ObservableProperty]
    private bool _extraInvalid;

    [ObservableProperty]
    private string? _projectionError;

    [ObservableProperty]
    private string _payoffHeadline = string.Empty;

    [ObservableProperty]
    private string _payoffDetail = string.Empty;

    [ObservableProperty]
    private string? _extraHeadline;

    [ObservableProperty]
    private string? _extraDetail;

    /// <summary>Which debts have no rate, so the estimate leaves their interest out.</summary>
    [ObservableProperty]
    private string? _rateNote;

    /// <summary>Names the lines in the legend: at the current repayment, and paying more.</summary>
    [ObservableProperty]
    private string _currentLineName = string.Empty;

    [ObservableProperty]
    private string? _extraLineName;

    // ---- balance updates --------------------------------------------------------------------

    public BulkObservableCollection<BalanceRow> Balances { get; } = [];

    [ObservableProperty]
    private bool _hasBalances;

    [ObservableProperty]
    private string _balanceCountText = string.Empty;

    [ObservableProperty]
    private string? _errorMessage;

    public string AmountHint => _format.FormatAmountForEditing(0m);

    public override async Task LoadAsync()
    {
        ErrorMessage = null;
        try
        {
            var category = _debtCategory = (await _categories.GetPortfolioCategoriesAsync(PortfolioCategory.Debt)).FirstOrDefault();
            RepaymentHowTo = Loc.F(
                "Repay a debt in the Ledger: an expense in {0}, with the debt chosen. A new loan starts with a balance update, not as income; money borrowed later on a debt, such as a card used, is income in {0}.",
                category?.Name ?? Loc.T("Debt"));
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

    private async Task ReloadAsync()
    {
        var version = ++_loadVersion;
        try
        {
            var all = await _debts.GetOverviewAsync();
            if (version != _loadVersion)
            {
                return;
            }

            ShowScopes(all);
            var scopeId = _scope?.CategoryId;
            var shownTask = scopeId is null ? Task.FromResult(all) : _debts.GetOverviewAsync(scopeId);
            var balancesTask = _debts.GetBalancesAsync(scopeId);
            await Task.WhenAll(shownTask, balancesTask);
            if (version != _loadVersion)
            {
                return;
            }

            _all = all;
            var shown = _shown = shownTask.Result;
            HasDebts = all.Debts.Count > 0;
            UnassignedNote = all.UnassignedEntries > 0
                ? Loc.Plural(all.UnassignedEntries,
                    "{0} entry in {1} has no debt chosen, so it is counted nowhere here. Open it in the Ledger and choose the debt.",
                    "{0} entries in {1} have no debt chosen, so they are counted nowhere here. Open them in the Ledger and choose the debt.",
                    _debtCategory?.Name ?? Loc.T("Debt"))
                : null;

            ShowFigures(shown);
            ShowRows(shown);
            ShowBalances(balancesTask.Result);

            // A new scope starts from what has been repaid lately, and "paying more" from a round
            // part of it. Neither is remembered.
            var editable = shown.Debts.Where(d => d.HasBalance && !d.IsPaidOff).ToList();
            CanTryRepayments = editable.Count == 1;
            _suspend = true;
            var monthly = editable.Sum(d => d.AverageMonthlyRepayment);
            RepaymentText = _format.FormatAmountForEditing(monthly);
            RepaymentHint = editable.Count == 1
                ? DescribeRepayment(editable[0])
                : Loc.T("Each debt at what you repaid on it lately. Choose one debt to try other amounts.");
            ExtraText = SuggestedExtra(monthly) is { } extra ? _format.FormatAmountForEditing(extra) : string.Empty;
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

    private void ShowScopes(DebtOverview all)
    {
        var wanted = all.Debts.Select(d => (Id: (int?)d.Id, d.Name)).Prepend((Id: null, Name: Loc.T("All debts"))).ToList();
        if (Scopes.Select(s => (s.CategoryId, s.Label)).SequenceEqual(wanted.Select(w => (w.Id, w.Name))))
        {
            return;
        }

        var selected = _pendingScope ?? _scope?.CategoryId;
        _pendingScope = null;
        foreach (var scope in Scopes)
        {
            scope.PropertyChanged -= OnScopeChanged;
        }

        Scopes.Clear();
        foreach (var (id, name) in wanted)
        {
            Scopes.Add(new ScopeOption(name, id));
        }

        // A debt that is gone takes the page back to all of them.
        _scope = Scopes.FirstOrDefault(s => s.CategoryId == selected) ?? Scopes[0];
        _scope.IsSelected = true;
        foreach (var scope in Scopes)
        {
            scope.PropertyChanged += OnScopeChanged;
        }
    }

    private string DescribeRepayment(DebtSummary debt)
    {
        var average = _format.FormatMoney(debt.AverageMonthlyRepayment);
        if (debt.AverageMonthlyRepayment == 0m)
        {
            return Loc.T("No repayments in the Ledger yet. Enter what you pay a month to see when it is paid off.");
        }

        return debt.RepaymentMonths >= 12m
            ? Loc.F("The last 12 months averaged {0} a month.", average)
            : Loc.F("Since your first payment, {0} ago, you have averaged {1} a month.",
                Loc.Plural((int)Math.Max(Math.Round(debt.RepaymentMonths), 1), "{0} month", "{0} months"), average);
    }

    /// <summary>A round quarter of the repayment (1, 2 or 5 × a power of ten, rounded down) to try paying more by.</summary>
    public static decimal? SuggestedExtra(decimal monthly)
    {
        var quarter = (double)monthly / 4;
        if (quarter < 1)
        {
            return null;
        }

        var magnitude = Math.Pow(10, Math.Floor(Math.Log10(quarter)));
        var step = new[] { 5, 2, 1 }.Select(m => m * magnitude).First(s => s <= quarter);
        return (decimal)step;
    }

    // A cost below zero: the lender's figures fell further than the Ledger's repayments explain.
    private static string MissingRepayment() =>
        Loc.T("Below zero: what is owed fell by more than the repayments in the Ledger. Is a repayment missing there?");

    private void ShowFigures(DebtOverview o)
    {
        IsPaidOff = o.IsPaidOff;
        var owing = o.Debts.Count(d => d.HasBalance && !d.IsPaidOff);
        var paidOff = o.Debts.Count(d => d.IsPaidOff);

        OwedText = o.HasBalance ? _format.FormatMoney(o.Owed) : "–";
        OwedNote = !o.HasBalance
            ? Loc.T("Add a balance update: what the lender says you owe.")
            : o.IsPaidOff
                ? Loc.T("Paid off. Nothing is owed.")
                : o.Debts.Count == 1
                    ? Loc.F("From the balance on {0}, with what you repaid and borrowed since.", _format.FormatMediumDate(o.Debts[0].LatestBalanceDate!.Value))
                    : paidOff > 0
                        ? Loc.F("{0}, {1} paid off", Loc.Plural(owing, "{0} debt still owed", "{0} debts still owed"), paidOff)
                        : Loc.Plural(owing, "{0} debt still owed", "{0} debts still owed");

        RepaidText = o.HasBalance ? _format.FormatMoney(o.NetRepaid) : "–";
        RepaidNote = o.FirstBalanceDate is not { } first
            ? string.Empty
            : o.Borrowed > 0m
                ? Loc.F("{0} repaid, {1} borrowed again, since {2}", _format.FormatMoney(o.Repaid), _format.FormatMoney(o.Borrowed), _format.FormatMediumDate(first))
                : Loc.F("since {0}", _format.FormatMediumDate(first));

        CostText = o.Cost is { } cost ? (cost < 0m ? _format.FormatSignedMoney(cost) : _format.FormatMoney(cost)) : "–";

        // Saldo only learns of interest from the lender: with no statement after the first, none is known.
        CostNote = !o.HasBalance
            ? string.Empty
            : o.Cost < 0m
                ? MissingRepayment()
            : o.Debts.Where(d => d.HasBalance).All(d => d.LatestBalanceDate == d.FirstBalanceDate)
                ? Loc.T("Interest and fees. None known yet: add a balance update from a statement.")
                : Loc.T("Interest and fees: what you paid that did not lower the debt.");
    }

    private void ShowRows(DebtOverview o)
    {
        DebtRows.Clear();
        foreach (var d in o.Debts)
        {
            var note = !d.HasBalance
                ? Loc.T("No balance update yet. Add one to say what is owed.")
                : d.Cost < 0m ? MissingRepayment()
                : d.IsArchived ? Loc.T("Archived") : string.Empty;
            DebtRows.Add(new DebtRow(
                d,
                d.Name,
                d.YearlyRate is { } rate ? Loc.F("{0} % a year", _format.FormatNumber(rate, rate == Math.Round(rate, 1) ? 1 : 2)) : Loc.T("no rate given"),
                d.HasBalance ? _format.FormatMoney(d.Owed) : "–",
                d.HasBalance ? _format.FormatMoney(d.NetRepaid) : "–",
                d.Cost is { } cost ? (cost < 0m ? _format.FormatSignedMoney(cost) : _format.FormatMoney(cost)) : "–",
                d.LatestBalanceDate is { } date ? _format.FormatDate(date) : Loc.T("never"),
                d.IsPaidOff ? Loc.T("Paid off") : string.Empty,
                note));
        }
    }

    private void ShowBalances(IReadOnlyList<PortfolioValuation> balances)
    {
        var today = _clock.Today;
        Balances.ReplaceAll(balances
            .OrderByDescending(v => v.Date)
            .ThenBy(v => v.Subcategory?.Name, CategoryService.NameOrder)
            .Select(v =>
            {
                var note = v.Notes ?? string.Empty;
                if (v.Date > today)
                {
                    note = note.Length == 0 ? Loc.T("Dated in the future: not counted yet.") : note + " · " + Loc.T("Dated in the future: not counted yet.");
                }

                return new BalanceRow(v, v.Date, _format.FormatDate(v.Date), v.Subcategory?.Name ?? v.Category!.Name, v.Value, _format.FormatMoney(v.Value), note);
            }));

        HasBalances = Balances.Count > 0;
        BalanceCountText = Loc.Plural(Balances.Count, "{0} balance update", "{0} balance updates");
    }

    // ---- the estimate -------------------------------------------------------------------------

    partial void OnRepaymentTextChanged(string value) => Restart();

    partial void OnExtraTextChanged(string value) => Restart();

    partial void OnShowForecastChanged(bool value) => Restart();

    private void Restart()
    {
        if (!_suspend)
        {
            _redraw.Run(Project);
        }
    }

    /// <summary>A typed amount: null when it cannot be used, zero when the box is empty.</summary>
    private decimal? ReadAmount(string text) =>
        string.IsNullOrWhiteSpace(text) ? 0m
        : _format.TryParseAmount(text, out var amount) && amount >= 0m && amount <= Money.Largest ? Money.Round(amount)
        : null;

    private void Project()
    {
        var o = _shown;
        var history = o?.History ?? [];
        HasChart = history.Count > 0;

        var owing = o?.Debts.Where(d => d.HasBalance && !d.IsPaidOff).ToList() ?? [];
        var noRate = owing.Where(d => d.YearlyRate is null).Select(d => d.Name).ToList();
        RateNote = noRate.Count == 0 ? null : Loc.F("No rate given for {0}: its interest is left out of this estimate.", string.Join(", ", noRate));

        var repayment = ReadAmount(RepaymentText);
        var extra = ReadAmount(ExtraText);
        RepaymentInvalid = CanTryRepayments && repayment is null;
        ExtraInvalid = CanTryRepayments && extra is null;
        ProjectionError = RepaymentInvalid
            ? Loc.T("Enter the monthly repayment as an amount of zero or more.")
            : ExtraInvalid
                ? Loc.T("Enter how much more as an amount of zero or more, or leave it empty.")
                : null;

        ExtraHeadline = ExtraDetail = ExtraLineName = null;
        CurrentLineName = string.Empty;

        if (o is null || !o.HasBalance)
        {
            Chart = new DebtChartData(history, []);
            PayoffText = "–";
            PayoffNote = HasDebts ? Loc.T("Add a balance update to see when it is paid off.") : string.Empty;
            PayoffHeadline = PayoffDetail = string.Empty;
            return;
        }

        if (owing.Count == 0)
        {
            Chart = new DebtChartData(history, []);
            PayoffText = Loc.T("Paid off");
            PayoffNote = Loc.T("Nothing is owed.");
            PayoffHeadline = Loc.T("Paid off");
            PayoffDetail = Loc.T("Nothing is owed, so there is nothing to estimate.");
            return;
        }

        // One debt: what was typed. Several: each at what it was repaid lately.
        var start = o.AsOf;
        DebtProjection ProjectAll(decimal more) => DebtProjector.Combine(owing
            .Select(d => DebtProjector.Project(
                start,
                d.Owed,
                (CanTryRepayments ? repayment ?? 0m : d.AverageMonthlyRepayment) + more,
                new YearlyRate(d.YearlyRate ?? 0m)))
            .ToList());

        if (ProjectionError is not null)
        {
            Chart = new DebtChartData(history, []);
            PayoffText = "–";
            PayoffNote = PayoffHeadline = PayoffDetail = string.Empty;
            return;
        }

        var now = ProjectAll(0m);
        var monthly = CanTryRepayments ? repayment!.Value : owing.Sum(d => d.AverageMonthlyRepayment);

        // Nothing repaid yet (a debt just added) is not "never paid off": it waits for a number.
        if (monthly == 0m)
        {
            Chart = new DebtChartData(history, []);
            PayoffText = "–";
            PayoffNote = Loc.T("no repayment yet");
            PayoffHeadline = Loc.T("No repayment yet");
            PayoffDetail = Loc.T("Enter what you repay a month to see when it is paid off.");
            return;
        }

        (PayoffHeadline, PayoffDetail) = Describe(now, monthly, owing.Count);
        PayoffText = now.PayoffDate is { } payoff ? _format.FormatMonth(payoff) : Loc.T("Not at this rate");
        PayoffNote = now.Status switch
        {
            PayoffStatus.Projected => Loc.F("in {0}, an estimate", DescribeMonths(now.Months)),
            PayoffStatus.TooLong => Loc.F("not within {0} years", DebtProjector.MaximumYears),
            _ => Loc.T("the repayment does not cover the interest"),
        };

        var lines = new List<DebtLine>();
        if (now.Status == PayoffStatus.Projected)
        {
            CurrentLineName = Loc.F("Repaying {0} a month", _format.FormatMoney(monthly));
            lines.Add(new DebtLine(CurrentLineName, now.Points, [5, 3], IsAlternative: false));
        }

        if (CanTryRepayments && extra is > 0m)
        {
            var more = ProjectAll(extra.Value);
            ExtraLineName = Loc.F("Paying {0} more", _format.FormatMoney(extra.Value));
            if (more.Status == PayoffStatus.Projected)
            {
                lines.Add(new DebtLine(ExtraLineName, more.Points, [1.5, 3], IsAlternative: true));
                ExtraHeadline = Loc.F("Paying {0} more a month: paid off in {1}", _format.FormatMoney(extra.Value), _format.FormatMonth(more.PayoffDate!.Value));
                ExtraDetail = now.Status == PayoffStatus.Projected
                    ? Loc.F("{0} sooner, with {1} less interest.", DescribeMonths(now.Months - more.Months), _format.FormatMoney(now.InterestToPay - more.InterestToPay))
                    : Loc.F("in {0}, with {1} interest still to pay.", DescribeMonths(more.Months), _format.FormatMoney(more.InterestToPay));
            }
            else
            {
                ExtraHeadline = Loc.F("Paying {0} more a month", _format.FormatMoney(extra.Value));
                ExtraDetail = Describe(more, monthly + extra.Value, owing.Count).Detail;
            }
        }

        Chart = new DebtChartData(history, ShowForecast ? lines : []);
    }

    private (string Headline, string Detail) Describe(DebtProjection p, decimal monthly, int debts) => p.Status switch
    {
        PayoffStatus.Projected => (
            Loc.F("Paid off in {0}", _format.FormatMonth(p.PayoffDate!.Value)),
            Loc.F("{0} from now, with {1} interest still to pay.", DescribeMonths(p.Months), _format.FormatMoney(p.InterestToPay))),
        PayoffStatus.TooLong => (
            Loc.F("Not paid off within {0} years", DebtProjector.MaximumYears),
            Loc.T("At this repayment what is owed falls, but too slowly to be paid off within that time.")),
        _ when debts > 1 => (
            Loc.T("Not paid off at this rate"),
            Loc.T("For at least one debt, what you repay does not cover the interest, so it never falls. Choose it to see by how much.")),
        _ => (
            Loc.T("Not paid off at this rate"),
            Loc.F("{0} a month does not cover the interest of {1} a month, so what is owed never falls. Repay more than {1} a month.",
                _format.FormatMoney(monthly), _format.FormatMoney(p.MonthlyInterestNow))),
    };

    private static string DescribeMonths(int months)
    {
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

    // ---- debts and balance updates --------------------------------------------------------------

    private List<DebtOption> Options() =>
        (_all?.Debts ?? []).Select(d => new DebtOption(d.Id, d.Name)).ToList();

    [RelayCommand]
    private async Task AddDebtAsync()
    {
        ErrorMessage = null;
        try
        {
            var dialog = new DebtEditViewModel(_debts, _dialogs, _format, _clock, existingNames: (_all?.Debts ?? []).Select(d => d.Name));
            if (await _dialogs.ShowAsync(dialog) && dialog.Created is { } created)
            {
                // The page shows the debt just added (polish, 0.4.0).
                _pendingScope = created.Id;
                CategoriesChanged();
                OfferUndo(Loc.F("Debt added: {0}", created.Name), async () =>
                {
                    await _debts.UndoAddDebtAsync(created.Id);
                    CategoriesChanged();
                });
            }
        }
        catch (Exception ex)
        {
            ErrorMessage = Errors.Describe(ex);
        }
    }

    [RelayCommand]
    private async Task EditDebtAsync(DebtRow row)
    {
        ErrorMessage = null;
        try
        {
            var dialog = new DebtEditViewModel(_debts, _dialogs, _format, _clock, row.Summary);
            if (await _dialogs.ShowAsync(dialog))
            {
                CategoriesChanged();
            }
        }
        catch (Exception ex)
        {
            ErrorMessage = Errors.Describe(ex);
        }
    }

    [RelayCommand]
    private async Task AddBalanceAsync()
    {
        ErrorMessage = null;
        var options = Options();
        if (options.Count == 0)
        {
            await AddDebtAsync();
            return;
        }

        try
        {
            var dialog = new DebtBalanceEditViewModel(_debts, _dialogs, _format, _clock, options, _scope?.CategoryId);
            if (await _dialogs.ShowAsync(dialog) && dialog.Saved is { } saved)
            {
                await ReloadAsync();
                // One per debt per day: saving on a day that has one replaces it, and says so (W-L4).
                OfferUndo(
                    saved.ReplacedExisting
                        ? Loc.F("Balance update replaced the one on that day: {0}", dialog.Description)
                        : Loc.F("Balance update added: {0}", dialog.Description),
                    () => _debts.UndoBalanceSaveAsync(saved));
            }
        }
        catch (Exception ex)
        {
            ErrorMessage = Errors.Describe(ex);
        }
    }

    [RelayCommand]
    public async Task EditBalanceAsync(BalanceRow row)
    {
        ErrorMessage = null;
        try
        {
            var dialog = new DebtBalanceEditViewModel(_debts, _dialogs, _format, _clock, Options(), null, row.Source);
            if (await _dialogs.ShowAsync(dialog) && dialog.Original is { } before)
            {
                await ReloadAsync();
                OfferUndo(
                    Loc.F("Balance update changed: {0}", dialog.Description),
                    () => _debts.RestoreBalanceAsync(before));
            }
        }
        catch (Exception ex)
        {
            ErrorMessage = Errors.Describe(ex);
        }
    }

    [RelayCommand]
    private async Task DeleteBalanceAsync(BalanceRow row)
    {
        ErrorMessage = null;
        try
        {
            var removed = await _debts.DeleteBalanceAsync(row.Source.Id);
            await ReloadAsync();
            OfferUndo(
                Loc.F("Balance update deleted: {0}, {1} on {2}", row.Debt, row.OwedText, row.DateText),
                () => _debts.RestoreBalanceAsync(removed));
        }
        catch (Exception ex)
        {
            ErrorMessage = Errors.Describe(ex);
        }
    }

    /// <summary>The Ledger, showing every Debt entry with no debt chosen, whatever its date.</summary>
    [RelayCommand]
    private void OpenUnassigned()
    {
        if (_debtCategory is not { } debt)
        {
            return;
        }

        DrillDownRequested?.Invoke(this, new DrillDownRequest(
            debt.Id, null, Loc.F("{0} · no debt chosen", debt.Name), new DateOnly(1900, 1, 1), new DateOnly(2200, 12, 31))
        {
            WithoutSubcategory = true,
        });
    }

    [RelayCommand]
    private void ManageDebts() => CategoriesRequested?.Invoke(this, EventArgs.Empty);
}

/// <summary>One debt in the page's list, its figures already written.</summary>
public sealed record DebtRow(
    DebtSummary Summary,
    string Name,
    string Rate,
    string Owed,
    string Repaid,
    string Cost,
    string LastUpdated,
    string Status,
    string Note)
{
    public bool IsPaidOff => Summary.IsPaidOff;

    public bool HasNote => Note.Length > 0;

    public override string ToString() => Name;
}

/// <summary>A balance update as its table shows it: each column's text, and what that column sorts by.</summary>
public sealed record BalanceRow(
    PortfolioValuation Source,
    DateOnly Date,
    string DateText,
    string Debt,
    decimal Owed,
    string OwedText,
    string Note)
{
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{DateText}, {Debt}, {OwedText}");
}
