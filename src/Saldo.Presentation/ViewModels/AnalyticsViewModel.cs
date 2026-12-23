using System.Collections.ObjectModel;
using System.Globalization;
using Saldo.Presentation.Charts;
using Saldo.Presentation.Localization;
using Saldo.Presentation.Messages;
using Saldo.Presentation.Services;
using Saldo.Core;
using Saldo.Core.Analytics;
using Saldo.Core.Formatting;
using Saldo.Core.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Saldo.Presentation.ViewModels;

public partial class AnalyticsViewModel : PageViewModel
{
    /// <summary>Slices a pie shows by name; the rest fold into "Other" so it stays readable.</summary>
    private const int PieSlices = 6;
    private const string OtherColor = "#B8AFA6";

    private readonly IAnalyticsService _analytics;
    private readonly IValueFormatter _format;

    // Picking a year with the arrow keys passes through every year on the way; the reload waits
    // until the choice has settled.
    private readonly Debouncer _settle = new(TimeSpan.FromMilliseconds(160));

    // Typing in the search box reloads once the typing pauses, not on every letter.
    private readonly Debouncer _typing = new(TimeSpan.FromMilliseconds(250));

    // The search the figures on screen were counted under: what a drill-through carries, which
    // need not be what is half typed in the box.
    private TextQuery _shownSearch = TextQuery.None;

    /// <summary>Raised when a cell is double-clicked; the shell switches to the Ledger.</summary>
    public event EventHandler<DrillDownRequest>? DrillDownRequested;

    /// <summary>
    /// Raised once the pivot's headers, rows and totals are all in place, so the view rebuilds its
    /// generated columns once per reload rather than once per header.
    /// </summary>
    public event EventHandler? PivotReloaded;

    public ObservableCollection<PivotRowViewModel> Rows { get; } = [];

    /// <summary>Parents plus the children of expanded parents — what the grid actually binds to.</summary>
    public BulkObservableCollection<PivotRowViewModel> FlatRows { get; } = [];

    public ObservableCollection<string> ColumnHeaders { get; } = [];

    /// <summary>The totals row: one cell per column.</summary>
    public IReadOnlyList<PivotCell> ColumnTotals { get; private set; } = [];

    /// <summary>The bottom-right corner: everything in the table added up.</summary>
    public PivotCell GrandTotalCell { get; private set; } = PivotCell.Empty;

    /// <summary>Net per column: the pivot's column totals drawn as bars.</summary>
    [ObservableProperty]
    private SignedBarChart _cashFlow = SignedBarChart.Empty;

    [ObservableProperty]
    private PieChartViewModel _expensePie = PieChartViewModel.Empty;

    [ObservableProperty]
    private PieChartViewModel _incomePie = PieChartViewModel.Empty;

    /// <summary>One small chart per category, biggest first.</summary>
    public ObservableCollection<CategoryChartViewModel> CategoryCharts { get; } = [];

    /// <summary>Names the scope the charts cover, e.g. "2026, per month" or "All years, per year".</summary>
    [ObservableProperty]
    private string _scopeLabel = string.Empty;

    /// <summary>The pies divide the whole span, so only the year matters: "2026" or "All years".</summary>
    [ObservableProperty]
    private string _yearLabel = string.Empty;

    /// <summary>
    /// "All years" first, then each year that has entries. A real item rather than a null, because
    /// a ComboBox shows a null selection as an empty box.
    /// </summary>
    public ObservableCollection<YearOption> YearOptions { get; } = [];

    /// <summary>The ComboBox side of <see cref="SelectedYear"/>. Nulls written while the list is rebuilt are ignored.</summary>
    public YearOption? SelectedYearOption
    {
        get => YearOptions.FirstOrDefault(o => o.Year == SelectedYear);
        set
        {
            if (value is not null)
            {
                SelectedYear = value.Year;
            }
        }
    }

