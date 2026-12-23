using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Saldo.Core.Analytics;
using Saldo.Core.Data;
using Saldo.Core.Services;

namespace Saldo.Core.Safety;

/// <summary>A category's money in one year: income and expense of the entries not deleted, opening balances included.</summary>
public sealed record CategoryYear(string Category, int Year, decimal Income, decimal Expense)
{
    public decimal Net => Income - Expense;
}

/// <summary>What was paid into one holding (expenses less income on it), up to a date, opening balances included.</summary>
public sealed record HoldingPaidIn(string Holding, decimal PaidIn);

/// <summary>
/// Figures worked out from the stored rows by plain arithmetic, as of a date, so they can be
/// taken from a database of any version, before an update as well as after.
/// </summary>
/// <param name="RunningTotal">
/// The starting balance (when there is one, dated on or before <paramref name="AsOf"/>) plus income
/// less expense of every entry not deleted, dated on or before <paramref name="AsOf"/>, opening
/// balances left out. In a database from before opening balances had a flag (0.1.0) they are
/// told apart as the update does: an expense described "Opening balance" on Investment or Pension.
/// From the latest balance check on or before <paramref name="AsOf"/> (0.5.0), it is that check's
/// amount plus what came in less what went out after its day instead.
/// </param>
public sealed record RowFigures(
    DateOnly AsOf,
    decimal RunningTotal,
    decimal? StartingBalance,
    IReadOnlyList<CategoryYear> SumsByCategoryYear,
    IReadOnlyList<HoldingPaidIn> PaidIn)
{
    /// <summary>How many balance checks the database holds (none before 0.5.0).</summary>
    public int BalanceChecks { get; init; }

    /// <summary>The latest balance check on or before <see cref="AsOf"/>, which the running total counts from; null when there is none.</summary>
    public (DateOnly Date, decimal Amount)? LatestCheck { get; init; }
}

/// <summary>One holding as the Investments page shows it.</summary>
public sealed record HoldingFigure(string Holding, decimal PaidIn, decimal Worth);

/// <summary>One debt as the Debt page shows it.</summary>
public sealed record DebtFigure(string Debt, decimal Owed);

/// <summary>What the pages show, as of a date, through today's services: only for a database this build can read as it is.</summary>
public sealed record ServiceFigures(
    DateOnly AsOf,
    decimal RunningTotal,
    int FundMonths,
    bool FundCountsOneOffs,
    decimal AverageMonth,
    decimal FundTarget,
    decimal Saved,
    IReadOnlyList<HoldingFigure> Holdings,
    IReadOnlyList<DebtFigure> Debts);

public static class InventoryFigures
{
    private const string OpeningBalanceText = "Opening balance";

    /// <summary>The figures the rows give by themselves; see <see cref="RowFigures"/>.</summary>
    public static RowFigures FromRows(DatabaseInventory inventory, DateOnly asOf)
    {
        var categories = inventory.Table("Categories")?.Rows ?? new Dictionary<string, IReadOnlyDictionary<string, string?>>();
        var subcategories = inventory.Table("Subcategories")?.Rows ?? new Dictionary<string, IReadOnlyDictionary<string, string?>>();
        var entries = inventory.Table("Entries");

        string CategoryName(string? id) => id is not null && categories.TryGetValue(id, out var c) ? c["Name"] ?? "?" : "?";
        bool IsPortfolio(string? id) => id is not null && categories.TryGetValue(id, out var c) && c.GetValueOrDefault("PortfolioCategory") is "1" or "2";
        string HoldingName(string? category, string? subcategory) =>
            subcategory is not null && subcategories.TryGetValue(subcategory, out var s) ? $"{CategoryName(category)} › {s["Name"]}" : CategoryName(category);

        decimal? starting = null;
        var startingRow = inventory.Table("StartingBalances")?.Rows.Values.FirstOrDefault();
        if (startingRow is not null && Date(startingRow["Date"]) <= asOf)
        {
            starting = Amount(startingRow["Amount"]);
        }

        // The latest balance check on or before the day sets the total; what came before it no longer counts.
        var checkRows = inventory.Table("BalanceChecks")?.Rows.Values.ToList() ?? [];
        (DateOnly Date, decimal Amount)? check = checkRows
            .Select(r => (Date: Date(r["Date"]), Amount: Amount(r["Amount"])))
            .Where(c => c.Date <= asOf)
            .OrderBy(c => c.Date)
            .Select(c => ((DateOnly, decimal)?)c)
            .LastOrDefault();
        var startDate = startingRow is null ? (DateOnly?)null : Date(startingRow["Date"]);

        var running = check is { } latest
            ? latest.Amount + (starting is { } s && startDate > latest.Date ? s : 0m)
            : starting ?? 0m;
        var sums = new Dictionary<(string, int), (decimal Income, decimal Expense)>();
        var paidIn = new Dictionary<string, decimal>(StringComparer.Ordinal);

        foreach (var row in entries?.Rows.Values ?? [])
        {
            if (row.GetValueOrDefault("IsDeleted") is "1")
            {
                continue;
            }

            var date = Date(row["Date"]);
            var amount = Amount(row["Amount"]);
            var isIncome = row["Type"] == "0";
            var category = row["CategoryId"];
            var opening = entries!.Has("IsOpeningBalance")
                ? row["IsOpeningBalance"] == "1"
                : !isIncome && row.GetValueOrDefault("Description") == OpeningBalanceText && IsPortfolio(category);

            var key = (CategoryName(category), date.Year);
            var sum = sums.GetValueOrDefault(key);
            sums[key] = isIncome ? (sum.Income + amount, sum.Expense) : (sum.Income, sum.Expense + amount);

            if (date > asOf)
            {
                continue;
            }

            if (!opening && (check is null || date > check.Value.Date))
            {
                running += isIncome ? amount : -amount;
            }

            if (IsPortfolio(category))
            {
                var holding = HoldingName(category, row.GetValueOrDefault("SubcategoryId"));
                paidIn[holding] = paidIn.GetValueOrDefault(holding) + (isIncome ? -amount : amount);
            }
        }

        return new RowFigures(
            asOf,
            running,
            starting,
            sums.Select(s => new CategoryYear(s.Key.Item1, s.Key.Item2, s.Value.Income, s.Value.Expense))
                .OrderBy(s => s.Category, StringComparer.Ordinal).ThenBy(s => s.Year).ToList(),
            paidIn.Select(p => new HoldingPaidIn(p.Key, p.Value)).OrderBy(p => p.Holding, StringComparer.Ordinal).ToList())
        {
            BalanceChecks = checkRows.Count,
            LatestCheck = check,
        };
    }

