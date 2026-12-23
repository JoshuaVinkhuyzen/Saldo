using System.Globalization;
using Saldo.Core.Data;
using Saldo.Core.Entities;
using Saldo.Core.Enums;
using Saldo.Core.Services;
using Microsoft.EntityFrameworkCore;

namespace Saldo.Core.Analytics;

public class AnalyticsService(IDbContextFactory<SaldoDbContext> dbContextFactory) : IAnalyticsService
{
    public async Task<AnalyticsOverview> GetOverviewAsync(
        int? year,
        TimeGranularity columns,
        DayOfWeek firstDayOfWeek = DayOfWeek.Monday,
        TextQuery? search = null,
        CancellationToken ct = default)
    {
        await Background.Hop();
        await using var context = await dbContextFactory.CreateDbContextAsync(ct);

        // The years are every year with entries, searched or not: the Year list must not change
        // under the user while they type.
        var years = await YearsAsync(context, ct);

        // A grid of years filtered to one year would have a single column, so the filter stands down.
        var pivotYear = columns == TimeGranularity.Year ? null : year;
        var entries = await LoadAsync(context, year is null || pivotYear is null ? null : year, ct);

        // A search narrows the entries before anything is counted, so every figure follows it.
        // In memory: SQLite cannot compare without accents, and the year's entries are read anyway.
        if (search is { IsEmpty: false })
        {
            entries = search.Apply(entries).ToList();
        }

        // The pivot may span every year while the totals cover one: narrow in memory, not again in SQL.
        var forPivot = pivotYear is null ? entries : entries.Where(e => e.Date.Year == pivotYear).ToList();
        var forTotals = year is null ? entries : entries.Where(e => e.Date.Year == year).ToList();

        return new AnalyticsOverview(years, BuildPivot(forPivot, pivotYear, columns, firstDayOfWeek), BuildCategoryTotals(forTotals))
        {
            EntryCount = forPivot.Count,
        };
    }

    public async Task<PivotResult> GetPivotAsync(
        int? year,
        TimeGranularity columns,
        DayOfWeek firstDayOfWeek = DayOfWeek.Monday,
        CancellationToken ct = default)
    {
        await Background.Hop();
        var effectiveYear = columns == TimeGranularity.Year ? null : year;

        await using var context = await dbContextFactory.CreateDbContextAsync(ct);
        return BuildPivot(await LoadAsync(context, effectiveYear, ct), effectiveYear, columns, firstDayOfWeek);
    }

    public async Task<IReadOnlyList<CategoryTotal>> GetCategoryTotalsAsync(int? year, CancellationToken ct = default)
    {
        await Background.Hop();
        await using var context = await dbContextFactory.CreateDbContextAsync(ct);
        return BuildCategoryTotals(await LoadAsync(context, year, ct));
    }

    public async Task<CumulativeSeries> GetCumulativeAsync(
        DateOnly? from = null,
        DateOnly? to = null,
        CancellationToken ct = default)
    {
        await Background.Hop();
        await using var context = await dbContextFactory.CreateDbContextAsync(ct);

        // Everything is loaded, not just the window: the running total has to carry the whole history
        // or the line would lie about its height.
        var entries = await context.Entries.CashFlow()
            .OrderBy(e => e.Date)
            .ThenBy(e => e.Id)
            .Select(e => new { e.Date, e.Amount, e.Type })
            .ToListAsync(ct);

        // The starting balance and the balance checks are neither income nor expense, so they are
        // not among the entries: RunningTotal sets them in on their own dates.
        var start = await StartingBalanceService.FindAsync(context.StartingBalances.AsNoTracking(), ct);
        var checks = await context.BalanceChecks.AsNoTracking()
            .Select(c => new { c.Date, c.Amount })
            .ToListAsync(ct);

        var points = RunningTotal.Points(
            entries.Select(e => (e.Date, e.Type == EntryType.Income ? e.Amount : -e.Amount)),
            start is null ? null : (start.Date, start.Amount),
            checks.Select(c => (c.Date, c.Amount)));

        return new CumulativeSeries(0m, points).Crop(from, to);
    }

    public async Task<IReadOnlyList<int>> GetYearsWithDataAsync(CancellationToken ct = default)
    {
        await Background.Hop();
        await using var context = await dbContextFactory.CreateDbContextAsync(ct);
        return await YearsAsync(context, ct);
    }

