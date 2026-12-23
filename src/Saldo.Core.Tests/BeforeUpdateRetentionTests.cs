using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Saldo.Core.Data;
using Saldo.Core.Safety;
using Saldo.Core.Services;
using Saldo.Core.Tests.TestSupport;

namespace Saldo.Core.Tests;

/// <summary>
/// An update that keeps failing must never cost the copy from before it. Each migration commits
/// on its own (MigrationTransactionTests), so a failed update can leave the data between versions,
/// and every retry makes a new before-update backup of that in-between data. Only three are kept,
/// but the newest copy of each schema is kept as well, so the one from before the first attempt stays.
/// </summary>
public sealed class BeforeUpdateRetentionTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "SaldoRetention_" + Guid.NewGuid());
    private readonly AppPathsOptions _paths;
    private readonly FakeDateTimeProvider _clock = new(new DateOnly(2026, 11, 21));
    private readonly Factory _factory;

    public BeforeUpdateRetentionTests()
    {
        Directory.CreateDirectory(_directory);
        _paths = AppPathsOptions.In(_directory);
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Golden", "saldo-0.1.0.db"), _paths.DatabaseFilePath);
        _factory = new Factory(_paths.ConnectionString + ";Pooling=False");
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(_directory, recursive: true);
    }

    private async Task PutInTheWayAsync(string sql)
    {
        await using var context = _factory.CreateDbContext();
        await context.Database.ExecuteSqlRawAsync(sql);
    }

    /// <summary>One start of Saldo, as SaldoStartup makes it: the checked backup, then the update, which fails.</summary>
    private async Task StartAndFailAsync()
    {
        _clock.UtcNow = _clock.UtcNow.AddMinutes(1);
        Assert.Equal(StartupBackup.Created, await new BackupService(_factory, _paths, _clock).BackUpAtStartupAsync(updatePending: true));

        await using var context = _factory.CreateDbContext();
        await Assert.ThrowsAsync<SqliteException>(() => context.Database.MigrateAsync());
    }

    private List<(string Path, string LastMigration)> BeforeUpdateBackups() =>
        Directory.GetFiles(_paths.BackupsDirectory, "*_before-update.db")
            .Order()
            .Select(path => (path, DatabaseInventory.Read(path).Migrations[^1]))
            .ToList();

    [Fact]
    public async Task An_update_that_fails_again_and_again_keeps_the_copy_from_before_it()
    {
        // The last migration fails; the two before it go through on the first attempt.
        await PutInTheWayAsync("CREATE TABLE StartingBalances (Anything INTEGER)");
        var original = DatabaseInventory.Read(_paths.DatabaseFilePath);

        for (var attempt = 0; attempt < 5; attempt++)
        {
            await StartAndFailAsync();
        }

        var backups = BeforeUpdateBackups();

        // The first one, from before any migration ran, as the data was then.
        var (path, lastMigration) = backups[0];
        Assert.Equal("20261110095927_ValuationSubcategory", lastMigration);
        Assert.Empty(InventoryComparison.Compare(original, DatabaseInventory.Read(path)));
        Assert.Empty(InventoryComparison.Compare(DatabaseInventory.Read(path), original));

        // And the three newest, of the data between versions.
        Assert.Equal(4, backups.Count);
        Assert.All(backups.Skip(1), b => Assert.Equal("20261118124351_DebtRate", b.LastMigration));
    }

    [Fact]
    public async Task Retries_that_change_nothing_still_keep_only_three()
    {
        // The first pending migration fails: nothing is ever applied, every copy is the same.
        await PutInTheWayAsync("CREATE INDEX IX_Subcategories_Uid ON Categories (Name)");

        for (var attempt = 0; attempt < 5; attempt++)
        {
            await StartAndFailAsync();
        }

        var backups = BeforeUpdateBackups();
        Assert.Equal(3, backups.Count);
        Assert.All(backups, b => Assert.Equal("20261110095927_ValuationSubcategory", b.LastMigration));
    }

    private sealed class Factory(string connectionString) : IDbContextFactory<SaldoDbContext>
    {
        public SaldoDbContext CreateDbContext() =>
            new(new DbContextOptionsBuilder<SaldoDbContext>().UseSqlite(connectionString).Options);
    }
}
