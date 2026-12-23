using Saldo.Core.Data;
using Saldo.Core.Entities;
using Microsoft.EntityFrameworkCore;

namespace Saldo.Core.Services;

public class StartingBalanceService(IDbContextFactory<SaldoDbContext> dbContextFactory, IDateTimeProvider clock) : IStartingBalanceService
{
    public async Task<StartingBalance?> GetAsync(CancellationToken ct = default)
    {
        await Background.Hop();
        await using var context = await dbContextFactory.CreateDbContextAsync(ct);
        return await FindAsync(context.StartingBalances.AsNoTracking(), ct);
    }

    public async Task<DateOnly> SuggestDateAsync(CancellationToken ct = default)
    {
        await Background.Hop();
        var today = clock.Today;
        await using var context = await dbContextFactory.CreateDbContextAsync(ct);
        var first = await context.Entries.CashFlow()
            .OrderBy(e => e.Date)
            .Select(e => (DateOnly?)e.Date)
            .FirstOrDefaultAsync(ct);

        var suggested = first is { } date && date.AddDays(-1) < today ? date.AddDays(-1) : today;

        // Never after the first balance check, which it must come before.
        var firstCheck = await context.BalanceChecks.AsNoTracking().OrderBy(c => c.Date).Select(c => (DateOnly?)c.Date).FirstOrDefaultAsync(ct);
        return firstCheck is { } check && check < suggested ? check : suggested;
    }

    public async Task<StartingBalance> SetAsync(decimal amount, DateOnly date, CancellationToken ct = default)
    {
        await Background.Hop();
        var checkedAmount = Money.Checked(amount, allowZero: true);

        if (date.Year < EntryService.EarliestYear)
        {
            throw new UserErrorException("Choose a date between {0} and {1}.", EntryService.EarliestYear, EntryService.LatestYear);
        }

        // What was saved when you started cannot lie ahead; an entry dated ahead is a plan, this is not.
        if (date > clock.Today)
        {
            throw new UserErrorException("A starting balance can't be dated after today.");
        }

        await using var context = await dbContextFactory.CreateDbContextAsync(ct);

        // The running total counts from the starting balance, and a balance check sets it from its
        // day on: a starting balance after a check would be added on top of what the check says.
        var firstCheck = await context.BalanceChecks.AsNoTracking().OrderBy(c => c.Date).Select(c => (DateOnly?)c.Date).FirstOrDefaultAsync(ct);
        if (firstCheck is { } checkDate && date > checkDate)
        {
            throw new UserErrorException(
                "You have a balance check on {0}. The starting balance comes first: date it on or before that day.",
                checkDate);
        }

        var balance = await FindAsync(context.StartingBalances, ct);
        if (balance is null)
        {
            balance = new StartingBalance();
            context.StartingBalances.Add(balance);
        }

        // Changed by hand it is in the main currency; left as it was, it keeps what it was converted from.
        if (balance.Amount != checkedAmount || balance.Date != date)
        {
            balance.SetOriginal(null, null);
        }

        balance.Amount = checkedAmount;
        balance.Date = date;
        await context.SaveChangesAsync(ct);
        return balance;
    }

    public async Task<bool> RemoveAsync(CancellationToken ct = default)
    {
        await Background.Hop();
        await using var context = await dbContextFactory.CreateDbContextAsync(ct);
        var all = await context.StartingBalances.ToListAsync(ct);
        if (all.Count == 0)
        {
            return false;
        }

        context.StartingBalances.RemoveRange(all);
        await context.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>
    /// The one starting balance. Only <see cref="SetAsync"/> writes them, and it keeps to one; should
    /// a second ever arrive (from sync), the first made is the one that counts.
    /// </summary>
    internal static Task<StartingBalance?> FindAsync(IQueryable<StartingBalance> balances, CancellationToken ct) =>
        balances.OrderBy(b => b.Id).FirstOrDefaultAsync(ct);
}
