using Microsoft.EntityFrameworkCore;
using Saldo.Core.Analytics;
using Saldo.Core.Data;
using Saldo.Core.Entities;
using Saldo.Core.Enums;

namespace Saldo.Core.Services;

/// <summary>
/// Balance checks (0.5.0): what the user says all their money together was on a date. The rules are
/// a debt's balance update's: one per day (saving on a day that has one replaces it), dated between
/// 1900 and today, changeable and removable, every change undoable. And one of the starting
/// balance's: never before it, since the running total counts from there.
/// </summary>
public class BalanceCheckService(IDbContextFactory<SaldoDbContext> dbContextFactory, IDateTimeProvider clock) : IBalanceCheckService
{
    public async Task<IReadOnlyList<BalanceCheckInfo>> GetAllAsync(CancellationToken ct = default)
    {
        await Background.Hop();
        await using var context = await dbContextFactory.CreateDbContextAsync(ct);
        var checks = await context.BalanceChecks.AsNoTracking().ToListAsync(ct);
        if (checks.Count == 0)
        {
            return [];
        }

        var points = await PointsAsync(context, checks, ct);
        var counted = points.Where(p => p.Check is not null).ToDictionary(p => p.Date, p => p.Check!.Counted);
        return checks
            .OrderByDescending(c => c.Date)
            .Select(c => new BalanceCheckInfo(c.Id, c.Date, c.Amount, counted.GetValueOrDefault(c.Date))
            {
                Places = c.GetPlaces(),
                OriginalAmount = c.OriginalAmount,
                OriginalCurrency = c.OriginalCurrency,
            })
            .ToList();
    }

    public async Task<BalanceCheckPreview> PreviewAsync(DateOnly date, int? editingId = null, CancellationToken ct = default)
    {
        await Background.Hop();
        await using var context = await dbContextFactory.CreateDbContextAsync(ct);
        var checks = await context.BalanceChecks.AsNoTracking().ToListAsync(ct);
        var existing = checks.FirstOrDefault(c => c.Date == date && c.Id != editingId);
        var others = checks.Where(c => c.Date != date && c.Id != editingId).ToList();
        var points = await PointsAsync(context, others, ct);
        return new BalanceCheckPreview(date, RunningTotal.At(points, date), existing);
    }

    public Task<BalanceCheckSaved> SaveAsync(decimal amount, DateOnly date, int? id = null, CancellationToken ct = default) =>
        SaveAsync([new SavingsPlace { Amount = amount }], date, id, ct);

    public async Task<BalanceCheckSaved> SaveAsync(IReadOnlyList<SavingsPlace> places, DateOnly date, int? id = null, CancellationToken ct = default)
    {
        await Background.Hop();

        // Checked before anything is touched.
        var given = new BalanceCheck();
        given.SetPlaces(places);
        if (date.Year < EntryService.EarliestYear)
        {
            throw new UserErrorException("Choose a date between {0} and {1}.", EntryService.EarliestYear, EntryService.LatestYear);
        }

        // What the money was can only be known once the day has come.
        if (date > clock.Today)
        {
            throw new UserErrorException("A balance check can't be dated after today.");
        }

        await using var context = await dbContextFactory.CreateDbContextAsync(ct);
        await using var transaction = await context.Database.BeginTransactionAsync(ct);

        // The running total starts from the starting balance: a check before it would be overtaken by it.
        if (await StartingBalanceService.FindAsync(context.StartingBalances.AsNoTracking(), ct) is { } start && date < start.Date)
        {
            throw new UserErrorException(
                "Your starting balance is on {0}, and Saldo counts from there. Date the check on or after that day, or move the starting balance.",
                start.Date);
        }

        BalanceCheck? row = null;
        if (id is { } editing)
        {
            row = await context.BalanceChecks.FirstOrDefaultAsync(c => c.Id == editing, ct)
                ?? throw new UserErrorException("That balance check no longer exists.");
        }

        var onThatDay = await context.BalanceChecks.FirstOrDefaultAsync(c => c.Date == date && c.Id != id, ct);
        var others = await context.BalanceChecks.AsNoTracking().Where(c => c.Date != date && c.Id != id).ToListAsync(ct);
        var counted = RunningTotal.At(await PointsAsync(context, others, ct), date);

        BalanceCheck? before = null;
        BalanceCheck? replaced = null;
        if (row is null && onThatDay is not null)
        {
            // A new check on a day that has one: that one takes the new figure.
            row = onThatDay;
            before = replaced = Copy(onThatDay);
        }
        else if (row is not null)
        {
            before = Copy(row);
            if (onThatDay is not null)
            {
                // A check moved onto another's day: that one makes room, and is kept for Undo.
                replaced = Copy(onThatDay);
                context.BalanceChecks.Remove(onThatDay);
                await context.SaveChangesAsync(ct);
            }
        }

        if (row is null)
        {
            row = new BalanceCheck { CreatedUtc = clock.UtcNow };
            context.BalanceChecks.Add(row);
        }

        row.Date = date;
        TakeOver(row, given);
        await context.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return new BalanceCheckSaved(row.Id, date, row.Amount, counted, before, replaced);
    }

