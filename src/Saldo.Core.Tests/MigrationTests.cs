using Saldo.Core.Data;
using Saldo.Core.Entities;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Saldo.Core.Tests;

/// <summary>
/// The step from a version 0.1 database to this one, on data shaped like what 0.1 wrote. People
/// have 0.1 databases, so this migration has to carry them along rather than start over.
/// </summary>
public class MigrationTests : IDisposable
{
    private const string LastMigrationOf01 = "20261110095927_ValuationSubcategory";

    private readonly string _directory = Path.Combine(Path.GetTempPath(), "SaldoTests_" + Guid.NewGuid());
    private readonly string _connectionString;

    public MigrationTests()
    {
        Directory.CreateDirectory(_directory);
        _connectionString = $"Data Source={Path.Combine(_directory, "old.db")};Pooling=False";
    }

    public void Dispose()
    {
        Directory.Delete(_directory, recursive: true);
        GC.SuppressFinalize(this);
    }

    private SaldoDbContext NewContext() =>
        new(new DbContextOptionsBuilder<SaldoDbContext>().UseSqlite(_connectionString).Options);

    private async Task ExecuteAsync(string sql)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    /// <summary>A database as version 0.1 left it: its schema, and rows written the way it wrote them.</summary>
    private async Task CreateVersion01DatabaseAsync(bool useUncategorized)
    {
        await using (var context = NewContext())
        {
            await context.GetService<IMigrator>().MigrateAsync(LastMigrationOf01);
        }

        // Category 1 is the "Uncategorized" that InitialCreate inserts.
        await ExecuteAsync(
            """
            INSERT INTO Categories (Id, Name, PortfolioCategory, Color, IsArchived, CreatedUtc)
            VALUES (2, 'Investment', 1, '#00806B', 0, '2026-11-01 10:00:00'),
                   (3, 'Food', 0, '#D2600F', 0, '2026-11-01 10:00:00');
            INSERT INTO Subcategories (Id, Name, CategoryId, IsArchived, CreatedUtc)
            VALUES (1, 'Index fund', 2, 0, '2026-11-02 10:00:00');
            INSERT INTO Entries (Id, Date, Amount, Type, CategoryId, SubcategoryId, Description, IsOneTimeBigExpense, IsDeleted, CreatedUtc, ModifiedUtc)
            VALUES (1, '2026-01-01', '5000.0', 1, 2, 1, 'Opening balance', 0, 0, '2026-11-03 10:00:00', '2026-11-03 10:00:00'),
                   (2, '2026-02-01', '200.0', 1, 2, 1, 'Monthly', 0, 0, '2026-11-03 10:00:00', '2026-11-03 10:00:00'),
                   (3, '2026-02-02', '12.5', 1, 3, NULL, 'Opening balance', 0, 0, '2026-11-03 10:00:00', '2026-11-03 10:00:00');
            INSERT INTO PortfolioValuations (Id, CategoryId, SubcategoryId, Date, Value, CreatedUtc)
            VALUES (1, 2, 1, '2026-01-01', '5000.0', '2026-11-04 10:00:00'),
                   (2, 2, NULL, '2026-03-01', '100.0', '2026-11-04 10:00:00');
            """);

        if (useUncategorized)
        {
            await ExecuteAsync(
                """
                INSERT INTO Entries (Id, Date, Amount, Type, CategoryId, IsOneTimeBigExpense, IsDeleted, CreatedUtc, ModifiedUtc)
                VALUES (4, '2026-02-03', '1.0', 1, 1, 0, 0, '2026-11-03 10:00:00', '2026-11-03 10:00:00');
                """);
        }
    }

