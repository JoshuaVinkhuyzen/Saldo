using Microsoft.EntityFrameworkCore;
using Saldo.Core.Data;
using Saldo.Core.Entities;
using Saldo.Core.Formatting;
using Saldo.Core.Rates;

namespace Saldo.Core.Services;

/// <summary>
/// Changes the main currency and converts every stored amount to it: each at its own day's rate, so
/// a month's figures stay what they were worth that month. What an amount was before stays beside
/// it (<see cref="IConvertedAmount"/>), so changing back gives exactly the amounts there were.
/// </summary>
public sealed class CurrencyChangeService(IDbContextFactory<SaldoDbContext> dbContextFactory, IBackupService backups, IExchangeRates rates, IDateTimeProvider clock)
{
    /// <summary>Whether there is any amount to convert.</summary>
    public async Task<bool> HasAmountsAsync(CancellationToken ct = default)
    {
        await Background.Hop();
        await using var context = await dbContextFactory.CreateDbContextAsync(ct);
        return await context.Entries.IgnoreQueryFilters().AnyAsync(ct)
            || await context.PortfolioValuations.AnyAsync(ct)
            || await context.StartingBalances.AnyAsync(ct)
            || await context.BalanceChecks.AnyAsync(ct);
    }

    /// <summary>
    /// Converts everything from <paramref name="from"/> to <paramref name="to"/>, and makes that the
    /// stored main currency, in one transaction after a checked backup: all of it happens, or none.
    /// </summary>
    /// <returns>How many amounts were converted.</returns>
    /// <exception cref="UserErrorException">There is no rate for some amount, or no backup could be made. Nothing changed.</exception>
    public async Task<int> ConvertAsync(string from, string to, CancellationToken ct = default)
    {
        await Background.Hop();
        var target = Currencies.FindByCode(to) ?? throw new UserErrorException("Choose a currency from the list.");

        // Fetched before anything is read, so nothing waits for the network with the data held.
        Usable(await rates.GetAsync(from, to, clock.Today, ct), from, clock.Today);
        try
        {
            await backups.BackUpCheckedAsync(BackupKind.BeforeCurrency, ct);
        }
        catch (BackupNotGoodException)
        {
            throw new UserErrorException("Saldo could not make a backup first, so nothing was converted.");
        }

        await using var context = await dbContextFactory.CreateDbContextAsync(ct);
        await using var transaction = await context.Database.BeginTransactionAsync(ct);

        // A balance check made of places is converted place by place, and is their sum again.
        var checks = await context.BalanceChecks.ToListAsync(ct);
        var places = checks.Select(c => (Check: c, Places: c.GetPlaces())).Where(c => c.Places.Count > 0).ToList();
        List<IConvertedAmount> rows =
        [
            .. await context.Entries.IgnoreQueryFilters().ToListAsync(ct),
            .. await context.PortfolioValuations.ToListAsync(ct),
            .. await context.StartingBalances.ToListAsync(ct),
            .. checks.Except(places.Select(p => p.Check)),
            .. places.SelectMany(p => p.Places),
        ];

        // Both ways to a row's new amount: from what it was given as, and from the main currency
        // where that one has no published rate (it was typed by hand).
        var questions = rows
            .SelectMany(r => new[] { new RateQuestion(from, r.Date), new RateQuestion(r.OriginalCurrency ?? from, r.Date) })
            .Where(q => q.From != to)
            .ToHashSet();
        var answers = await rates.GetManyAsync(to, questions, ct);

        foreach (var row in rows)
        {
            Convert(row, from, to, answers);
        }

        foreach (var (check, its) in places)
        {
            if (its.Sum(p => p.Amount) > Money.Largest)
            {
                throw new UserErrorException("An amount on {0} would become too large for Saldo, so nothing was converted.", check.Date);
            }

            check.SetPlaces(its);
        }

        await SetAsync(context, SettingKeys.CurrencyCode, target.Code, ct);
        await SetAsync(context, SettingKeys.CurrencySymbol, target.Symbol, ct);
        await context.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return rows.Count;
    }

    private static void Convert(IConvertedAmount row, string from, string to, IReadOnlyDictionary<RateQuestion, RateResult> answers)
    {
        var (currency, amount) = row is { OriginalCurrency: { } original, OriginalAmount: { } given } ? (original, given) : (from, row.MainAmount);
        if (currency == to)
        {
            // It was given in this currency to begin with: exactly that again.
            row.MainAmount = amount;
            row.OriginalAmount = null;
            row.OriginalCurrency = null;
            return;
        }

        var answer = answers[new RateQuestion(currency, row.Date)];
        var converted = currency != from && answer.Outcome == RateOutcome.NotPublished
            ? row.MainAmount * Usable(answers[new RateQuestion(from, row.Date)], from, row.Date)
            : amount * Usable(answer, currency, row.Date);
        if (converted > Money.Largest)
        {
            throw new UserErrorException("An amount on {0} would become too large for Saldo, so nothing was converted.", row.Date);
        }

        // Never to nothing: an entry of zero is not one Saldo can keep.
        row.MainAmount = amount > 0m ? Math.Max(Money.Round(converted), 0.01m) : 0m;
        row.OriginalAmount = amount;
        row.OriginalCurrency = currency;
    }

    private static decimal Usable(RateResult result, string currency, DateOnly date) => result switch
    {
        { Outcome: RateOutcome.Found, IsOld: false } => result.Rate,
        { Outcome: RateOutcome.NotPublished } => throw new UserErrorException("There is no exchange rate for {0} on {1}, so nothing was converted.", currency, date),
        _ => throw new UserErrorException("Saldo could not get the exchange rates, so nothing was converted. Try again when you are online."),
    };

    private static async Task SetAsync(SaldoDbContext context, string key, string value, CancellationToken ct)
    {
        if (await context.AppSettings.FirstOrDefaultAsync(s => s.Key == key, ct) is { } setting)
        {
            setting.Value = value;
        }
        else
        {
            context.AppSettings.Add(new AppSetting { Key = key, Value = value });
        }
    }
}
