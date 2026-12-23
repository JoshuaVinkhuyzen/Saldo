using Saldo.Core.Data;
using Saldo.Core.Dtos;
using Saldo.Core.Entities;
using Saldo.Core.Enums;
using Microsoft.EntityFrameworkCore;

namespace Saldo.Core.Services;

/// <summary>
/// Portfolios are the built-in Investment and Pension categories. Each is made of holdings — its
/// subcategories (brokers, funds, schemes) plus its money in no subcategory — valued separately.
/// </summary>
/// <remarks>
/// The rules, in one place:
/// <list type="bullet">
/// <item><b>Paid in</b> is what went in less what came out (expense entries less income entries).
/// An opening balance counts as paid in.</item>
/// <item><b>A holding is worth</b> its latest valuation plus what was paid in since — new money
/// is counted at what was paid until a valuation says otherwise. A holding never valued is worth
/// what was paid in: its growth is unknown, which is not the same as a total loss.</item>
/// <item><b>Everything is as of today.</b> An entry or valuation dated in the future is listed
/// but is not part of "now".</item>
/// <item><b>The growth rate</b> is money-weighted and runs to the newest valuation of any
/// holding: a holding's first valuation is money arriving that day, and later entries are
/// contributions or withdrawals. A holding never valued is left out of it.</item>
/// </list>
/// </remarks>
public class InvestmentService(
    IDbContextFactory<SaldoDbContext> dbContextFactory,
    IDateTimeProvider clock) : IInvestmentService
{
    /// <summary>An average month in days (365.25 ÷ 12).</summary>
    private const decimal DaysPerMonth = 30.4375m;

    public async Task<ValuationSaved> AddValuationAsync(
        int categoryId,
        int? subcategoryId,
        DateOnly date,
        decimal value,
        string? notes = null,
        bool bookOpeningBalance = false,
        decimal? originalValue = null,
        string? originalCurrency = null,
        CancellationToken ct = default)
    {
        await Background.Hop();
        value = Money.Checked(value, allowZero: true);
        CheckDate(date);

        await using var context = await dbContextFactory.CreateDbContextAsync(ct);
        await CheckHoldingAsync(context, categoryId, subcategoryId, ct);

        var existing = await context.PortfolioValuations.FirstOrDefaultAsync(
            v => v.CategoryId == categoryId && v.SubcategoryId == subcategoryId && v.Date == date, ct);
        var (previousValue, previousNotes) = (existing?.Value, existing?.Notes);
        var (previousOriginal, previousCurrency) = (existing?.OriginalAmount, existing?.OriginalCurrency);
        var row = existing;
        if (row is null)
        {
            row = new PortfolioValuation
            {
                CategoryId = categoryId,
                SubcategoryId = subcategoryId,
                Date = date,
                Value = value,
                Notes = CleanNotes(notes),
                CreatedUtc = clock.UtcNow,
            };
            context.PortfolioValuations.Add(row);
        }
        else
        {
            row.Value = value;
            row.Notes = CleanNotes(notes);
        }

        row.SetOriginal(originalValue, originalCurrency, allowZero: true);

        Entry? opening = null;
        if (bookOpeningBalance && value > 0m
            && !await context.Entries.AnyAsync(e => e.CategoryId == categoryId && e.SubcategoryId == subcategoryId, ct))
        {
            var now = clock.UtcNow;
            opening = new Entry
            {
                Date = date,
                Amount = value,
                Type = EntryType.Expense,
                CategoryId = categoryId,
                SubcategoryId = subcategoryId,

                // Marked, not described: the UI words it in its own language.
                IsOpeningBalance = true,
                CreatedUtc = now,
                ModifiedUtc = now,
            };
            opening.SetOriginal(originalValue, originalCurrency);
            context.Entries.Add(opening);
        }

        await context.SaveChangesAsync(ct);
        return new ValuationSaved(row.Id, existing is not null, previousValue, previousNotes, opening?.Id, previousOriginal, previousCurrency);
    }

    public async Task UndoValuationSaveAsync(ValuationSaved saved, CancellationToken ct = default)
    {
        await Background.Hop();
        await using var context = await dbContextFactory.CreateDbContextAsync(ct);
        var row = await context.PortfolioValuations.FirstOrDefaultAsync(v => v.Id == saved.ValuationId, ct);
        if (row is not null)
        {
            if (saved.ReplacedExisting)
            {
                row.Value = saved.PreviousValue!.Value;
                row.Notes = saved.PreviousNotes;
                row.OriginalAmount = saved.PreviousOriginalAmount;
                row.OriginalCurrency = saved.PreviousOriginalCurrency;
            }
            else
            {
                context.PortfolioValuations.Remove(row);
            }
        }

        // The opening balance goes the way entries go: soft-deleted.
        if (saved.OpeningEntryId is { } entryId
            && await context.Entries.FirstOrDefaultAsync(e => e.Id == entryId, ct) is { } entry)
        {
            var now = clock.UtcNow;
            entry.IsDeleted = true;
            entry.DeletedUtc = now;
            entry.ModifiedUtc = now;
        }

        await context.SaveChangesAsync(ct);
    }

    public async Task<PortfolioValuation> DeleteValuationAsync(int valuationId, CancellationToken ct = default)
    {
        await Background.Hop();
        await using var context = await dbContextFactory.CreateDbContextAsync(ct);
        var row = await context.PortfolioValuations.FirstOrDefaultAsync(v => v.Id == valuationId, ct)
            ?? throw new UserErrorException("That valuation no longer exists.");
        context.PortfolioValuations.Remove(row);
        await context.SaveChangesAsync(ct);
        return row;
    }

    public async Task<bool> HoldingHasEntriesAsync(int categoryId, int? subcategoryId, CancellationToken ct = default)
    {
        await Background.Hop();
        await using var context = await dbContextFactory.CreateDbContextAsync(ct);
        return await context.Entries.AnyAsync(e => e.CategoryId == categoryId && e.SubcategoryId == subcategoryId, ct);
    }

    public async Task UpdateValuationAsync(int valuationId, int categoryId, int? subcategoryId, DateOnly date, decimal value, string? notes = null, decimal? originalValue = null, string? originalCurrency = null, CancellationToken ct = default)
    {
        await Background.Hop();
        value = Money.Checked(value, allowZero: true);
        CheckDate(date);

        await using var context = await dbContextFactory.CreateDbContextAsync(ct);
        var valuation = await context.PortfolioValuations.FirstOrDefaultAsync(v => v.Id == valuationId, ct)
            ?? throw new UserErrorException("That valuation no longer exists.");

        await CheckHoldingAsync(context, categoryId, subcategoryId, ct);

        if (await context.PortfolioValuations.AnyAsync(
                v => v.Id != valuationId && v.CategoryId == categoryId && v.SubcategoryId == subcategoryId && v.Date == date, ct))
        {
            throw new UserErrorException("That holding already has a valuation on that date.");
        }

        valuation.CategoryId = categoryId;
        valuation.SubcategoryId = subcategoryId;
        valuation.Date = date;
        valuation.Value = value;
        valuation.Notes = CleanNotes(notes);
        valuation.SetOriginal(originalValue, originalCurrency, allowZero: true);
        await context.SaveChangesAsync(ct);
    }

    internal static void CheckDate(DateOnly date)
    {
        if (date.Year is < EntryService.EarliestYear or > EntryService.LatestYear)
        {
            throw new UserErrorException("Choose a date between {0} and {1}.", EntryService.EarliestYear, EntryService.LatestYear);
        }
    }

    internal static string? CleanNotes(string? notes)
    {
        var trimmed = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
        if (trimmed is { Length: > Entry.MaxDescriptionLength })
        {
            throw new UserErrorException("Keep the note to {0} characters or fewer.", Entry.MaxDescriptionLength);
        }

        return trimmed;
    }

    private static async Task CheckHoldingAsync(SaldoDbContext context, int categoryId, int? subcategoryId, CancellationToken ct)
    {
        var category = await context.Categories.AsNoTracking().FirstOrDefaultAsync(t => t.Id == categoryId, ct);
        if (category is null || !category.PortfolioCategory.IsPortfolio())
        {
            throw new UserErrorException("Only Investment and Pension holdings can be valued.");
        }

        if (subcategoryId is not null
            && !await context.Subcategories.AnyAsync(s => s.Id == subcategoryId && s.CategoryId == categoryId, ct))
        {
            throw new UserErrorException("That holding does not belong to this portfolio.");
        }
    }

    public async Task<List<PortfolioValuation>> GetAllValuationsAsync(int? categoryId, CancellationToken ct = default)
    {
        await Background.Hop();
        await using var context = await dbContextFactory.CreateDbContextAsync(ct);
        return await context.PortfolioValuations
            .AsNoTrackingWithIdentityResolution()
            .Include(v => v.Category)
            .Include(v => v.Subcategory)
            .Where(v => categoryId == null
                ? v.Category!.PortfolioCategory == PortfolioCategory.Investment || v.Category!.PortfolioCategory == PortfolioCategory.Pension
                : v.CategoryId == categoryId)
            .OrderBy(v => v.Date)
            .ThenBy(v => v.Id)
            .ToListAsync(ct);
    }

    public async Task<PortfolioOverview> GetPortfolioOverviewAsync(int? categoryId, CancellationToken ct = default)
    {
        await Background.Hop();
        var today = clock.Today;
        await using var context = await dbContextFactory.CreateDbContextAsync(ct);

        var categories = await context.Categories.AsNoTracking()
            .Where(c => (c.PortfolioCategory == PortfolioCategory.Investment || c.PortfolioCategory == PortfolioCategory.Pension)
                && (categoryId == null || c.Id == categoryId))
            .OrderBy(c => c.PortfolioCategory)
            .ThenBy(c => c.Id)
            .ToListAsync(ct);
        var ids = categories.Select(c => c.Id).ToList();

        var subcategories = (await context.Subcategories.AsNoTracking()
                .Where(s => ids.Contains(s.CategoryId))
                .ToListAsync(ct))
            .OrderBy(s => s.Name, CategoryService.NameOrder)
            .ToList();

        // "Now" is today: what is dated later has not happened yet.
        // The sign is worked out here, not in SQL: SQLite keeps decimals as text.
        var entries = (await context.Entries.AsNoTracking()
                .Where(e => ids.Contains(e.CategoryId) && e.Date <= today)
                .OrderBy(e => e.Date)
                .ThenBy(e => e.Id)
                .Select(e => new { e.CategoryId, e.SubcategoryId, e.Date, e.Amount, e.Type, e.IsOpeningBalance })
                .ToListAsync(ct))
            .Select(e => new Flow(e.CategoryId, e.SubcategoryId, e.Date, e.Type == EntryType.Expense ? e.Amount : -e.Amount, e.IsOpeningBalance))
            .ToList();
        var valuations = await context.PortfolioValuations.AsNoTracking()
            .Where(v => ids.Contains(v.CategoryId) && v.Date <= today)
            .OrderBy(v => v.Date)
            .Select(v => new Snapshot(v.CategoryId, v.SubcategoryId, v.Date, v.Value))
            .ToListAsync(ct);

        var entriesByHolding = entries.ToLookup(e => (e.CategoryId, e.SubcategoryId));
        var valuationsByHolding = valuations.ToLookup(v => (v.CategoryId, v.SubcategoryId));

        // Every subcategory is a holding, shown even before it has any data (an archived one only
        // while it still has some); the category's loose money is one too, once something is
        // booked or valued there.
        var holdings = new List<Holding>();
        foreach (var category in categories)
        {
            foreach (var sub in subcategories.Where(s => s.CategoryId == category.Id))
            {
                var key = (category.Id, (int?)sub.Id);
                if (!sub.IsArchived || entriesByHolding.Contains(key) || valuationsByHolding.Contains(key))
                {
                    holdings.Add(new Holding(category, sub, [.. entriesByHolding[key]], [.. valuationsByHolding[key]]));
                }
            }

            var loose = (category.Id, (int?)null);
            if (entriesByHolding.Contains(loose) || valuationsByHolding.Contains(loose))
            {
                holdings.Add(new Holding(category, null, [.. entriesByHolding[loose]], [.. valuationsByHolding[loose]]));
            }
        }

        var summaries = holdings.Select(h => h.Summarise()).ToList();
        DateOnly? firstDate = valuations.Count == 0 ? null : valuations[0].Date;
        DateOnly? latestDate = valuations.Count == 0 ? null : valuations[^1].Date;

        var (history, valuedWorth) = BuildHistory(holdings, valuations, today);

        var paidIn = summaries.Sum(h => h.PaidIn);
        var takenOut = summaries.Sum(h => h.TakenOut);
        decimal? currentValue = valuations.Count == 0 ? null : summaries.Sum(h => h.Worth);
        var atCost = valuations.Count == 0
            ? 0m
            : summaries.Sum(h => h.IsValued ? Math.Max(h.PaidInSinceValuation, 0m) : h.Worth);

        // The growth rate: money in is each valued holding's first valuation and every flow after
        // it; money out at the end is what those holdings were worth on the newest valuation date.
        var rateFlows = new List<(DateOnly Date, decimal Amount)>();
        var valuedHoldings = new List<(DateOnly First, decimal FirstValue, List<(DateOnly Date, decimal Amount)> Flows)>();
        foreach (var holding in holdings.Where(h => h.Valuations.Count > 0))
        {
            var first = holding.Valuations[0];
            var later = holding.Flows
                .Where(f => f.Date > first.Date && f.Date <= latestDate)
                .Select(f => (f.Date, f.Amount))
                .ToList();
            rateFlows.Add((first.Date, first.Value));
            rateFlows.AddRange(later);
            valuedHoldings.Add((first.Date, first.Value, later));
        }

        decimal? worthAtLatest = latestDate is { } latest && valuedWorth.Count > 0
            ? valuedWorth.Last(p => p.Date <= latest).Value
            : null;
        var (status, rate) = Rate(rateFlows, firstDate, latestDate, worthAtLatest);

        var (monthly, months) = AverageContribution(entries, today);

        return new PortfolioOverview(
            today, summaries, history, paidIn, takenOut, currentValue, atCost, latestDate, firstDate, status, rate, monthly, months)
        {
            YearlyVolatility = Volatility(valuedWorth, valuedHoldings),
        };
    }

    private sealed record Flow(int CategoryId, int? SubcategoryId, DateOnly Date, decimal Amount, bool IsOpeningBalance);

    private sealed record Snapshot(int CategoryId, int? SubcategoryId, DateOnly Date, decimal Value);

    /// <summary>One holding's entries and valuations, oldest first, and a cursor for walking them forward in time.</summary>
    private sealed class Holding(Category category, Subcategory? subcategory, List<Flow> flows, List<Snapshot> valuations)
    {
        private int _flowIndex;
        private int _valuationIndex;
        private int _insideIndex;
        private decimal _paidIn;
        private decimal _paidInAtValuation;
        private Snapshot? _current;

        public List<Flow> Flows { get; } = flows;

        public List<Snapshot> Valuations { get; } = valuations;

        public HoldingSummary Summarise()
        {
            var net = Flows.Sum(f => f.Amount);
            var takenOut = -Flows.Where(f => f.Amount < 0m).Sum(f => f.Amount);
            var latest = Valuations.Count == 0 ? null : Valuations[^1];

            // What a valuation is taken on a day already includes that day's entries.
            var since = latest is null ? 0m : Flows.Where(f => f.Date > latest.Date).Sum(f => f.Amount);

            return new HoldingSummary(
                category.Id, category.Name, subcategory?.Id, subcategory?.Name, net, takenOut, latest?.Value, latest?.Date, since);
        }

        /// <summary>
        /// Moves the cursor to <paramref name="date"/> (dates must only go forward) and says what
        /// the holding had been paid by then and what it was worth: its latest valuation so far
        /// plus what was paid in since, or — not valued yet — what was paid in.
        /// </summary>
        public (decimal PaidIn, decimal Worth, bool IsValued) At(DateOnly date)
        {
            while (_flowIndex < Flows.Count && Flows[_flowIndex].Date <= date)
            {
                _paidIn += Flows[_flowIndex++].Amount;
            }

            while (_valuationIndex < Valuations.Count && Valuations[_valuationIndex].Date <= date)
            {
                _current = Valuations[_valuationIndex++];
                while (_insideIndex < Flows.Count && Flows[_insideIndex].Date <= _current.Date)
                {
                    _paidInAtValuation += Flows[_insideIndex++].Amount;
                }
            }

            var worth = _current is null ? _paidIn : _current.Value + (_paidIn - _paidInAtValuation);
            return (_paidIn, Math.Max(worth, 0m), _current is not null);
        }
    }

    /// <summary>
    /// Paid in against worth at every valuation date, and today. Returned twice over: the chart's
    /// history, where a holding not valued yet counts at what was paid in, and the worth of the
    /// valued holdings alone, which is what growth is measured on.
    /// </summary>
    private static (List<PortfolioPoint> History, List<PortfolioPoint> ValuedWorth) BuildHistory(
        List<Holding> holdings,
        List<Snapshot> valuations,
        DateOnly today)
    {
        var history = new List<PortfolioPoint>();
        var valuedWorth = new List<PortfolioPoint>();
        if (valuations.Count == 0)
        {
            return (history, valuedWorth);
        }

        var dates = valuations.Select(v => v.Date).Distinct().ToList();
        var lastValuation = dates[^1];
        if (today > lastValuation)
        {
            dates.Add(today);
        }

        foreach (var date in dates)
        {
            decimal paidIn = 0m, worth = 0m, valued = 0m;
            foreach (var holding in holdings)
            {
                var at = holding.At(date);
                paidIn += at.PaidIn;
                worth += at.Worth;
                if (at.IsValued)
                {
                    valued += at.Worth;
                }
            }

            history.Add(new PortfolioPoint(date, paidIn, worth));
            if (date <= lastValuation)
            {
                valuedWorth.Add(new PortfolioPoint(date, paidIn, valued));
            }
        }

        return (history, valuedWorth);
    }

    /// <summary>
    /// What has been paid in per month lately: the last twelve months, net of withdrawals. An
    /// opening balance is left out — it is money that was already there, not a monthly habit —
    /// and a ledger that does not go back a year is divided by the months it does cover (at least
    /// one), not by twelve.
    /// </summary>
    private static (decimal Monthly, decimal Months) AverageContribution(List<Flow> flows, DateOnly today)
    {
        var regular = flows.Where(f => !f.IsOpeningBalance).ToList();
        if (regular.Count == 0)
        {
            return (0m, 12m);
        }

        var yearAgo = today.AddMonths(-12);
        var first = regular[0].Date;
        var months = first > yearAgo.AddDays(1)
            ? Math.Clamp((today.DayNumber - first.DayNumber + 1) / DaysPerMonth, 1m, 12m)
            : 12m;

        var recent = regular.Where(f => f.Date > yearAgo).Sum(f => f.Amount);
        return (Math.Max(Money.Round(recent / months), 0m), months);
    }

    /// <summary>
    /// The yearly standard deviation of returns, from each step between valuation dates: the
    /// step's growth is the new worth, less what arrived in between (contributions, and holdings
    /// valued for the first time), over the old worth. Steps are uneven in length, so log
    /// returns are measured against a constant drift and scaled per year. Needs six steps.
    /// </summary>
    public static double? Volatility(
        IReadOnlyList<PortfolioPoint> history,
        IReadOnlyList<(DateOnly First, decimal FirstValue, List<(DateOnly Date, decimal Amount)> Flows)> holdings)
    {
        var steps = new List<(double LogReturn, double Years)>();
        for (var i = 1; i < history.Count; i++)
        {
            var (from, to) = (history[i - 1], history[i]);
            if (from.Value <= 0m)
            {
                continue;
            }

            var arrived = holdings.Sum(h =>
                (h.First > from.Date && h.First <= to.Date ? h.FirstValue : 0m)
                + h.Flows.Where(f => f.Date > from.Date && f.Date <= to.Date).Sum(f => f.Amount));
            var growth = (double)((to.Value - arrived) / from.Value);
            var years = (to.Date.DayNumber - from.Date.DayNumber) / 365.25;
            if (growth > 0 && years > 0)
            {
                steps.Add((Math.Log(growth), years));
            }
        }

        if (steps.Count < 6)
        {
            return null;
        }

        var drift = steps.Sum(s => s.LogReturn) / steps.Sum(s => s.Years);
        var variance = steps.Sum(s => Math.Pow(s.LogReturn - drift * s.Years, 2)) / steps.Sum(s => s.Years);
        return Math.Sqrt(variance);
    }

    private static (GrowthRateStatus Status, double? Rate) Rate(
        List<(DateOnly Date, decimal Amount)> flows,
        DateOnly? first,
        DateOnly? latest,
        decimal? latestValue)
    {
        if (first is null || latest is null || latestValue is null || first == latest)
        {
            return (GrowthRateStatus.NoValuations, null);
        }

        if (first.Value.AddYears(PortfolioProjector.MinimumHistoryYears) > latest.Value)
        {
            return (GrowthRateStatus.TooShort, null);
        }

        var rate = AnnualGrowthRate(flows, latest.Value, latestValue.Value);
        return rate is null ? (GrowthRateStatus.NoRate, null) : (GrowthRateStatus.Estimated, rate);
    }

    /// <summary>
    /// The yearly rate r at which every amount put in, compounded to <paramref name="endDate"/>,
    /// adds up to <paramref name="endValue"/>: Σ amount·(1+r)^(years to end) = endValue. Solved by
    /// bisection. A rate is a ratio, not money, so double is fine here; money stays decimal.
    /// </summary>
    internal static double? AnnualGrowthRate(IReadOnlyList<(DateOnly Date, decimal Amount)> flows, DateOnly endDate, decimal endValue)
    {
        const double daysPerYear = 365.25;
        var terms = flows
            .Select(f => (Amount: (double)f.Amount, Years: (endDate.DayNumber - f.Date.DayNumber) / daysPerYear))
            .ToList();
        var target = (double)endValue;

        double Gap(double r) => terms.Sum(t => t.Amount * Math.Pow(1 + r, t.Years)) - target;

        // -99% to +1000% a year covers anything a real portfolio does.
        double low = -0.99, high = 10.0;
        double gapLow = Gap(low), gapHigh = Gap(high);
        if (double.IsNaN(gapLow) || double.IsNaN(gapHigh) || Math.Sign(gapLow) == Math.Sign(gapHigh))
        {
            return null;
        }

        for (var i = 0; i < 200 && high - low > 1e-10; i++)
        {
            var mid = (low + high) / 2;
            var gapMid = Gap(mid);
            if (Math.Sign(gapMid) == Math.Sign(gapLow))
            {
                low = mid;
                gapLow = gapMid;
            }
            else
            {
                high = mid;
            }
        }

        return (low + high) / 2;
    }
}