    // The database picks the distinct years out; reading every date to find a handful of years
    // grew with the ledger.
    private static async Task<IReadOnlyList<int>> YearsAsync(SaldoDbContext context, CancellationToken ct) =>
        await context.Entries.CashFlow()
            .Select(e => e.Date.Year)
            .Distinct()
            .OrderByDescending(y => y)
            .ToListAsync(ct);

    private static async Task<List<Entry>> LoadAsync(SaldoDbContext context, int? year, CancellationToken ct)
    {
        // Untracked, but with identity resolution so a category's entries share one Category.
        var query = context.Entries.CashFlow()
            .AsNoTrackingWithIdentityResolution()
            .Include(e => e.Category)
            .Include(e => e.Subcategory)
            .AsQueryable();

        if (year is not null)
        {
            var start = new DateOnly(year.Value, 1, 1);
            var end = new DateOnly(year.Value, 12, 31);
            query = query.Where(e => e.Date >= start && e.Date <= end);
        }

        return await query.OrderBy(e => e.Date).ToListAsync(ct);
    }

    private static IReadOnlyList<CategoryTotal> BuildCategoryTotals(IEnumerable<Entry> entries) =>
        entries
            .GroupBy(e => e.CategoryId)
            .Select(g => new CategoryTotal(
                g.Key,
                g.First().Category!.Name,
                g.First().Category!.Color,
                g.Where(e => e.Type == EntryType.Income).Sum(e => e.Amount),
                g.Where(e => e.Type == EntryType.Expense).Sum(e => e.Amount)))
            .OrderBy(t => t.Name, CategoryService.NameOrder)
            .ToList();

    private static PivotResult BuildPivot(IReadOnlyCollection<Entry> entries, int? year, TimeGranularity granularity, DayOfWeek firstDayOfWeek)
    {
        if (entries.Count == 0)
        {
            return PivotResult.Empty;
        }

        var buckets = BuildBuckets(entries, year, granularity, firstDayOfWeek);
        var index = new Dictionary<BucketKey, int>(buckets.Count);
        for (var i = 0; i < buckets.Count; i++)
        {
            index[buckets[i].Key] = i;
        }

        var columns = buckets.Select(b => new PivotColumn(b.Label, b.From, b.To)).ToList();
        var columnTotals = new decimal[columns.Count];
        var rows = new List<PivotRow>();

        foreach (var categoryGroup in entries
                     .GroupBy(e => e.CategoryId)
                     .OrderBy(g => g.First().Category!.Name, CategoryService.NameOrder))
        {
            var category = categoryGroup.First().Category!;
            var values = new decimal[columns.Count];
            var children = new Dictionary<int, (string Name, decimal[] Values)>();
            decimal[]? loose = null;

            foreach (var entry in categoryGroup)
            {
                var slot = index[KeyFor(entry.Date, granularity, firstDayOfWeek)];
                var signed = entry.SignedAmount;
                values[slot] += signed;
                columnTotals[slot] += signed;

                if (entry.SubcategoryId is { } subcategoryId)
                {
                    if (!children.TryGetValue(subcategoryId, out var child))
                    {
                        child = (entry.Subcategory!.Name, new decimal[columns.Count]);
                        children[subcategoryId] = child;
                    }

                    child.Values[slot] += signed;
                }
                else
                {
                    (loose ??= new decimal[columns.Count])[slot] += signed;
                }
            }

            rows.Add(new PivotRow(category.Id, category.Name, category.Color, values, values.Sum(), BuildChildren(children, loose)));
        }

        return new PivotResult(columns, rows, columnTotals, columnTotals.Sum());
    }

    private static List<PivotSubRow> BuildChildren(Dictionary<int, (string Name, decimal[] Values)> children, decimal[]? loose)
    {
        // No subcategories in play means no child rows worth drawing.
        if (children.Count == 0)
        {
            return [];
        }

        var rows = children
            .OrderBy(c => c.Value.Name, CategoryService.NameOrder)
            .Select(c => new PivotSubRow(c.Key, c.Value.Name, c.Value.Values, c.Value.Values.Sum()))
            .ToList();

        // Entries left without a subcategory still have to add up to the parent row.
        if (loose is not null)
        {
            rows.Add(new PivotSubRow(null, string.Empty, loose, loose.Sum()));
        }

        return rows;
    }

