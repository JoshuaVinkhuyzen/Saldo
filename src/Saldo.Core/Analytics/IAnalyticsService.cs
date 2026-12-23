namespace Saldo.Core.Analytics;

/// <summary>
/// The figures behind the Analytics page and the Ledger's running total. All of them are cash
/// flow: opening balances are left out (see <see cref="Data.EntryQueries.CashFlow(System.Linq.IQueryable{Entities.Entry})"/>).
/// </summary>
public interface IAnalyticsService
{
    /// <summary>
    /// The years with entries, the pivot and the per-category totals for one choice of year and
    /// grouping — what the Analytics page needs, from a single read of the entries. Weeks start on
    /// <paramref name="firstDayOfWeek"/> and are numbered as <see cref="Weeks"/> says. A
    /// <paramref name="search"/> counts only the entries it matches (<see cref="TextQuery.Matches(Entities.Entry)"/>)
    /// in the pivot and the totals; the years stay every year with entries.
    /// </summary>
    Task<AnalyticsOverview> GetOverviewAsync(
        int? year,
        TimeGranularity columns,
        DayOfWeek firstDayOfWeek = DayOfWeek.Monday,
        TextQuery? search = null,
        CancellationToken ct = default);

    /// <summary>
    /// Categories down the side, time across the top, signed cash flow in the cells — the pivot that
    /// replaces the spreadsheet. When <paramref name="columns"/> is
    /// <see cref="TimeGranularity.Year"/> the <paramref name="year"/> filter is ignored, because a
    /// single-year grid of years would have one column. A year is the calendar year whatever the
    /// grouping: with weeks, the weeks at either end are cut at 1 January and 31 December. Weeks
    /// start on <paramref name="firstDayOfWeek"/> and are numbered as <see cref="Weeks"/> says.
    /// </summary>
    Task<PivotResult> GetPivotAsync(
        int? year,
        TimeGranularity columns,
        DayOfWeek firstDayOfWeek = DayOfWeek.Monday,
        CancellationToken ct = default);

    /// <summary>
    /// Income and expense per category for one year, or for everything when
    /// <paramref name="year"/> is null — what the pie charts divide up. Kept apart rather than
    /// netted, because a category can hold both directions.
    /// </summary>
    Task<IReadOnlyList<CategoryTotal>> GetCategoryTotalsAsync(int? year, CancellationToken ct = default);

    /// <summary>
    /// The running total, optionally cropped to a window. The one figure here that is more than
    /// cash flow: the ledger's starting balance (<see cref="Entities.StartingBalance"/>) joins it on
    /// its date, and from each balance check (<see cref="Entities.BalanceCheck"/>) on it follows the
    /// check (<see cref="RunningTotal"/>). Cropping never restarts the total: the
    /// result's opening balance carries everything before <paramref name="from"/>.
    /// </summary>
    Task<CumulativeSeries> GetCumulativeAsync(DateOnly? from = null, DateOnly? to = null, CancellationToken ct = default);

    /// <summary>Years that actually have entries, newest first — the year filter's options.</summary>
    Task<IReadOnlyList<int>> GetYearsWithDataAsync(CancellationToken ct = default);
}