    /// <summary>
    /// What the Group by picker offers inside a single year. Year columns are not among them:
    /// they are what "All years" means, and inside one year they would be a single column.
    /// </summary>
    public IReadOnlyList<TimeGranularity> ColumnChoices { get; } =
        Enum.GetValues<TimeGranularity>().Where(g => g != TimeGranularity.Year).ToList();

    [ObservableProperty]
    private int? _selectedYear;

    [ObservableProperty]
    private TimeGranularity _columns = TimeGranularity.Month;

    [ObservableProperty]
    private string _grandTotal = string.Empty;

    /// <summary>The Group by picker is hidden for "All years", where the columns are always years.</summary>
    [ObservableProperty]
    private bool _showColumnsPicker = true;

    // The granularity chosen for a single year, restored when the user leaves "All years".
    private TimeGranularity _columnsWithinYear = TimeGranularity.Month;

    // Set while this class itself changes the year or the grouping, so that is not read as a choice.
    private bool _settingScope;

    [ObservableProperty]
    private bool _hasRows;

    /// <summary>
    /// Words to look for in the entries' descriptions, subcategories and categories. While it holds
    /// any, every figure on the page counts only the entries that match.
    /// </summary>
    [ObservableProperty]
    private string _searchText = string.Empty;

    /// <summary>The figures on screen are a search's: the match line shows, and the labels say so.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsCharts))]
    private bool _isSearching;

    /// <summary>"23 entries match “rent” in 2026." or "Nothing matches “xyz” in 2026."</summary>
    [ObservableProperty]
    private string _matchSummary = string.Empty;

    /// <summary>How many entries the search matched in what the page covers; zero with no search.</summary>
    [ObservableProperty]
    private int _matchCount;

    /// <summary>A search found entries, which "Show them in the Ledger" then lists.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsCharts))]
    private bool _hasMatches;

    /// <summary>
    /// The charts are left out while a search matches nothing: the match line already says so, and
    /// four cards saying "nothing recorded" would say it wrongly.
    /// </summary>
    public bool ShowsCharts => !IsSearching || HasMatches;

    /// <summary>What the empty table says: nothing in this year, or nothing in the Ledger at all.</summary>
    [ObservableProperty]
    private string _emptyText = string.Empty;

    /// <summary>True while a reload is on its way.</summary>
    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private string? _errorMessage;

    private List<PivotColumn> _columnSpans = [];
    private bool _hasLoaded;

    // Each load gets a number; an older one that finishes late must not overwrite a newer one.
    private int _loadVersion;

    public AnalyticsViewModel(IAnalyticsService analytics, IValueFormatter formatter, IDateTimeProvider clock)
        : base(clock)
    {
        _analytics = analytics;
        _format = formatter;
    }

    // Valuations are not on this page.
    protected override bool Concerns(DataKind kind) => kind != DataKind.Valuations;

    // The user picks the scope and the grid follows: all years means year columns.
    partial void OnSelectedYearChanged(int? value)
    {
        OnPropertyChanged(nameof(SelectedYearOption));
        ShowColumnsPicker = value is not null;

        var wanted = value is null ? TimeGranularity.Year : _columnsWithinYear;
        if (Columns != wanted)
        {
            var before = _settingScope;
            _settingScope = true;
            try
            {
                Columns = wanted;
            }
            finally
            {
                _settingScope = before;
            }
        }

        if (!_settingScope)
        {
            _settle.Run(LoadAsync);
        }
    }

    partial void OnColumnsChanged(TimeGranularity value)
    {
        if (_settingScope)
        {
            return;
        }

        if (value != TimeGranularity.Year)
        {
            _columnsWithinYear = value;
        }

        _settle.Run(LoadAsync);
    }

    /// <summary>With no entries the page is an empty table and empty charts, and its guide would point at nothing.</summary>
    public override bool HasGuideSubject => YearOptions.Count > 1;

    partial void OnSearchTextChanged(string value)
    {
        // Only a change in what is looked for reloads: a space typed between two words does not.
        if (TextQuery.Parse(value).Equals(_shownSearch) && !IsLoading)
        {
            return;
        }

        _typing.Run(LoadAsync);
    }