    /// <summary>A column's identity: its year (for weeks, the year the week counts in; see <see cref="Weeks"/>) and its quarter, month or week within it.</summary>
    private readonly record struct BucketKey(int Year, int Part);

    private static List<(BucketKey Key, string Label, DateOnly From, DateOnly To)> BuildBuckets(
        IReadOnlyCollection<Entry> entries,
        int? year,
        TimeGranularity granularity,
        DayOfWeek firstDayOfWeek)
    {
        var keys = new HashSet<BucketKey>();
        foreach (var entry in entries)
        {
            keys.Add(KeyFor(entry.Date, granularity, firstDayOfWeek));
        }

        // "Jan" is only unambiguous inside one year; across years the label carries it.
        var spansYears = year is null && keys.Select(k => k.Year).Distinct().Count() > 1;

        // Only buckets that contain something are drawn; empty months between entries would be noise.
        return keys
            .Select(key =>
            {
                var (from, to) = SpanFor(key, granularity, firstDayOfWeek);

                // The year is the calendar year, also for weeks: the weeks at either end can reach
                // into the neighbouring year, and a column must span exactly what it counted.
                if (year is { } y)
                {
                    from = from.Year < y ? new DateOnly(y, 1, 1) : from;
                    to = to.Year > y ? new DateOnly(y, 12, 31) : to;
                }

                // Such an end week belongs to the other year's numbering ("2027 W01" at the end of
                // 2026): say so on that column alone, rather than putting the year on all of them.
                var withYear = spansYears || (year is not null && key.Year != year);
                return (Key: key, Label: LabelFor(key, granularity, withYear), From: from, To: to);
            })
            .OrderBy(bucket => bucket.From)
            .ToList();
    }

    private static BucketKey KeyFor(DateOnly date, TimeGranularity granularity, DayOfWeek firstDayOfWeek)
    {
        switch (granularity)
        {
            case TimeGranularity.Year:
                return new BucketKey(date.Year, 0);
            case TimeGranularity.Quarter:
                return new BucketKey(date.Year, (date.Month - 1) / 3 + 1);
            case TimeGranularity.Month:
                return new BucketKey(date.Year, date.Month);
            case TimeGranularity.Week:
                var (weekYear, week) = Weeks.Number(date, firstDayOfWeek);
                return new BucketKey(weekYear, week);
            default:
                throw new ArgumentOutOfRangeException(nameof(granularity), granularity, null);
        }
    }

    private static (DateOnly From, DateOnly To) SpanFor(BucketKey key, TimeGranularity granularity, DayOfWeek firstDayOfWeek)
    {
        switch (granularity)
        {
            case TimeGranularity.Year:
                return (new DateOnly(key.Year, 1, 1), new DateOnly(key.Year, 12, 31));

            case TimeGranularity.Quarter:
            {
                var from = new DateOnly(key.Year, (key.Part - 1) * 3 + 1, 1);
                return (from, from.AddMonths(3).AddDays(-1));
            }

            case TimeGranularity.Month:
            {
                var from = new DateOnly(key.Year, key.Part, 1);
                return (from, from.AddMonths(1).AddDays(-1));
            }

            case TimeGranularity.Week:
                return Weeks.Span(key.Year, key.Part, firstDayOfWeek);

            default:
                throw new ArgumentOutOfRangeException(nameof(granularity), granularity, null);
        }
    }

    /// <summary>English labels ("Jan", "Q2", "W07", "2025"); the UI translates the month names.</summary>
    private static string LabelFor(BucketKey key, TimeGranularity granularity, bool withYear)
    {
        var year = key.Year.ToString("D4", CultureInfo.InvariantCulture);
        var part = granularity switch
        {
            TimeGranularity.Year => year,
            TimeGranularity.Quarter => $"Q{key.Part}",
            TimeGranularity.Month => CultureInfo.InvariantCulture.DateTimeFormat.GetAbbreviatedMonthName(key.Part),
            TimeGranularity.Week => $"W{key.Part:D2}",
            _ => year,
        };

        if (granularity == TimeGranularity.Year || !withYear)
        {
            return part;
        }

        // "Jan 2025" reads as a date; "2025 Q1" and "2025 W07" as a year's part.
        return granularity == TimeGranularity.Month ? $"{part} {year}" : $"{year} {part}";
    }
}