    public async Task UndoSaveAsync(BalanceCheckSaved saved, CancellationToken ct = default)
    {
        await Background.Hop();
        await using var context = await dbContextFactory.CreateDbContextAsync(ct);
        await using var transaction = await context.Database.BeginTransactionAsync(ct);
        var row = await context.BalanceChecks.FirstOrDefaultAsync(c => c.Id == saved.Id, ct);
        if (row is not null)
        {
            if (saved.Before is { } before)
            {
                row.Date = before.Date;
                TakeOver(row, before);
            }
            else
            {
                context.BalanceChecks.Remove(row);
            }

            await context.SaveChangesAsync(ct);
        }

        // Another check removed to make room comes back, with its identity.
        if (saved.Replaced is { } other && other.Id != saved.Id)
        {
            await PutBackAsync(context, other, ct);
        }

        await transaction.CommitAsync(ct);
    }

    public async Task<BalanceCheck> DeleteAsync(int id, CancellationToken ct = default)
    {
        await Background.Hop();
        await using var context = await dbContextFactory.CreateDbContextAsync(ct);
        var row = await context.BalanceChecks.FirstOrDefaultAsync(c => c.Id == id, ct)
            ?? throw new UserErrorException("That balance check no longer exists.");
        var removed = Copy(row);
        context.BalanceChecks.Remove(row);
        await context.SaveChangesAsync(ct);
        return removed;
    }

    public async Task RestoreAsync(BalanceCheck removed, CancellationToken ct = default)
    {
        await Background.Hop();
        await using var context = await dbContextFactory.CreateDbContextAsync(ct);
        await using var transaction = await context.Database.BeginTransactionAsync(ct);
        await PutBackAsync(context, removed, ct);
        await transaction.CommitAsync(ct);
    }

    /// <summary>
    /// Adds a removed check back as it was, Uid and all, and forgets that it was removed. A check
    /// saved on its day since is the user's newer word, and is kept.
    /// </summary>
    private static async Task PutBackAsync(SaldoDbContext context, BalanceCheck removed, CancellationToken ct)
    {
        if (await context.BalanceChecks.AnyAsync(c => c.Date == removed.Date || c.Uid == removed.Uid, ct))
        {
            throw new UserErrorException("There is another balance check on {0} now, so this one can't be put back.", removed.Date);
        }

        context.BalanceChecks.Add(new BalanceCheck
        {
            Uid = removed.Uid,
            Date = removed.Date,
            Amount = removed.Amount,
            OriginalAmount = removed.OriginalAmount,
            OriginalCurrency = removed.OriginalCurrency,
            Places = removed.Places,
            CreatedUtc = removed.CreatedUtc,
        });
        context.DeletedRecords.RemoveRange(await context.DeletedRecords.Where(d => d.Uid == removed.Uid).ToListAsync(ct));
        await context.SaveChangesAsync(ct);
    }

    /// <summary>
    /// The running total's points, with <paramref name="checks"/> as the checks: one read of the
    /// entries and the starting balance, as <see cref="AnalyticsService.GetCumulativeAsync"/> makes.
    /// </summary>
    internal static async Task<List<CumulativePoint>> PointsAsync(SaldoDbContext context, IEnumerable<BalanceCheck> checks, CancellationToken ct)
    {
        var entries = await context.Entries.CashFlow()
            .Select(e => new { e.Date, e.Amount, e.Type })
            .ToListAsync(ct);
        var start = await StartingBalanceService.FindAsync(context.StartingBalances.AsNoTracking(), ct);
        return RunningTotal.Points(
            entries.Select(e => (e.Date, e.Type == EntryType.Income ? e.Amount : -e.Amount)),
            start is null ? null : (start.Date, start.Amount),
            checks.Select(c => (c.Date, c.Amount)));
    }

    /// <summary>Makes <paramref name="row"/> say what <paramref name="other"/> says: its total, what that was given as, and its places.</summary>
    private static void TakeOver(BalanceCheck row, BalanceCheck other)
    {
        row.Amount = other.Amount;
        row.OriginalAmount = other.OriginalAmount;
        row.OriginalCurrency = other.OriginalCurrency;
        row.Places = other.Places;
    }

    private static BalanceCheck Copy(BalanceCheck c) => new()
    {
        Id = c.Id,
        Uid = c.Uid,
        Date = c.Date,
        Amount = c.Amount,
        OriginalAmount = c.OriginalAmount,
        OriginalCurrency = c.OriginalCurrency,
        Places = c.Places,
        CreatedUtc = c.CreatedUtc,
        ModifiedUtc = c.ModifiedUtc,
    };
}