    /// <summary>Empties the search box, and the page counts everything again at once.</summary>
    [RelayCommand]
    private async Task ClearSearchAsync()
    {
        if (SearchText.Length == 0)
        {
            return;
        }

        SearchText = string.Empty;
        await LoadAsync();
    }

    public override async Task LoadAsync()
    {
        ErrorMessage = null;
        var version = ++_loadVersion;
        IsLoading = true;
        try
        {
            var search = TextQuery.Parse(SearchText);

            // One read gives the years, the pivot and the totals; it used to take three.
            var overview = await _analytics.GetOverviewAsync(SelectedYear, Columns, _format.Settings.FirstDayOfWeek, search);
            if (version != _loadVersion)
            {
                return;
            }

            if (ShowYears(overview.Years))
            {
                // The year this page stood on is gone, or this is the first visit: what was
                // loaded is for the wrong year. Load again for the one now chosen.
                overview = await _analytics.GetOverviewAsync(SelectedYear, Columns, _format.Settings.FirstDayOfWeek, search);
                if (version != _loadVersion)
                {
                    return;
                }
            }

            ShowSearch(search, overview);
            ShowPivot(overview.Pivot);
            BuildCharts(overview.Pivot, overview.CategoryTotals);
            PivotReloaded?.Invoke(this, EventArgs.Empty);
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

    /// <summary>Fills the year list and settles which year is shown. True when that changed the year or the columns.</summary>
    private bool ShowYears(IReadOnlyList<int> years)
    {
        var previous = SelectedYear;

        // The first visit opens on this year, or the latest before it: a single entry mistyped
        // into 2031 must not open the page on an almost empty 2031.
        var latest = years.Where(y => y <= Today.Year).Cast<int?>().FirstOrDefault() ?? years.Cast<int?>().FirstOrDefault();

        // After that the choice is kept — "All years" included — unless the chosen year has no
        // entries any more.
        var wanted = !_hasLoaded ? latest
            : previous is null ? null
            : years.Contains(previous.Value) ? previous
            : latest;
        _hasLoaded = true;

        var columnsChanged = false;
        _settingScope = true;
        try
        {
            if (!YearOptions.Select(o => o.Year).SequenceEqual(years.Cast<int?>().Prepend(null)))
            {
                YearOptions.Clear();
                YearOptions.Add(new YearOption(null, Loc.T("All years")));
                foreach (var year in years)
                {
                    YearOptions.Add(new YearOption(year, year.ToString(CultureInfo.InvariantCulture)));
                }
            }
            else if (YearOptions[0].Label != Loc.T("All years"))
            {
                // Same years, another language.
                YearOptions[0] = new YearOption(null, Loc.T("All years"));
            }

            SelectedYear = wanted;
            OnPropertyChanged(nameof(SelectedYearOption));

            // An empty ledger opens on "All years" without the year ever changing (it starts as
            // null), so the scope is settled here too: no Group by, and year columns.
            ShowColumnsPicker = wanted is not null;
            var columns = wanted is null ? TimeGranularity.Year : _columnsWithinYear;
            columnsChanged = Columns != columns;
            Columns = columns;
        }
        finally
        {
            _settingScope = false;
        }

        EmptyText = years.Count == 0 ? Loc.T("Nothing recorded yet.") : Loc.T("Nothing recorded for this year.");
        return wanted != previous || columnsChanged;
    }

    /// <summary>What the search found, in words; and what the empty table says when it found nothing.</summary>
    private void ShowSearch(TextQuery search, AnalyticsOverview overview)
    {
        _shownSearch = search;
        IsSearching = !search.IsEmpty;
        HasMatches = IsSearching && overview.EntryCount > 0;
        MatchCount = IsSearching ? overview.EntryCount : 0;
        if (!IsSearching)
        {
            MatchSummary = string.Empty;
            return;
        }

        // Nothing recorded at all: the table says so, and a search cannot change that.
        if (overview.Years.Count == 0)
        {
            MatchSummary = Loc.F("Nothing matches {0}.", EntryFilterViewModel.DescribeText(search.Text));
            return;
        }

        var what = EntryFilterViewModel.DescribeText(search.Text);
        MatchSummary = (overview.EntryCount, SelectedYear) switch
        {
            (0, null) => Loc.F("Nothing matches {0}.", what),
            (0, { } year) => Loc.F("Nothing matches {0} in {1}.", what, year),
            (var count, null) => Loc.Plural(count, "{0} entry matches {1}.", "{0} entries match {1}.", what),
            (var count, { } year) => Loc.Plural(count, "{0} entry matches {1} in {2}.", "{0} entries match {1} in {2}.", what, year),
        };
        if (overview.EntryCount == 0)
        {
            EmptyText = MatchSummary;
        }
    }

    private void ShowPivot(PivotResult pivot)
    {
        ColumnHeaders.Clear();
        foreach (var column in pivot.Columns)
        {
            ColumnHeaders.Add(LocalizeLabel(column.Label));
        }

        ColumnTotals = pivot.ColumnTotals.Select(total => new PivotCell(total, _format, blankWhenZero: false)).ToList();
        GrandTotalCell = new PivotCell(pivot.GrandTotal, _format, blankWhenZero: false);
        GrandTotal = _format.FormatMoney(pivot.GrandTotal);
        _columnSpans = pivot.Columns.ToList();

        // Keep open what was open, so a reload (or coming back from a drill-down) doesn't
        // fold the grid shut under the user.
        var expanded = Rows.Where(r => r.IsExpanded).Select(r => r.CategoryId).ToHashSet();

        Rows.Clear();
        foreach (var row in pivot.Rows)
        {
            Rows.Add(new PivotRowViewModel(row, _format)
            {
                IsExpanded = row.Children.Count > 0 && expanded.Contains(row.CategoryId),
            });
        }

        RebuildFlatRows();
        HasRows = Rows.Count > 0;
    }

    private void BuildCharts(PivotResult pivot, IReadOnlyList<CategoryTotal> totals)
    {
        var labels = pivot.Columns.Select(c => LocalizeLabel(c.Label)).ToList();
        ScopeLabel = SelectedYear is null
            ? Loc.T("All years, per year")
            : Loc.F(
                Columns switch
                {
                    TimeGranularity.Week => "{0}, per week",
                    TimeGranularity.Quarter => "{0}, per quarter",
                    TimeGranularity.Year => "{0}, per year",
                    _ => "{0}, per month",
                },
                SelectedYear);
        YearLabel = YearOnlyLabel();

        // Every chart counts only what the search matched: its caption says so.
        if (IsSearching)
        {
            var what = EntryFilterViewModel.DescribeText(_shownSearch.Text);
            ScopeLabel = $"{ScopeLabel} · {what}";
            YearLabel = $"{YearLabel} · {what}";
        }

        // Cash flow is what the pivot's totals row already says: net per column.
        CashFlow = SignedBarChart.Build(labels, pivot.ColumnTotals, _format);

        ExpensePie = BuildPie(totals.Select(t => (t.Name, t.Color, t.Expense)));
        IncomePie = BuildPie(totals.Select(t => (t.Name, t.Color, t.Income)));

        CategoryCharts.Clear();
        foreach (var row in pivot.Rows.OrderByDescending(r => Math.Abs(r.Total)))
        {
            CategoryCharts.Add(new CategoryChartViewModel(
                row.Name,
                row.Color,
                _format.FormatMoney(row.Total),
                SignedBarChart.Build(labels, row.Values, _format, showLabels: false, ticks: 2),
                labels.FirstOrDefault() ?? string.Empty,
                labels.Count > 1 ? labels[^1] : string.Empty));
        }
    }

    /// <summary>Month names arrive from Core in English ("Jan", "May 2025"); this shows them in the current language.</summary>
    private static string LocalizeLabel(string label) =>
        string.Join(' ', label.Split(' ').Select(part => part.Length == 3 && char.IsLetter(part[0]) ? Loc.T(part) : part));

    private PieChartViewModel BuildPie(IEnumerable<(string Name, string Color, decimal Amount)> parts)
    {
        var positive = parts.Where(p => p.Amount > 0).OrderByDescending(p => p.Amount).ToList();
        var total = positive.Sum(p => p.Amount);
        if (total == 0m)
        {
            return PieChartViewModel.Empty;
        }

        // More slices than this cannot be told apart; the tail becomes one honest "Other".
        var shown = positive.Count > PieSlices + 1 ? positive.Take(PieSlices).ToList() : positive;
        if (shown.Count < positive.Count)
        {
            var rest = positive.Skip(PieSlices).ToList();
            shown.Add((Loc.F("Other ({0})", rest.Count), OtherColor, rest.Sum(p => p.Amount)));
        }

        var slices = shown
            .Select(p =>
            {
                var share = (double)(p.Amount / total);
                var amount = _format.FormatMoney(p.Amount);

                // Through the formatter: the thread's own "P0" gave "12 %" or "12%" depending on a culture.
                var percent = _format.FormatShare(share);
                return new DonutSlice(p.Name, p.Color, share, $"{p.Name}: {amount} ({percent})", amount, percent);
            })
            .ToList();

        return new PieChartViewModel(slices, _format.FormatMoney(total), true);
    }

    [RelayCommand]
    private void ToggleRow(PivotRowViewModel row)
    {
        row.IsExpanded = !row.IsExpanded;
        RebuildFlatRows();
    }

    private void RebuildFlatRows()
    {
        var flat = new List<PivotRowViewModel>();
        foreach (var row in Rows)
        {
            flat.Add(row);
            if (row.IsExpanded)
            {
                flat.AddRange(row.Children);
            }
        }

        FlatRows.ReplaceAll(flat);
    }

    /// <summary>
    /// Turns a double-clicked cell into "show me these entries": a column's cell for that column's
    /// dates, the row's total (<paramref name="columnIndex"/> null) for everything the table spans.
    /// </summary>
    public void RequestDrillDown(PivotRowViewModel row, int? columnIndex)
    {
        if (_columnSpans.Count == 0 || columnIndex is < 0 || columnIndex >= _columnSpans.Count)
        {
            return;
        }

        var (from, to, when) = columnIndex is { } index
            ? (_columnSpans[index].From, _columnSpans[index].To, LocalizeLabel(_columnSpans[index].Label))
            : (_columnSpans.Min(c => c.From), _columnSpans.Max(c => c.To), YearOnlyLabel());

        // The Ledger's heading while it shows them: "Food · March", "Car › Fuel · 2026".
        var what = row.IsChild ? $"{row.ParentName} › {row.Name}" : row.Name;

        // The year is on a single-year column's label only by implication; say it.
        if (columnIndex is not null && SelectedYear is { } year && !when.Contains(year.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal))
        {
            when = $"{when} {year}";
        }

        DrillDownRequested?.Invoke(this, new DrillDownRequest(row.CategoryId, row.SubcategoryId, $"{what} · {when}", from, to)
        {
            // The "no subcategory" line means exactly that: entries of the category with none.
            WithoutSubcategory = row.IsChild && row.SubcategoryId is null,

            // The figure counted only what the search matched; so does the Ledger, through its filter.
            Search = _shownSearch.Text,
        });
    }

    /// <summary>
    /// Every entry the search matched, over everything the page covers, listed in the Ledger:
    /// its heading names the search, its filter holds it.
    /// </summary>
    [RelayCommand]
    private void ShowMatches()
    {
        if (!HasMatches || _columnSpans.Count == 0)
        {
            return;
        }

        var label = $"{EntryFilterViewModel.DescribeText(_shownSearch.Text)} · {YearOnlyLabel()}";
        DrillDownRequested?.Invoke(this, new DrillDownRequest(null, null, label, _columnSpans.Min(c => c.From), _columnSpans.Max(c => c.To))
        {
            Search = _shownSearch.Text,
        });
    }

    private string YearOnlyLabel() => SelectedYear?.ToString(CultureInfo.InvariantCulture) ?? Loc.T("All years");
}

/// <summary>
/// One figure of the pivot, in the ways the table may write it: in full ("-€ 1.234,56"), or — when
/// the columns would not fit — as whole money ("-€ 1.235"), with the full amount in a tooltip.
/// </summary>
public sealed class PivotCell
{
    public static PivotCell Empty { get; } = new();

    private PivotCell()
    {
    }

    public PivotCell(decimal value, IValueFormatter formatter, bool blankWhenZero = true)
    {
        var blank = value == 0m && blankWhenZero;
        Full = blank ? string.Empty : formatter.FormatMoney(value);
        // Whole money, with the symbol: an amount shows its currency every time (Joshua, 2026-11-20).
        Compact = blank ? string.Empty : formatter.FormatWholeMoney(value);
        IsPositive = value > 0m;
    }

    public string Full { get; } = string.Empty;

    public string Compact { get; } = string.Empty;

    /// <summary>The full amount for a tooltip, or null for an empty cell (which then has no tooltip at all).</summary>
    public string? Exact => Full.Length == 0 ? null : Full;

    /// <summary>Money in: written in the income colour, as well as without a minus.</summary>
    public bool IsPositive { get; }

    public override string ToString() => Full;
}

public partial class PivotRowViewModel : ObservableObject
{
    public int CategoryId { get; }

    public int? SubcategoryId { get; }

    public string Name { get; }

    public string ParentName { get; }

    public string Color { get; }

    public bool IsChild { get; }

    public bool HasChildren => Children.Count > 0;

    public IReadOnlyList<PivotCell> Cells { get; }

    public PivotCell Total { get; }

    public IReadOnlyList<PivotRowViewModel> Children { get; }

    [ObservableProperty]
    private bool _isExpanded;

    public PivotRowViewModel(PivotRow row, IValueFormatter formatter)
    {
        CategoryId = row.CategoryId;
        SubcategoryId = null;
        Name = row.Name;
        ParentName = row.Name;
        Color = row.Color;
        IsChild = false;
        Cells = row.Values.Select(v => new PivotCell(v, formatter)).ToList();
        Total = new PivotCell(row.Total, formatter, blankWhenZero: false);
        Children = row.Children
            .Select(child => new PivotRowViewModel(child, row, formatter))
            .ToList();
    }

    private PivotRowViewModel(PivotSubRow child, PivotRow parent, IValueFormatter formatter)
    {
        CategoryId = parent.CategoryId;
        SubcategoryId = child.SubcategoryId;

        // The line for entries without a subcategory has no name in the data; it gets one here.
        Name = child.SubcategoryId is null ? Loc.T("(none)") : child.Name;
        ParentName = parent.Name;
        Color = parent.Color;
        IsChild = true;
        Cells = child.Values.Select(v => new PivotCell(v, formatter)).ToList();
        Total = new PivotCell(child.Total, formatter, blankWhenZero: false);
        Children = [];
    }

    // What a screen reader announces for the row.
    public override string ToString() => IsChild ? $"{ParentName} › {Name}" : Name;
}

public sealed record YearOption(int? Year, string Label)
{
    // What UI Automation and screen readers announce for the item.
    public override string ToString() => Label;
}

/// <summary>
/// Bars above and below a zero line on one scale, with a value axis in round amounts. The plot
/// reaches from the first round step below the lowest bar to the first above the highest, split
/// in proportion, so a chart that never goes negative spends no space on an empty lower half and
/// every gridline is a number a person would write ("€ 500"). Everything is a fraction of the
/// plot's height; how tall the plot is, is the view's business.
/// </summary>
public sealed record SignedBarChart(IReadOnlyList<SignedBar> Bars, bool HasData, IReadOnlyList<AxisTick> Ticks)
{
    public static SignedBarChart Empty { get; } = new([], false, []);

    /// <param name="ticks">About how many gridlines the axis should have.</param>
    public static SignedBarChart Build(
        IReadOnlyList<string> labels,
        IReadOnlyList<decimal> values,
        IValueFormatter formatter,
        bool showLabels = true,
        int ticks = 4)
    {
        if (values.Count == 0)
        {
            return Empty;
        }

        var largestUp = Math.Max(values.Max(), 0m);
        var largestDown = Math.Max(-values.Min(), 0m);
        var step = NiceStep(largestUp + largestDown, ticks);

        // The plot ends on a gridline each way; with nothing recorded it is one step up.
        var up = Math.Ceiling(largestUp / step) * step;
        var down = Math.Ceiling(largestDown / step) * step;
        if (up + down == 0m)
        {
            up = step;
        }

        var span = up + down;
        var top = (double)(up / span);
        var bottom = (double)(down / span);

        // Labels thin out so they never collide: roughly a dozen across, whatever the count.
        var every = (int)Math.Ceiling(values.Count / 12.0);

        var bars = values
            .Select((value, i) =>
            {
                var height = (double)(Math.Abs(value) / span);
                return new SignedBar(
                    showLabels && i % every == 0 ? labels[i] : string.Empty,
                    $"{labels[i]}: {formatter.FormatMoney(value)}",
                    value > 0 ? height : 0,
                    value < 0 ? height : 0,
                    top,
                    bottom);
            })
            .ToList();

        var axis = new List<AxisTick>();
        for (var value = up; value >= -down; value -= step)
        {
            axis.Add(new AxisTick(formatter.FormatWholeMoney(value), (double)((up - value) / span)));
        }

        return new SignedBarChart(bars, true, axis);
    }

    /// <summary>
    /// A round step (1, 2, 5 or 10 × 10ⁿ, and 25 × 10ⁿ from 25 up) giving about
    /// <paramref name="ticks"/> gridlines over <paramref name="span"/>. Never under 1, so the
    /// whole-money labels stay distinct, and always a whole number so they stay exact.
    /// </summary>
    public static decimal NiceStep(decimal span, int ticks)
    {
        var raw = (double)span / Math.Max(1, ticks);
        if (raw <= 1)
        {
            return 1m;
        }

        var magnitude = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        foreach (var multiple in new[] { 1, 2, 2.5, 5, 10 })
        {
            var step = multiple * magnitude;
            if (step >= raw && step == Math.Floor(step))
            {
                return (decimal)step;
            }
        }

        return (decimal)(10 * magnitude);
    }
}

/// <summary>A gridline of a bar chart's value axis: its label, and how far down the plot it sits (0 is the top).</summary>
public sealed record AxisTick(string Label, double Position);

/// <summary>
/// A single bar. <see cref="Up"/> and <see cref="Down"/> are its height above or below the zero
/// line, and <see cref="Top"/> and <see cref="Bottom"/> where that line sits — all as fractions of
/// the plot's height.
/// </summary>
public sealed record SignedBar(
    string Label,
    string ToolTip,
    double Up,
    double Down,
    double Top,
    double Bottom);

public sealed record PieChartViewModel(IReadOnlyList<DonutSlice> Slices, string Total, bool HasData)
{
    public static PieChartViewModel Empty { get; } = new([], string.Empty, false);
}

public sealed record CategoryChartViewModel(
    string Name,
    string Color,
    string Total,
    SignedBarChart Chart,
    string FirstLabel,
    string LastLabel)
{
    /// <summary>One bar sits in the middle of its chart; its label goes under it rather than at the left edge.</summary>
    public bool IsSingle => Chart.Bars.Count == 1;

    // What a screen reader says for the item; a record's own text would be its field list.
    public override string ToString() => $"{Name}: {Total}";
}
