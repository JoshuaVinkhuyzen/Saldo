using System.Globalization;
using Saldo.Core.Data;
using Saldo.Core.Dtos;
using Saldo.Core.Entities;
using Saldo.Core.Enums;
using Microsoft.EntityFrameworkCore;

namespace Saldo.Core.Services;

public class EmergencyFundService(
    IDbContextFactory<SaldoDbContext> dbContextFactory,
    ISettingsService settingsService,
    IDateTimeProvider dateTimeProvider) : IEmergencyFundService
{
    public const int MinimumMonths = 1;
    public const int MaximumMonths = 24;

    /// <summary>
    /// How far back the average month is taken from. A year, so yearly bills and seasons are in
    /// it — and fixed, so choosing how many months to cover changes the target and nothing else.
    /// </summary>
    public const int LookbackMonths = 12;

    /// <summary>An average month in days (365.25 ÷ 12), for a history shorter than the look-back.</summary>
    private const decimal DaysPerMonth = 30.4375m;

    private const int DefaultMonths = 6;
    private const int TopCategoryCount = 5;

    public async Task<EmergencyFundResult> CalculateTargetAsync(int months, bool includeOneOffs = false, CancellationToken ct = default)
    {
        await Background.Hop();
        if (months is < MinimumMonths or > MaximumMonths)
        {
            throw new UserErrorException("Choose between {0} and {1} months.", MinimumMonths, MaximumMonths);
        }

        var toDate = dateTimeProvider.Today;
        var windowStart = toDate.AddMonths(-LookbackMonths);

        await using var context = await dbContextFactory.CreateDbContextAsync(ct);

        // When the ledger began: before that there is no spending to average, only absence of it.
        // Dividing a week of entries by twelve months is how a new user got a fund of next to nothing.
        var firstEntry = await context.Entries.CashFlow()
            .Where(e => e.Date <= toDate)
            .OrderBy(e => e.Date)
            .Select(e => (DateOnly?)e.Date)
            .FirstOrDefaultAsync(ct);

        var fromDate = firstEntry is { } first && first.AddDays(-1) > windowStart ? first.AddDays(-1) : windowStart;
        var isShort = fromDate > windowStart;
        var historyDays = toDate.DayNumber - fromDate.DayNumber;

        // Less than a month of entries is counted as one month: a first day's rent and groceries
        // are a month's bills more often than a day's, and extrapolating a day gives nonsense.
        var averagedMonths = isShort ? Math.Max(historyDays / DaysPerMonth, 1m) : LookbackMonths;

        var expenses = await context.Entries.CashFlow()
            .AsNoTrackingWithIdentityResolution()
            .Include(e => e.Category)
            .Where(e => e.Type == EntryType.Expense && e.Date > fromDate && e.Date <= toDate)
            .ToListAsync(ct);

        // Investment and Pension are saving, not living costs: always left out.
        var living = expenses.Where(e => !IsPortfolio(e)).ToList();
        var ordinary = living.Where(e => !e.IsOneTimeBigExpense).Sum(e => e.Amount);
        var oneOff = living.Where(e => e.IsOneTimeBigExpense).Sum(e => e.Amount);
        var portfolio = expenses.Where(IsPortfolio).Sum(e => e.Amount);

        // What is left over in an average month of the same look-back: everything that came in minus
        // everything that went out, invested and one-off included, since all of it moves what is
        // saved. It is how fast the guess at what is saved grows (SavingsProjector).
        var income = await context.Entries.CashFlow()
            .Where(e => e.Type == EntryType.Income && e.Date > fromDate && e.Date <= toDate)
            .Select(e => e.Amount)
            .ToListAsync(ct);
        var leftOver = income.Sum() - expenses.Sum(e => e.Amount);

        var counted = living.Where(e => includeOneOffs || !e.IsOneTimeBigExpense).ToList();
        var countedAmount = counted.Sum(e => e.Amount);
        var monthly = countedAmount / averagedMonths;

        // Month-long slices ending today, rather than calendar months, so the last bar is a whole
        // month too; with a short history, only as many as it reaches.
        var sliceCount = isShort ? Math.Clamp((int)Math.Ceiling(historyDays / DaysPerMonth), 1, LookbackMonths) : LookbackMonths;
        var slices = Enumerable.Range(0, sliceCount)
            .Select(i =>
            {
                var sliceFrom = toDate.AddMonths(-(sliceCount - i));
                var sliceTo = toDate.AddMonths(-(sliceCount - 1 - i));
                var inSlice = living.Where(e => e.Date > sliceFrom && e.Date <= sliceTo).ToList();
                return new EmergencyFundSlice(
                    sliceFrom,
                    sliceTo,
                    inSlice.Where(e => !e.IsOneTimeBigExpense).Sum(e => e.Amount),
                    inSlice.Where(e => e.IsOneTimeBigExpense).Sum(e => e.Amount));
            })
            .ToList();

        var top = counted
            .GroupBy(e => e.CategoryId)
            .Select(g => new EmergencyFundCategory(g.First().Category!.Name, g.First().Category!.Color, g.Sum(e => e.Amount)))
            .OrderByDescending(c => c.Amount)
            .Take(TopCategoryCount)
            .ToList();

        return new EmergencyFundResult
        {
            Months = months,
            FromDate = fromDate,
            ToDate = toDate,
            HistoryDays = historyDays,
            IsShortHistory = isShort,
            AveragedMonths = averagedMonths,
            TargetAmount = Money.Round(monthly * months),
            MonthlyAverage = Money.Round(monthly),
            WeeklyAverage = Money.Round(monthly * 7m / DaysPerMonth),
            IncludesOneOffs = includeOneOffs,
            CountedAmount = countedAmount,
            OrdinaryAmount = ordinary,
            OneOffAmount = oneOff,
            PortfolioAmount = portfolio,
            MonthlyLeftOver = Money.Round(leftOver / averagedMonths),
            Slices = slices,
            TopCategories = top,
        };
    }

    public async Task<SavedEstimate> EstimateSavedAsync(CancellationToken ct = default)
    {
        await Background.Hop();
        var today = dateTimeProvider.Today;

        await using var context = await dbContextFactory.CreateDbContextAsync(ct);

        // SQLite cannot add up decimals stored as text, so the sum is made here, as the running
        // total's is. Cash flow only (no opening balances), and nothing dated ahead of today.
        var entries = await context.Entries.CashFlow()
            .Where(e => e.Date <= today)
            .Select(e => new { e.Date, e.Amount, e.Type })
            .ToListAsync(ct);

        // The starting balance is neither income nor expense, so it is read on its own. Like an
        // entry, it counts from its day.
        var start = await StartingBalanceService.FindAsync(context.StartingBalances.AsNoTracking(), ct);
        if (start is not null && start.Date > today)
        {
            start = null;
        }

        // From the latest balance check on, the guess is the user's own figure plus what came after
        // it, worked out as the Ledger's line is, so the two always agree.
        var checks = await context.BalanceChecks.AsNoTracking().Where(c => c.Date <= today).ToListAsync(ct);
        CheckBasis? latest = null;
        if (checks.Count > 0)
        {
            var check = checks.MaxBy(c => c.Date)!;
            var points = Analytics.RunningTotal.Points(
                entries.Select(e => (e.Date, e.Type == EntryType.Income ? e.Amount : -e.Amount)),
                start is null ? null : (start.Date, start.Amount),
                checks.Select(c => (c.Date, c.Amount)));
            latest = new CheckBasis(check.Date, check.Amount, Analytics.RunningTotal.At(points, today) - check.Amount)
            {
                Parts = check.GetPlaces() is { Count: > 0 } places ? places : [check],
            };
        }

        return new SavedEstimate
        {
            LatestCheck = latest,
            FromEntries = entries.Sum(e => e.Type == EntryType.Income ? e.Amount : -e.Amount),
            StartingAmount = start?.Amount,
            StartingDate = start?.Date,
            Since = entries.Count == 0 ? null : entries.Min(e => e.Date),
            AsOf = today,
        };
    }

    // Investment and Pension only. A debt repayment is a living cost: it must still be paid in an
    // emergency, where investing can stop (0.4.0).
    private static bool IsPortfolio(Entry entry) =>
        entry.Category is { PortfolioCategory: PortfolioCategory.Investment or PortfolioCategory.Pension };

    public async Task<YearlyRate?> GetSavingsRateAsync(CancellationToken ct = default)
    {
        await Background.Hop();
        var raw = await settingsService.GetAsync(SettingKeys.SavingsRate, ct);

        // An unreadable or out-of-bounds value (from another version, or edited by hand) is no rate.
        return decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out var percent)
               && new YearlyRate(percent).IsWithin(YearlyRate.LowestSavingsRate, YearlyRate.HighestSavingsRate)
            ? new YearlyRate(percent)
            : null;
    }

    public async Task<YearlyRate?> SaveSavingsRateAsync(decimal? percent, CancellationToken ct = default)
    {
        await Background.Hop();
        var checkedPercent = YearlyRate.CheckedSavingsRate(percent);
        await settingsService.SetAsync(SettingKeys.SavingsRate, checkedPercent is { } value ? SettingsService.ToText(value) : string.Empty, ct);
        return checkedPercent is { } stored ? new YearlyRate(stored) : null;
    }

    public async Task<int> GetConfiguredMonthsAsync(CancellationToken ct = default) =>
        Math.Clamp(await settingsService.GetAsync(SettingKeys.EmergencyFundMonths, DefaultMonths, ct), MinimumMonths, MaximumMonths);

    public Task<bool> GetIncludeOneOffsAsync(CancellationToken ct = default) =>
        settingsService.GetAsync(SettingKeys.EmergencyFundIncludeOneOffs, false, ct);

    public Task SaveChoicesAsync(int months, bool includeOneOffs, CancellationToken ct = default)
    {
        if (months is < MinimumMonths or > MaximumMonths)
        {
            throw new UserErrorException("Choose between {0} and {1} months.", MinimumMonths, MaximumMonths);
        }

        return settingsService.SetManyAsync(
            new Dictionary<string, string>
            {
                [SettingKeys.EmergencyFundMonths] = SettingsService.ToText(months),
                [SettingKeys.EmergencyFundIncludeOneOffs] = SettingsService.ToText(includeOneOffs),
            },
            ct);
    }
}
