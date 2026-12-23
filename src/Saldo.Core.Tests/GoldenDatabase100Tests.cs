using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Saldo.Core.Data;
using Saldo.Core.Entities;
using Saldo.Core.Services;

namespace Saldo.Core.Tests;

/// <summary>
/// What only 1.0.0's golden database holds (Golden/README.md): amounts given in another currency, and
/// a balance check made of savings places. The value-for-value comparison of every table is in
/// <see cref="GoldenDatabaseTests"/>; this says the fixture really holds what it is meant to test, and
/// that today's code still reads it.
/// </summary>
public sealed class GoldenDatabase100Tests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "SaldoGolden100_" + Guid.NewGuid());
    private readonly string _path;

    public GoldenDatabase100Tests()
    {
        Directory.CreateDirectory(_directory);
        _path = Path.Combine(_directory, "saldo.db");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Golden", "saldo-1.0.0.db"), _path);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(_directory, recursive: true);
    }

    private async Task<SaldoDbContext> UpdatedAsync()
    {
        var context = new SaldoDbContext(new DbContextOptionsBuilder<SaldoDbContext>().UseSqlite($"Data Source={_path};Pooling=False").Options);
        await context.Database.MigrateAsync();
        return context;
    }

    [Fact]
    public async Task Its_amounts_given_in_another_currency_come_through()
    {
        await using var context = await UpdatedAsync();

        var entry = await context.Entries.SingleAsync(e => e.OriginalCurrency != null);
        Assert.Equal(("Museum in London", 46m, 40m, "GBP"), (entry.Description, entry.Amount, entry.OriginalAmount, entry.OriginalCurrency));

        var valuation = await context.PortfolioValuations.SingleAsync(v => v.OriginalCurrency != null);
        Assert.Equal((2610m, 2400m, "EUR"), (valuation.Value, valuation.OriginalAmount, valuation.OriginalCurrency));

        var check = await context.BalanceChecks.SingleAsync(c => c.OriginalCurrency != null);
        Assert.Equal((new DateOnly(2026, 8, 31), 18400m, 17250m, "EUR"), (check.Date, check.Amount, check.OriginalAmount, check.OriginalCurrency));
    }

    [Fact]
    public async Task Its_savings_places_come_through()
    {
        await using var context = await UpdatedAsync();

        var check = await context.BalanceChecks.SingleAsync(c => c.Places != null);
        Assert.Equal((new DateOnly(2026, 10, 31), 17796m), (check.Date, check.Amount));
        Assert.Equal(
            [("Bank", 17500m, null, null), ("Travel pocket", 46m, (decimal?)40m, "GBP"), ("Cash", 250m, null, null)],
            check.GetPlaces().Select(p => (p.Name, p.Amount, p.OriginalAmount, p.OriginalCurrency)));
    }

    [Fact]
    public async Task Its_vote_for_OneDrive_comes_through()
    {
        await using var context = await UpdatedAsync();

        var settings = await context.AppSettings.Where(s => s.Key.StartsWith("Votes.")).ToDictionaryAsync(s => s.Key, s => s.Value);
        Assert.Equal("00000000-0000-4000-8000-000000000100", settings[SettingKeys.OneDriveVoteId]);
        Assert.Equal("True", settings[SettingKeys.OneDriveVoted]);
    }
}
