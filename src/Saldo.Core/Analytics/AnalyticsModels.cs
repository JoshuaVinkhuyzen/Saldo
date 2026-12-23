namespace Saldo.Core.Analytics;

/// <summary>
/// One column of the pivot. Carries its own date span so a double-clicked cell can be turned
/// straight into a Ledger filter without the UI recomputing what "May" meant. The span is exactly
/// what the column counted: a week cut by the turn of the year covers only its days inside it.
/// </summary>
public sealed record PivotColumn(string Label, DateOnly From, DateOnly To);

/// <summary>
/// A subcategory line under a category. <see cref="SubcategoryId"/> is null, and
/// <see cref="Name"/> empty, for the category's own entries that carry no subcategory — the UI
/// words that line itself.
/// </summary>
public sealed record PivotSubRow(
    int? SubcategoryId,
    string Name,
    IReadOnlyList<decimal> Values,
    decimal Total);

public sealed record PivotRow(
    int CategoryId,
    string Name,
    string Color,
    IReadOnlyList<decimal> Values,
    decimal Total,
    IReadOnlyList<PivotSubRow> Children);

/// <summary>
/// Values are signed cash flow: income positive, expense negative, matching the spreadsheet this
/// replaces. Categories hold both directions, so a row total can be either sign.
/// </summary>
public sealed record PivotResult(
    IReadOnlyList<PivotColumn> Columns,
    IReadOnlyList<PivotRow> Rows,
    IReadOnlyList<decimal> ColumnTotals,
    decimal GrandTotal)
{
    public static PivotResult Empty { get; } = new([], [], [], 0m);
}

/// <summary>A category's income and expense over a span, both positive.</summary>
public sealed record CategoryTotal(int CategoryId, string Name, string Color, decimal Income, decimal Expense);

/// <summary>Everything the Analytics page shows for one choice of year and grouping, from one read of the entries.</summary>
public sealed record AnalyticsOverview(
    IReadOnlyList<int> Years,
    PivotResult Pivot,
    IReadOnlyList<CategoryTotal> CategoryTotals)
{
    /// <summary>How many entries the pivot counts: those a search matched, when there is one.</summary>
    public int EntryCount { get; init; }
}

/// <summary>One day's closing running total. <see cref="Check"/> is set on a day with a balance check: the line follows it from there.</summary>
public sealed record CumulativePoint(DateOnly Date, decimal Running)
{
    /// <summary>The balance check that day, and what Saldo had counted before it; null on any other day.</summary>
    public CheckMark? Check { get; init; }
}

/// <summary>
/// A balance check on the running total: what Saldo had counted for its day (the latest earlier
/// check or the starting balance, plus the entries since, that day's included) and what the check
/// says. <see cref="Difference"/> is how far the line moved: usually an entry that was forgotten.
/// </summary>
public sealed record CheckMark(decimal Counted, decimal Amount)
{
    public decimal Difference => Amount - Counted;
}

/// <summary>
/// The running total never restarts: <see cref="Opening"/> is the balance carried into the window,
/// and every point already includes it. Narrowing the range zooms into one lifetime curve rather
/// than drawing a fresh one from zero.
/// </summary>
public sealed record CumulativeSeries(decimal Opening, IReadOnlyList<CumulativePoint> Points)
{
    public static CumulativeSeries Empty { get; } = new(0m, []);

    /// <summary>The balance at the end of the window: its last point, or what was carried in when nothing happened in it.</summary>
    public decimal Closing => Points.Count > 0 ? Points[^1].Running : Opening;

    /// <summary>
    /// This series cut to a window, the balance before it carried in as <see cref="Opening"/>.
    /// Lets one read of the whole history serve every period the Ledger shows.
    /// </summary>
    public CumulativeSeries Crop(DateOnly? from, DateOnly? to)
    {
        if (from is null && to is null)
        {
            return this;
        }

        var opening = Opening;
        var points = new List<CumulativePoint>();
        foreach (var point in Points)
        {
            if (from is not null && point.Date < from)
            {
                opening = point.Running;
                continue;
            }

            if (to is not null && point.Date > to)
            {
                break;
            }

            points.Add(point);
        }

        return new CumulativeSeries(opening, points);
    }
}