    /// <summary>
    /// What the pages show, through today's services on a read-only connection; null when the
    /// database is not at this build's schema (an update is pending, or it is from a newer Saldo).
    /// </summary>
    public static async Task<ServiceFigures?> FromServicesAsync(string path, DateOnly asOf, CancellationToken ct = default)
    {
        var options = new DbContextOptionsBuilder<SaldoDbContext>()
            .UseSqlite(DatabaseInventory.ReadOnlyConnectionString(path))
            .Options;
        var clock = new FixedDate(asOf);
        var factory = new ReadOnlyFactory(options, clock);

        await using (var context = factory.CreateDbContext())
        {
            var known = context.Database.GetMigrations().ToList();
            var applied = (await context.Database.GetAppliedMigrationsAsync(ct)).ToList();
            if (!known.SequenceEqual(applied, StringComparer.Ordinal))
            {
                return null;
            }
        }

        var settings = new SettingsService(factory);
        var fund = new EmergencyFundService(factory, settings, clock);
        var months = await fund.GetConfiguredMonthsAsync(ct);
        var oneOffs = await fund.GetIncludeOneOffsAsync(ct);
        var target = await fund.CalculateTargetAsync(months, oneOffs, ct);
        var saved = await fund.EstimateSavedAsync(ct);

        var running = (await new AnalyticsService(factory).GetCumulativeAsync(null, asOf, ct)).Closing;
        var holdings = (await new InvestmentService(factory, clock).GetPortfolioOverviewAsync(null, ct)).Holdings
            .Select(h => new HoldingFigure(h.DisplayName, h.PaidIn, h.Worth))
            .OrderBy(h => h.Holding, StringComparer.Ordinal)
            .ToList();
        var debts = (await new DebtService(factory, new CategoryService(factory, clock), clock).GetOverviewAsync(null, ct)).Debts
            .Select(d => new DebtFigure(d.Name, d.Owed))
            .OrderBy(d => d.Debt, StringComparer.Ordinal)
            .ToList();

        return new ServiceFigures(asOf, running, months, oneOffs, target.MonthlyAverage, target.TargetAmount, saved.Amount, holdings, debts);
    }

    private static DateOnly Date(string? text) => DateOnly.ParseExact(text ?? string.Empty, "yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static decimal Amount(string? text) => decimal.Parse(text ?? "0", NumberStyles.Number, CultureInfo.InvariantCulture);

    private sealed class FixedDate(DateOnly today) : IDateTimeProvider
    {
        public DateOnly Today => today;

        public DateTime UtcNow => today.ToDateTime(new TimeOnly(12, 0), DateTimeKind.Utc);
    }

    private sealed class ReadOnlyFactory(DbContextOptions<SaldoDbContext> options, IDateTimeProvider clock) : IDbContextFactory<SaldoDbContext>
    {
        public SaldoDbContext CreateDbContext() => new(options, clock);
    }
}
