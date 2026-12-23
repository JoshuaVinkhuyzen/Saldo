using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Saldo.Core.Data;
using Saldo.Core.Safety;
using Saldo.Core.Services;

namespace Saldo.Core.Tests;

/// <summary>
/// What only 0.5.0's golden database holds (Golden/README.md): its import batches, its sync state
/// with an open and a put-back conflict, its balance checks, and its new settings. Each must still
/// be there after today's update, as it was. The value-for-value comparison of every table is in
/// <see cref="GoldenDatabaseTests"/>; this says the fixture really holds what it is meant to test.
/// </summary>
public sealed class GoldenDatabase050Tests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "SaldoGolden050_" + Guid.NewGuid());
    private readonly string _path;

    public GoldenDatabase050Tests()
    {
        Directory.CreateDirectory(_directory);
        _path = Path.Combine(_directory, "saldo.db");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Golden", "saldo-0.5.0.db"), _path);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(_directory, recursive: true);
    }

    private async Task<DatabaseInventory> UpdatedAsync()
    {
        await using (var context = new SaldoDbContext(new DbContextOptionsBuilder<SaldoDbContext>().UseSqlite($"Data Source={_path};Pooling=False").Options))
        {
            await context.Database.MigrateAsync();
        }

        return DatabaseInventory.Read(_path);
    }

    private static IEnumerable<IReadOnlyDictionary<string, string?>> Rows(DatabaseInventory inventory, string table) =>
        inventory.Table(table)?.Rows.Values ?? throw new Xunit.Sdk.XunitException($"{table} is missing");

    [Fact]
    public async Task Its_balance_checks_come_through_the_one_replaced_and_the_one_removed_too()
    {
        var after = await UpdatedAsync();

        var checks = Rows(after, "BalanceChecks").Select(r => (r["Date"], r["Amount"])).ToList();
        Assert.Equal([("2025-06-30", "2480.0"), ("2026-03-31", "15000.0"), ("2026-07-31", "18025.5")], checks);

        // The replaced one was changed after it was made; the removed one left its note.
        var replaced = Rows(after, "BalanceChecks").Single(r => r["Date"] == "2026-07-31");
        Assert.True(string.CompareOrdinal(replaced["ModifiedUtc"], replaced["CreatedUtc"]) > 0);
        Assert.Contains(Rows(after, "DeletedRecords"), r => r["Kind"] == "BalanceChecks");

        var figures = InventoryFigures.FromRows(after, GoldenDatabaseTests.AsOf);
        Assert.Equal(3, figures.BalanceChecks);
        Assert.Equal((new DateOnly(2026, 7, 31), 18025.50m), figures.LatestCheck);
        Assert.Equal(20995.30m, figures.RunningTotal);
    }

    [Fact]
    public async Task Its_two_import_batches_come_through_with_their_rows_and_a_setting_before()
    {
        var after = await UpdatedAsync();

        Assert.Equal(["bank.csv", "other-export.zip"], Rows(after, "ImportBatches").Select(r => r["FileName"]).Order());
        var setting = Assert.Single(Rows(after, "ImportedRows"), r => r["Table"] == "AppSettings");
        Assert.Equal((SettingKeys.SavingsRate, "3.1"), (setting["RowKey"], setting["Value"]));
        Assert.EndsWith("|2.25", setting["PreviousValue"], StringComparison.Ordinal);

        // Both within the 30 days an import can be undone, counted from the fixture's own "today".
        Assert.All(Rows(after, "ImportBatches"), r => Assert.StartsWith("2026-11-26", r["ImportedUtc"], StringComparison.Ordinal));
    }

    [Fact]
    public async Task Its_sync_state_comes_through_with_one_open_and_one_put_back_conflict()
    {
        var after = await UpdatedAsync();

        Assert.Single(Rows(after, "SyncStates"));
        Assert.Single(Rows(after, "SyncDevices"));
        Assert.True(after.Table("SyncRows")!.Count > 100);
        Assert.Equal(["0", "1"], Rows(after, "SyncConflicts").Select(r => r["Status"]).Order()); // Open, PutBack
    }

    [Fact]
    public async Task Its_new_settings_come_through()
    {
        var settings = (await UpdatedAsync()).Settings;

        Assert.Equal("Sunday", settings[SettingKeys.FirstDayOfWeek]);
        Assert.Equal("Landscape", settings[SettingKeys.ScreenRotation]);
        Assert.Equal("Device", settings[SettingKeys.BackupDestination]);
        Assert.Equal("False", settings[SettingKeys.CheckForUpdates]);
        Assert.Equal("0.6.0", settings[SettingKeys.SkippedUpdate]);
    }
}
