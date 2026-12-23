using Saldo.Core.Data;
using Saldo.Core.Dtos;
using Saldo.Core.Entities;
using Saldo.Core.Enums;
using Microsoft.EntityFrameworkCore;

namespace Saldo.Core.Services;

/// <summary>
/// Debts are the subcategories of the built-in Debt category, the way brokers and funds are
/// holdings of Investment.
/// </summary>
/// <remarks>
/// The rules, in one place:
/// <list type="bullet">
/// <item><b>Owed now</b> is the latest balance update, plus what was borrowed and less what was
/// repaid since — mirroring "worth = latest valuation + paid in since". Never shown below zero; at
/// zero the debt is paid off.</item>
/// <item><b>Every debt starts with a balance update</b>, so what was owed before Saldo knew of it
/// needs no opening balance. Entries before that first update are already in it, and are not
/// counted.</item>
/// <item><b>Cost so far</b> = owed now − the first balance + repaid − borrowed: interest and fees.</item>
/// <item><b>Everything is as of today</b>: an entry or update dated ahead is not counted yet.</item>
/// </list>
/// </remarks>
public class DebtService(
    IDbContextFactory<SaldoDbContext> dbContextFactory,
    ICategoryService categories,
    IDateTimeProvider clock) : IDebtService
{
    /// <summary>An average month in days (365.25 ÷ 12).</summary>
    private const decimal DaysPerMonth = 30.4375m;

    public async Task<DebtOverview> GetOverviewAsync(int? debtId = null, CancellationToken ct = default)
    {
        await Background.Hop();
        var today = clock.Today;
        await using var context = await dbContextFactory.CreateDbContextAsync(ct);

        var debtCategory = await DebtCategoryAsync(context, ct);
        if (debtCategory is null)
        {
            return new DebtOverview(today, [], [], 0);
        }

        var subcategories = (await context.Subcategories.AsNoTracking()
                .Where(s => s.CategoryId == debtCategory.Id && (debtId == null || s.Id == debtId))
                .ToListAsync(ct))
            .OrderBy(s => s.Name, CategoryService.NameOrder)
            .ToList();

        // The sign is worked out here, not in SQL: SQLite keeps decimals as text.
        var entries = (await context.Entries.AsNoTracking()
                .Where(e => e.CategoryId == debtCategory.Id && e.Date <= today && (debtId == null || e.SubcategoryId == debtId))
                .OrderBy(e => e.Date)
                .ThenBy(e => e.Id)
                .Select(e => new { e.SubcategoryId, e.Date, e.Amount, e.Type })
                .ToListAsync(ct))
            .Select(e => new Flow(e.SubcategoryId, e.Date, e.Type == EntryType.Income ? e.Amount : -e.Amount))
            .ToList();
        var balances = await context.PortfolioValuations.AsNoTracking()
            .Where(v => v.CategoryId == debtCategory.Id && v.SubcategoryId != null && v.Date <= today && (debtId == null || v.SubcategoryId == debtId))
            .OrderBy(v => v.Date)
            .Select(v => new Balance(v.SubcategoryId!.Value, v.Date, v.Value))
            .ToListAsync(ct);

        var flowsByDebt = entries.Where(e => e.DebtId is not null).ToLookup(e => e.DebtId!.Value);
        var balancesByDebt = balances.ToLookup(b => b.DebtId);

        var debts = new List<(DebtSummary Summary, List<Flow> Flows, List<Balance> Balances)>();
        foreach (var sub in subcategories)
        {
            var flows = flowsByDebt[sub.Id].ToList();
            var own = balancesByDebt[sub.Id].ToList();

            // An archived debt stays while it has something to show.
            if (sub.IsArchived && flows.Count == 0 && own.Count == 0)
            {
                continue;
            }

            debts.Add((Summarise(sub, flows, own, today), flows, own));
        }

        return new DebtOverview(
            today,
            debts.Select(d => d.Summary).ToList(),
            History(debts.Select(d => (d.Flows, d.Balances)).ToList(), today),
            debtId is null ? entries.Count(e => e.DebtId is null) : 0);
    }

    private sealed record Flow(int? DebtId, DateOnly Date, decimal Change);

    private sealed record Balance(int DebtId, DateOnly Date, decimal Owed);

    private static DebtSummary Summarise(Subcategory debt, List<Flow> flows, List<Balance> balances, DateOnly today)
    {
        var first = balances.FirstOrDefault();
        var latest = balances.LastOrDefault();

        // What a balance update says already includes its own day's payments.
        var followed = first is null ? [] : flows.Where(f => f.Date > first.Date).ToList();
        var repaid = -followed.Where(f => f.Change < 0m).Sum(f => f.Change);
        var borrowed = followed.Where(f => f.Change > 0m).Sum(f => f.Change);
        var since = latest is null ? 0m : flows.Where(f => f.Date > latest.Date).Sum(f => f.Change);

        var (monthly, months) = AverageRepayment(flows, today);
        return new DebtSummary(
            debt.Id,
            debt.Name,
            debt.IsArchived,
            debt.YearlyRate,
            first?.Date,
            first?.Owed,
            latest?.Date,
            latest?.Owed,
            repaid,
            borrowed,
            since,
            monthly,
            months);
    }

    /// <summary>
    /// What was repaid per month lately: the last twelve months, or — for a debt whose repayments
    /// began less than a year ago — the months since the first one (at least one). Repayments
    /// only: borrowing is not a monthly habit to project.
    /// </summary>
    private static (decimal Monthly, decimal Months) AverageRepayment(List<Flow> flows, DateOnly today)
    {
        var repayments = flows.Where(f => f.Change < 0m).ToList();
        if (repayments.Count == 0)
        {
            return (0m, 12m);
        }

        var yearAgo = today.AddMonths(-12);
        var first = repayments[0].Date;
        var months = first > yearAgo.AddDays(1)
            ? Math.Clamp((today.DayNumber - first.DayNumber + 1) / DaysPerMonth, 1m, 12m)
            : 12m;

        var recent = -repayments.Where(f => f.Date > yearAgo).Sum(f => f.Change);
        return (Money.Round(recent / months), months);
    }

    /// <summary>
    /// What was owed on every date something happened — a balance update, a repayment, borrowing —
    /// from the first balance update on, and today. A debt counts from its own first update; before
    /// that it adds nothing.
    /// </summary>
    private static List<OwedPoint> History(List<(List<Flow> Flows, List<Balance> Balances)> debts, DateOnly today)
    {
        var tracked = debts.Where(d => d.Balances.Count > 0).ToList();
        if (tracked.Count == 0)
        {
            return [];
        }

        var start = tracked.Min(d => d.Balances[0].Date);
        var dates = tracked
            .SelectMany(d => d.Balances.Select(b => b.Date).Concat(d.Flows.Select(f => f.Date)))
            .Where(d => d >= start)
            .Append(today)
            .Distinct()
            .Order()
            .ToList();

        static decimal OwedOn(List<Flow> flows, List<Balance> balances, DateOnly date)
        {
            var latest = balances.LastOrDefault(b => b.Date <= date);
            if (latest is null)
            {
                return 0m;
            }

            return Math.Max(latest.Owed + flows.Where(f => f.Date > latest.Date && f.Date <= date).Sum(f => f.Change), 0m);
        }

        return dates.Select(date => new OwedPoint(date, tracked.Sum(d => OwedOn(d.Flows, d.Balances, date)))).ToList();
    }

    public async Task<List<PortfolioValuation>> GetBalancesAsync(int? debtId = null, CancellationToken ct = default)
    {
        await Background.Hop();
        await using var context = await dbContextFactory.CreateDbContextAsync(ct);
        return await context.PortfolioValuations
            .AsNoTrackingWithIdentityResolution()
            .Include(v => v.Category)
            .Include(v => v.Subcategory)
            .Where(v => v.Category!.PortfolioCategory == PortfolioCategory.Debt && (debtId == null || v.SubcategoryId == debtId))
            .OrderBy(v => v.Date)
            .ThenBy(v => v.Id)
            .ToListAsync(ct);
    }

    public async Task<Subcategory> AddDebtAsync(string name, decimal owed, DateOnly since, decimal? yearlyRate, CancellationToken ct = default)
    {
        await Background.Hop();

        // Everything is checked before the debt is created, so a mistake leaves nothing half made.
        owed = Money.Checked(owed);
        InvestmentService.CheckDate(since);
        var rate = YearlyRate.CheckedDebtRate(yearlyRate);

        int categoryId;
        await using (var context = await dbContextFactory.CreateDbContextAsync(ct))
        {
            categoryId = (await DebtCategoryAsync(context, ct))?.Id
                ?? throw new UserErrorException("The Debt category is missing. Restart Saldo to put it back.");
        }

        var debt = await categories.CreateSubcategoryAsync(categoryId, name, ct);

        await using (var context = await dbContextFactory.CreateDbContextAsync(ct))
        {
            var row = await context.Subcategories.FirstAsync(s => s.Id == debt.Id, ct);
            row.YearlyRate = rate;
            context.PortfolioValuations.Add(new PortfolioValuation
            {
                CategoryId = categoryId,
                SubcategoryId = debt.Id,
                Date = since,
                Value = owed,
                CreatedUtc = clock.UtcNow,
            });
            await context.SaveChangesAsync(ct);
            debt.YearlyRate = rate;
        }

        return debt;
    }

    public async Task UndoAddDebtAsync(int debtId, CancellationToken ct = default)
    {
        await Background.Hop();
        await using (var context = await dbContextFactory.CreateDbContextAsync(ct))
        {
            await CheckDebtAsync(context, debtId, ct);
            var balances = await context.PortfolioValuations.Where(v => v.SubcategoryId == debtId).ToListAsync(ct);
            context.PortfolioValuations.RemoveRange(balances);
            await context.SaveChangesAsync(ct);
        }

        await categories.DeleteSubcategoryAsync(debtId, ct);
    }

    public async Task UpdateDebtAsync(int debtId, string name, decimal? yearlyRate, CancellationToken ct = default)
    {
        await Background.Hop();
        var rate = YearlyRate.CheckedDebtRate(yearlyRate);

        await using var context = await dbContextFactory.CreateDbContextAsync(ct);
        var debt = await CheckDebtAsync(context, debtId, ct);
        if (debt.Name != name?.Trim())
        {
            await categories.RenameSubcategoryAsync(debtId, name ?? string.Empty, ct);
        }

        // Read again: the rename was written by another context.
        await context.Entry(debt).ReloadAsync(ct);
        debt.YearlyRate = rate;
        await context.SaveChangesAsync(ct);
    }

    public async Task<ValuationSaved> AddBalanceAsync(int debtId, DateOnly date, decimal owed, string? notes = null, CancellationToken ct = default)
    {
        await Background.Hop();
        owed = Money.Checked(owed, allowZero: true);
        InvestmentService.CheckDate(date);
        var cleanNotes = InvestmentService.CleanNotes(notes);

        await using var context = await dbContextFactory.CreateDbContextAsync(ct);
        var debt = await CheckDebtAsync(context, debtId, ct);

        await CheckNotBeforeFirstAsync(context, debt, date, exceptId: null, ct);
        var existing = await context.PortfolioValuations.FirstOrDefaultAsync(
            v => v.CategoryId == debt.CategoryId && v.SubcategoryId == debtId && v.Date == date, ct);
        var (previousValue, previousNotes) = (existing?.Value, existing?.Notes);
        var (previousOriginal, previousCurrency) = (existing?.OriginalAmount, existing?.OriginalCurrency);
        var row = existing;
        if (row is null)
        {
            row = new PortfolioValuation
            {
                CategoryId = debt.CategoryId,
                SubcategoryId = debtId,
                Date = date,
                Value = owed,
                Notes = cleanNotes,
                CreatedUtc = clock.UtcNow,
            };
            context.PortfolioValuations.Add(row);
        }
        else
        {
            KeepOriginalIfSame(row, owed, date);
            row.Value = owed;
            row.Notes = cleanNotes;
        }

        await context.SaveChangesAsync(ct);
        return new ValuationSaved(row.Id, existing is not null, previousValue, previousNotes, null, previousOriginal, previousCurrency);
    }

    public async Task UndoBalanceSaveAsync(ValuationSaved saved, CancellationToken ct = default)
    {
        await Background.Hop();
        await using var context = await dbContextFactory.CreateDbContextAsync(ct);
        var row = await context.PortfolioValuations.FirstOrDefaultAsync(v => v.Id == saved.ValuationId, ct);
        if (row is null)
        {
            return;
        }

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

        await context.SaveChangesAsync(ct);
    }

    public async Task UpdateBalanceAsync(int balanceId, int debtId, DateOnly date, decimal owed, string? notes = null, CancellationToken ct = default)
    {
        await Background.Hop();
        owed = Money.Checked(owed, allowZero: true);
        InvestmentService.CheckDate(date);
        var cleanNotes = InvestmentService.CleanNotes(notes);

        await using var context = await dbContextFactory.CreateDbContextAsync(ct);
        var row = await context.PortfolioValuations.FirstOrDefaultAsync(v => v.Id == balanceId, ct)
            ?? throw new UserErrorException("That balance update no longer exists.");
        var debt = await CheckDebtAsync(context, debtId, ct);

        if (await context.PortfolioValuations.AnyAsync(
                v => v.Id != balanceId && v.CategoryId == debt.CategoryId && v.SubcategoryId == debtId && v.Date == date, ct))
        {
            throw new UserErrorException("That debt already has a balance update on that date.");
        }

        // The debt's first balance update may move to any date; a later one not to before it.
        var firstOther = await FirstBalanceDateAsync(context, debt, balanceId, ct);
        var isFirst = firstOther is null || (row.SubcategoryId == debtId && row.Date <= firstOther);
        if (!isFirst)
        {
            await CheckNotBeforeFirstAsync(context, debt, date, balanceId, ct);
        }

        row.CategoryId = debt.CategoryId;
        row.SubcategoryId = debtId;
        KeepOriginalIfSame(row, owed, date);
        row.Date = date;
        row.Value = owed;
        row.Notes = cleanNotes;
        await context.SaveChangesAsync(ct);
    }

    public async Task CheckBalanceDateAsync(int debtId, DateOnly date, int? balanceId = null, CancellationToken ct = default)
    {
        await Background.Hop();
        await using var context = await dbContextFactory.CreateDbContextAsync(ct);
        var debt = await CheckDebtAsync(context, debtId, ct);
        if (balanceId is { } id && await context.PortfolioValuations.AsNoTracking().FirstOrDefaultAsync(v => v.Id == id, ct) is { } row)
        {
            var firstOther = await FirstBalanceDateAsync(context, debt, id, ct);
            if (firstOther is null || (row.SubcategoryId == debtId && row.Date <= firstOther))
            {
                return;
            }
        }

        await CheckNotBeforeFirstAsync(context, debt, date, balanceId, ct);
    }

    public async Task RestoreBalanceAsync(PortfolioValuation before, CancellationToken ct = default)
    {
        await Background.Hop();
        await using var context = await dbContextFactory.CreateDbContextAsync(ct);
        var row = await context.PortfolioValuations.FirstOrDefaultAsync(v => v.Id == before.Id, ct);
        if (row is null)
        {
            row = new PortfolioValuation { CreatedUtc = clock.UtcNow };
            context.PortfolioValuations.Add(row);
        }

        row.CategoryId = before.CategoryId;
        row.SubcategoryId = before.SubcategoryId;
        row.Date = before.Date;
        row.Value = before.Value;
        row.Notes = before.Notes;
        row.OriginalAmount = before.OriginalAmount;
        row.OriginalCurrency = before.OriginalCurrency;
        await context.SaveChangesAsync(ct);
    }

    // Changed by hand it is in the main currency; left as it was, it keeps what it was converted from.
    private static void KeepOriginalIfSame(PortfolioValuation row, decimal owed, DateOnly date)
    {
        if (row.Value != owed || row.Date != date)
        {
            row.SetOriginal(null, null);
        }
    }

    /// <summary>The earliest balance update of a debt, leaving one out (the one being changed).</summary>
    private static async Task<DateOnly?> FirstBalanceDateAsync(SaldoDbContext context, Subcategory debt, int? exceptId, CancellationToken ct) =>
        await context.PortfolioValuations
            .Where(v => v.CategoryId == debt.CategoryId && v.SubcategoryId == debt.Id && v.Id != exceptId)
            .OrderBy(v => v.Date)
            .Select(v => (DateOnly?)v.Date)
            .FirstOrDefaultAsync(ct);

    /// <summary>
    /// A debt begins with its first balance update: a later one dated before it would make the
    /// debt owed before it existed, and turn what was borrowed since into "cost" (bug W-L5, 0.4.0).
    /// The first one itself can be moved earlier instead.
    /// </summary>
    private static async Task CheckNotBeforeFirstAsync(SaldoDbContext context, Subcategory debt, DateOnly date, int? exceptId, CancellationToken ct)
    {
        if (await FirstBalanceDateAsync(context, debt, exceptId, ct) is { } first && date < first)
        {
            throw new UserErrorException(
                "{0} starts with its first balance update, on {1}. Date this one on or after that day, or change the first one's date.",
                debt.Name, first);
        }
    }

    public async Task<PortfolioValuation> DeleteBalanceAsync(int balanceId, CancellationToken ct = default)
    {
        await Background.Hop();
        await using var context = await dbContextFactory.CreateDbContextAsync(ct);
        var row = await context.PortfolioValuations.FirstOrDefaultAsync(v => v.Id == balanceId, ct)
            ?? throw new UserErrorException("That balance update no longer exists.");
        context.PortfolioValuations.Remove(row);
        await context.SaveChangesAsync(ct);
        return row;
    }

    private static Task<Category?> DebtCategoryAsync(SaldoDbContext context, CancellationToken ct) =>
        context.Categories.AsNoTracking()
            .Where(c => c.PortfolioCategory == PortfolioCategory.Debt)
            .OrderBy(c => c.Id)
            .FirstOrDefaultAsync(ct);

    /// <summary>The debt, tracked; a user error when it is gone or is not a debt.</summary>
    private static async Task<Subcategory> CheckDebtAsync(SaldoDbContext context, int debtId, CancellationToken ct)
    {
        var debt = await context.Subcategories.Include(s => s.Category).FirstOrDefaultAsync(s => s.Id == debtId, ct)
            ?? throw new UserErrorException("That debt no longer exists.");
        if (debt.Category?.PortfolioCategory != PortfolioCategory.Debt)
        {
            throw new UserErrorException("That is not a debt.");
        }

        return debt;
    }
}
