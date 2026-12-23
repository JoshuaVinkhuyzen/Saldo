#:project ../src/Saldo.Core/Saldo.Core.csproj
#:property PublishAot=false

using Microsoft.EntityFrameworkCore;
using Saldo.Core.Analytics;
using Saldo.Core.Data;
using Saldo.Core.Enums;

// Runs the real AnalyticsService over the seeded database so the aggregations can be reviewed
// without a UI in front of them. Reads the folder the app itself would open: SALDO_DATA_DIR when
// that is set, otherwise %LOCALAPPDATA%\Saldo.

var elsewhere = Environment.GetEnvironmentVariable("SALDO_DATA_DIR");
var paths = string.IsNullOrWhiteSpace(elsewhere) ? AppPathsOptions.Default : AppPathsOptions.In(Path.GetFullPath(elsewhere));
Console.WriteLine(paths.DatabaseFilePath);
Console.WriteLine();

var options = new DbContextOptionsBuilder<SaldoDbContext>()
    .UseSqlite(paths.ConnectionString)
    .Options;

var factory = new PlainFactory(options);
var analytics = new AnalyticsService(factory);

await using (var db = factory.CreateDbContext())
{
    var dates = await db.Entries.Select(e => e.Date).ToListAsync();
    var byWeek = dates
        .GroupBy(d => System.Globalization.ISOWeek.GetYear(d.ToDateTime(TimeOnly.MinValue))
            * 100 + System.Globalization.ISOWeek.GetWeekOfYear(d.ToDateTime(TimeOnly.MinValue)))
        .Select(g => g.Count())
        .ToList();

    Console.WriteLine("ENTRIES PER WEEK");
    Console.WriteLine($"  weeks {byWeek.Count}, min {byWeek.Min()}, max {byWeek.Max()}, mean {byWeek.Average():N1}");
    Console.WriteLine($"  outside 2-10: {byWeek.Count(c => c < 2 || c > 10)}");
    Console.WriteLine($"  range {dates.Min():yyyy-MM-dd} → {dates.Max():yyyy-MM-dd}");
    Console.WriteLine($"  with a subcategory: {await db.Entries.CountAsync(e => e.SubcategoryId != null)} of {dates.Count}");
}

Console.WriteLine();
Console.WriteLine("YEARS WITH DATA: " + string.Join(", ", await analytics.GetYearsWithDataAsync()));

// Cash flow is the pivot's column totals: one read gives the grid and what the charts draw.
var years = await analytics.GetPivotAsync(null, TimeGranularity.Year);
Console.WriteLine();
Console.WriteLine("CASH FLOW BY YEAR");
for (var i = 0; i < years.Columns.Count; i++)
{
    Console.WriteLine($"  {years.Columns[i].Label}  net {years.ColumnTotals[i],12:N2}");
}

Console.WriteLine();
Console.WriteLine("INCOME AND EXPENSE BY CATEGORY (all years, biggest five)");
foreach (var total in (await analytics.GetCategoryTotalsAsync(null)).OrderByDescending(t => t.Income + t.Expense).Take(5))
{
    Console.WriteLine($"  {total.Name,-22} in {total.Income,11:N2}   out {total.Expense,11:N2}");
}

var series = await analytics.GetCumulativeAsync();
Console.WriteLine();
Console.WriteLine("CUMULATIVE (lifetime)");
Console.WriteLine($"  points {series.Points.Count}, opening {series.Opening:N2}");
Console.WriteLine($"  final  {series.Points[^1].Running:N2} on {series.Points[^1].Date:yyyy-MM-dd}");
Console.WriteLine($"  peak   {series.Points.Max(p => p.Running):N2}");
Console.WriteLine($"  trough {series.Points.Min(p => p.Running):N2}");

var cropped = await analytics.GetCumulativeAsync(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30));
Console.WriteLine($"  November only: opening {cropped.Opening:N2}, {cropped.Points.Count} points, " +
                  $"ends {cropped.Points[^1].Running:N2}  (zoomed, not restarted)");

var pivot = await analytics.GetPivotAsync(2026, TimeGranularity.Month);
Console.WriteLine();
Console.WriteLine($"PIVOT 2026 BY MONTH — {pivot.Rows.Count} rows x {pivot.Columns.Count} columns");
Console.WriteLine("  " + "category".PadRight(22) + string.Join("", pivot.Columns.Select(c => c.Label.PadLeft(11))) + "total".PadLeft(13));

foreach (var row in pivot.Rows.Take(6))
{
    Console.WriteLine("  " + row.Name.PadRight(22)
        + string.Join("", row.Values.Select(v => v.ToString("N0").PadLeft(11)))
        + row.Total.ToString("N2").PadLeft(13));
}

Console.WriteLine("  " + "… " + (pivot.Rows.Count - 6) + " more rows");
Console.WriteLine("  " + "TOTAL".PadRight(22)
    + string.Join("", pivot.ColumnTotals.Select(v => v.ToString("N0").PadLeft(11)))
    + pivot.GrandTotal.ToString("N2").PadLeft(13));

var food = pivot.Rows.FirstOrDefault(r => r.Name == "Food");
if (food is not null)
{
    Console.WriteLine();
    Console.WriteLine("  Food expanded:");
    foreach (var child in food.Children)
    {
        Console.WriteLine("    " + child.Name.PadRight(20) + child.Total.ToString("N2").PadLeft(12));
    }
    Console.WriteLine("    " + "children sum".PadRight(20) + food.Children.Sum(c => c.Total).ToString("N2").PadLeft(12)
        + "   parent " + food.Total.ToString("N2"));
}

// The drill-down the UI will perform on a double-click.
var may = pivot.Columns.Select((c, i) => (c, i)).FirstOrDefault(x => x.c.Label == "May");
if (may.c is not null && food is not null)
{
    Console.WriteLine();
    Console.WriteLine($"DRILL-DOWN (May, Food) → Ledger filter {may.c.From:yyyy-MM-dd}..{may.c.To:yyyy-MM-dd}, "
        + $"category Food, cell {food.Values[may.i]:N2}");
}

var byYear = await analytics.GetPivotAsync(2026, TimeGranularity.Year);
Console.WriteLine();
Console.WriteLine("PIVOT WITH YEAR COLUMNS (year filter deliberately ignored)");
Console.WriteLine("  columns: " + string.Join(", ", byYear.Columns.Select(c => c.Label))
    + $"   grand total {byYear.GrandTotal:N2}");

var weeks = await analytics.GetPivotAsync(2026, TimeGranularity.Week);
Console.WriteLine($"PIVOT BY WEEK: {weeks.Columns.Count} columns, first {weeks.Columns[0].Label} "
    + $"({weeks.Columns[0].From:yyyy-MM-dd}..{weeks.Columns[0].To:yyyy-MM-dd})");

file sealed class PlainFactory(DbContextOptions<SaldoDbContext> options) : IDbContextFactory<SaldoDbContext>
{
    public SaldoDbContext CreateDbContext() => new(options);
}
