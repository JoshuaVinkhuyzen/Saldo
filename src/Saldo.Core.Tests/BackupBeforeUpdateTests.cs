using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Saldo.Core.Data;
using Saldo.Core.Safety;
using Saldo.Core.Services;
using Saldo.Core.Tests.TestSupport;

namespace Saldo.Core.Tests;

/// <summary>
/// The copy made before an update is opened read-only, passes SQLite's integrity check and
/// holds every table's rows, or it does not count: no update follows (see SaldoStartup).
/// </summary>
public sealed class BackupBeforeUpdateTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "SaldoBackupGate_" + Guid.NewGuid());
    private readonly AppPathsOptions _paths;
    private readonly FakeDateTimeProvider _clock = new(new DateOnly(2026, 11, 21));
    private readonly Factory _factory;

    public BackupBeforeUpdateTests()
    {
        Directory.CreateDirectory(_directory);
        _paths = AppPathsOptions.In(_directory);

        // A 0.2.0 database: two migrations behind, so an update is pending.
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Golden", "saldo-0.2.0.db"), _paths.DatabaseFilePath);
        _factory = new Factory(_paths.ConnectionString + ";Pooling=False");
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(_directory, recursive: true);
    }

    private BackupService Backups() => new(_factory, _paths, _clock);

    private string[] BackupFiles() =>
        Directory.Exists(_paths.BackupsDirectory) ? Directory.GetFiles(_paths.BackupsDirectory, "saldo_*.db") : [];

    [Fact]
    public async Task A_good_copy_is_made_checked_and_kept()
    {
        Assert.Equal(StartupBackup.Created, await Backups().BackUpAtStartupAsync(updatePending: true));

        var backup = Assert.Single(BackupFiles());
        Assert.EndsWith("_before-update.db", backup, StringComparison.Ordinal);
        Assert.Null(await Backups().FindFaultAsync(backup));

        // Value for value the same as the data it was made from.
        Assert.Empty(InventoryComparison.Compare(DatabaseInventory.Read(_paths.DatabaseFilePath), DatabaseInventory.Read(backup)));
    }

    [Fact]
    public async Task No_copy_can_be_made_when_the_backup_folder_cannot_be_written()
    {
        // A file where the folder should be: nothing can be written into it.
        File.WriteAllText(_paths.BackupsDirectory, "in the way");
        var before = File.ReadAllBytes(_paths.DatabaseFilePath);

        Assert.Equal(StartupBackup.Failed, await Backups().BackUpAtStartupAsync(updatePending: true));
        await Assert.ThrowsAsync<BackupNotGoodException>(() => Backups().BackUpBeforeUpdateAsync());
        Assert.Equal(before, File.ReadAllBytes(_paths.DatabaseFilePath));
    }

    [Fact]
    public async Task A_copy_missing_rows_or_garbled_is_not_good()
    {
        var backup = await Backups().BackUpBeforeUpdateAsync();

        var shortCopy = Path.Combine(_directory, "short.db");
        File.Copy(backup, shortCopy);
        await using (var connection = new SqliteConnection($"Data Source={shortCopy};Pooling=False"))
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = "DELETE FROM PortfolioValuations WHERE Id = (SELECT MAX(Id) FROM PortfolioValuations)";
            await command.ExecuteNonQueryAsync();
        }

        Assert.Equal("the table PortfolioValuations holds 6 rows, not 7", await Backups().FindFaultAsync(shortCopy));

        var garbled = Path.Combine(_directory, "garbled.db");
        var bytes = File.ReadAllBytes(backup);
        for (var i = 4096; i < bytes.Length; i += 7)
        {
            bytes[i] ^= 0x5A;
        }

        File.WriteAllBytes(garbled, bytes);
        Assert.NotNull(await Backups().FindFaultAsync(garbled));
        Assert.NotNull(await Backups().FindFaultAsync(Path.Combine(_directory, "missing.db")));
    }

    [Fact]
    public async Task A_copy_that_fails_its_check_is_deleted_and_the_good_ones_before_it_stay()
    {
        // Three good ones from earlier attempts, then one that fails.
        var earlier = new List<string>();
        for (var i = 0; i < 3; i++)
        {
            _clock.UtcNow = _clock.UtcNow.AddMinutes(1);
            earlier.Add(await Backups().BackUpBeforeUpdateAsync());
        }

        _clock.UtcNow = _clock.UtcNow.AddMinutes(1);
        var failing = new FailingCheck(_factory, _paths, _clock);
        Assert.Equal(StartupBackup.Failed, await failing.BackUpAtStartupAsync(updatePending: true));

        Assert.Equal(earlier.Order(), BackupFiles().Order());
    }

    [Fact]
    public async Task A_daily_backup_is_made_as_before()
    {
        Assert.Equal(StartupBackup.Created, await Backups().BackUpAtStartupAsync(updatePending: false));
        Assert.EndsWith("_daily.db", Assert.Single(BackupFiles()), StringComparison.Ordinal);
    }

    private sealed class FailingCheck(IDbContextFactory<SaldoDbContext> factory, AppPathsOptions paths, IDateTimeProvider clock)
        : BackupService(factory, paths, clock)
    {
        public override Task<string?> FindFaultAsync(string backupPath, CancellationToken ct = default) =>
            Task.FromResult<string?>("made to fail");
    }

    private sealed class Factory(string connectionString) : IDbContextFactory<SaldoDbContext>
    {
        public SaldoDbContext CreateDbContext() =>
            new(new DbContextOptionsBuilder<SaldoDbContext>().UseSqlite(connectionString).Options);
    }
}