    [Fact]
    public async Task A_version_01_database_comes_along_with_everything_in_it()
    {
        await CreateVersion01DatabaseAsync(useUncategorized: false);

        await using var context = NewContext();
        await context.Database.MigrateAsync();

        var entries = await context.Entries.OrderBy(e => e.Id).ToListAsync();
        Assert.Equal([5000m, 200m, 12.5m], entries.Select(e => e.Amount));

        // Every row has an identity of its own, in the form EF Core reads back.
        var uids = entries.Select(e => e.Uid)
            .Concat(await context.Categories.Select(c => c.Uid).ToListAsync())
            .Concat(await context.Subcategories.Select(s => s.Uid).ToListAsync())
            .Concat(await context.PortfolioValuations.Select(v => v.Uid).ToListAsync())
            .ToList();
        Assert.DoesNotContain(Guid.Empty, uids);
        Assert.Equal(uids.Count, uids.Distinct().Count());
        Assert.All(uids, uid => Assert.Equal(4, uid.Version));

        // "Last changed" starts at "created" where 0.1 kept no such stamp.
        var category = await context.Categories.SingleAsync(c => c.Name == "Food");
        Assert.Equal(category.CreatedUtc, category.ModifiedUtc);
        Assert.NotEqual(default, (await context.PortfolioValuations.FirstAsync()).ModifiedUtc);
    }

    [Fact]
    public async Task What_01_booked_as_an_opening_balance_is_marked_as_one()
    {
        await CreateVersion01DatabaseAsync(useUncategorized: false);

        await using var context = NewContext();
        await context.Database.MigrateAsync();

        // Only the one on a portfolio holding: an ordinary entry that happens to be described
        // "Opening balance" is an ordinary entry.
        Assert.Equal([1], await context.Entries.Where(e => e.IsOpeningBalance).Select(e => e.Id).ToListAsync());
    }

    [Fact]
    public async Task Uncategorized_goes_where_it_was_never_used_and_stays_where_it_was()
    {
        await CreateVersion01DatabaseAsync(useUncategorized: false);
        await using (var context = NewContext())
        {
            await context.Database.MigrateAsync();
            Assert.DoesNotContain(await context.Categories.ToListAsync(), c => c.Name == "Uncategorized");
        }

        // A second database, where an entry uses it.
        File.Delete(Path.Combine(_directory, "old.db"));
        await CreateVersion01DatabaseAsync(useUncategorized: true);
        await using (var context = NewContext())
        {
            await context.Database.MigrateAsync();
            Assert.Contains(await context.Categories.ToListAsync(), c => c.Name == "Uncategorized");
            Assert.Equal(4, await context.Entries.CountAsync());
        }
    }

    [Fact]
    public async Task An_older_ledger_has_no_starting_balance_until_one_is_given()
    {
        await CreateVersion01DatabaseAsync(useUncategorized: false);
        await using (var context = NewContext())
        {
            await context.Database.MigrateAsync();
            Assert.Empty(context.StartingBalances);
        }

        // Its entries keep their running total, and a starting balance can be given now.
        var factory = new TestContextFactory(_connectionString);
        var clock = new TestSupport.FakeDateTimeProvider(new DateOnly(2026, 11, 18));
        var balances = new Services.StartingBalanceService(factory, clock);
        Assert.Null(await balances.GetAsync());
        Assert.Equal(new DateOnly(2026, 1, 31), await balances.SuggestDateAsync());

        var analytics = new Analytics.AnalyticsService(factory);
        var before = (await analytics.GetCumulativeAsync()).Closing;
        await balances.SetAsync(1000m, new DateOnly(2026, 1, 31));
        Assert.Equal(before + 1000m, (await analytics.GetCumulativeAsync()).Closing);
    }

    private sealed class TestContextFactory(string connectionString) : IDbContextFactory<SaldoDbContext>
    {
        public SaldoDbContext CreateDbContext() =>
            new(new DbContextOptionsBuilder<SaldoDbContext>().UseSqlite(connectionString).Options);
    }

    [Fact]
    public async Task The_model_and_the_migrations_agree()
    {
        // A change to an entity without a migration would only show up as a crash on a user's PC.
        await using var context = NewContext();
        await context.Database.MigrateAsync();

        Assert.False(context.Database.HasPendingModelChanges());
        context.Categories.Add(new Category { Name = "Food" });
        await context.SaveChangesAsync();
    }
}
