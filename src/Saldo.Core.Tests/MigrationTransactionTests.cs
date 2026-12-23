using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Saldo.Core.Data;
using Saldo.Core.Safety;

namespace Saldo.Core.Tests;

/// <summary>
/// What an update that fails part-way leaves behind (found 2026-11-21, EF Core 10 on SQLite):
/// <b>each migration runs in a transaction of its own</b>. One that fails is undone whole, so no
/// migration is ever half applied; but the ones before it stay applied, so the database is left
/// between versions: readable by this version (the next start updates the rest, after a new
/// checked backup), not by the version it came from. The backup made before the update is the
/// way back to that.
/// </summary>
public sealed class MigrationTransactionTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "SaldoMigrationTx_" + Guid.NewGuid());
    private readonly string _path;
    private readonly string _connectionString;

    public MigrationTransactionTests()
    {
        Directory.CreateDirectory(_directory);
        _path = Path.Combine(_directory, "saldo.db");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Golden", "saldo-0.1.0.db"), _path);
        _connectionString = $"Data Source={_path};Pooling=False";
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(_directory, recursive: true);
    }

    private async Task PutInTheWayAsync(string sql)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    private async Task MigrateAsync()
    {
        await using var context = new SaldoDbContext(new DbContextOptionsBuilder<SaldoDbContext>().UseSqlite(_connectionString).Options);
        await context.Database.MigrateAsync();
    }

    [Fact]
    public async Task A_migration_that_fails_part_way_is_undone_whole()
    {
        // SyncIdentity adds columns, fills them and removes "Uncategorized" before it makes this
        // index; an index of that name already there makes it fail near its end.
        await PutInTheWayAsync("CREATE INDEX IX_Subcategories_Uid ON Categories (Name)");
        var before = DatabaseInventory.Read(_path);

        await Assert.ThrowsAsync<SqliteException>(MigrateAsync);

        var after = DatabaseInventory.Read(_path);
        Assert.Equal(before.Migrations, after.Migrations);
        Assert.False(after.Table("Entries")!.Has("Uid"));
        Assert.Empty(InventoryComparison.Compare(before, after));
        Assert.Equal(before.Table("Categories")!.Count, after.Table("Categories")!.Count);
    }

    [Fact]
    public async Task The_migrations_before_a_failing_one_stay_applied()
    {
        await PutInTheWayAsync("CREATE TABLE StartingBalances (Anything INTEGER)");

        await Assert.ThrowsAsync<SqliteException>(MigrateAsync);

        var after = DatabaseInventory.Read(_path);
        Assert.Equal("20261118124351_DebtRate", after.Migrations[^1]);
        Assert.True(after.Table("Entries")!.Has("Uid"));
    }
}
