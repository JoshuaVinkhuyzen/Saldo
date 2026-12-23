using Saldo.Core.Data;
using Saldo.Core.Dtos;
using Saldo.Core.Enums;
using Saldo.Core.Services;
using Saldo.Core.Tests.TestSupport;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Saldo.Core.Tests;

public class BackupServiceTests : IDisposable
{
    private static readonly DateOnly Today = new(2026, 6, 15);

    private readonly string _tempDirectory;
    private readonly AppPathsOptions _paths;
    private readonly ServiceProvider _serviceProvider;
    private readonly FakeDateTimeProvider _clock = new(Today);
    private readonly IDbContextFactory<SaldoDbContext> _factory;
    private readonly BackupService _sut;

    public BackupServiceTests()
    {
        _tempDirectory = Path.Combine(Path.GetTempPath(), "SaldoTests_" + Guid.NewGuid());
        Directory.CreateDirectory(_tempDirectory);
        _paths = AppPathsOptions.In(_tempDirectory);

        // Pooled, as in the app: restoring has to cope with connections the pool keeps open.
        var services = new ServiceCollection();
        services.AddDbContextFactory<SaldoDbContext>(options => options.UseSqlite(_paths.ConnectionString));
        _serviceProvider = services.BuildServiceProvider();
        _factory = _serviceProvider.GetRequiredService<IDbContextFactory<SaldoDbContext>>();
        _sut = new BackupService(_factory, _paths, _clock);
    }

    public void Dispose()
    {
        _serviceProvider.Dispose();
        SqliteConnection.ClearAllPools();
        Directory.Delete(_tempDirectory, recursive: true);
        GC.SuppressFinalize(this);
    }

    private async Task SeedDatabaseAsync(decimal amount = 42.5m)
    {
        await using (var context = await _factory.CreateDbContextAsync())
        {
            await context.Database.MigrateAsync();
        }

        var categories = new CategoryService(_factory, _clock);
        var category = (await categories.GetActiveCategoriesAsync()).FirstOrDefault()
            ?? await categories.CreateCategoryAsync("Groceries");
        await new EntryService(_factory, _clock).AddEntryAsync(new EntryDraft
        {
            Date = Today,
            Amount = amount,
            Type = EntryType.Expense,
            CategoryId = category.Id,
        });
    }

    private async Task<List<decimal>> AmountsAsync()
    {
        var entries = await new EntryService(_factory, _clock).GetEntriesAsync(DateOnly.MinValue, DateOnly.MaxValue);
        return entries.Select(e => e.Amount).Order().ToList();
    }

    [Fact]
    public async Task CreateBackupAsync_WhenNoDatabaseExists_ReturnsEmpty()
    {
        Assert.Equal(string.Empty, await _sut.CreateBackupAsync(BackupKind.Manual));
        Assert.Equal(StartupBackup.NotNeeded, await _sut.BackUpAtStartupAsync(updatePending: false));
    }

    [Fact]
    public async Task CreateBackupAsync_ProducesRestorableCopyWithSeededData()
    {
        await SeedDatabaseAsync();

        var backupPath = await _sut.CreateBackupAsync(BackupKind.Manual);

        Assert.True(File.Exists(backupPath));
        Assert.Equal(BackupCheck.Usable, await _sut.CheckAsync(backupPath));

        var optionsBuilder = new DbContextOptionsBuilder<SaldoDbContext>().UseSqlite($"Data Source={backupPath};Pooling=False");
        await using var backupContext = new SaldoDbContext(optionsBuilder.Options);
        var entry = await backupContext.Entries.SingleAsync();
        Assert.Equal(42.5m, entry.Amount);
    }

    [Fact]
    public async Task BackUpAtStartupAsync_MakesOneBackupADay_HoweverOftenSaldoStarts()
    {
        await SeedDatabaseAsync();

        Assert.Equal(StartupBackup.Created, await _sut.BackUpAtStartupAsync(updatePending: false));
        for (var i = 0; i < 12; i++)
        {
            _clock.UtcNow = _clock.UtcNow.AddMinutes(1);
            Assert.Equal(StartupBackup.NotNeeded, await _sut.BackUpAtStartupAsync(updatePending: false));
        }

        var backup = Assert.Single(await _sut.ListBackupsAsync());
        Assert.Equal(BackupKind.Daily, backup.Kind);

        _clock.Today = Today.AddDays(1);
        _clock.UtcNow = Today.AddDays(1).ToDateTime(new TimeOnly(12, 0), DateTimeKind.Utc);
        Assert.Equal(StartupBackup.Created, await _sut.BackUpAtStartupAsync(updatePending: false));
        Assert.Equal(2, (await _sut.ListBackupsAsync()).Count);
    }

    [Fact]
    public async Task BackUpAtStartupAsync_AlwaysBacksUpBeforeAnUpdate()
    {
        await SeedDatabaseAsync();
        await _sut.BackUpAtStartupAsync(updatePending: false);
        _clock.UtcNow = _clock.UtcNow.AddMinutes(1);

        Assert.Equal(StartupBackup.Created, await _sut.BackUpAtStartupAsync(updatePending: true));

        Assert.Equal(
            [BackupKind.BeforeUpdate, BackupKind.Daily],
            (await _sut.ListBackupsAsync()).Select(b => b.Kind));
    }

    [Fact]
    public async Task DailyBackups_AreKeptForTenDays_AndOtherKindsAreNotPushedOutByThem()
    {
        await SeedDatabaseAsync();
        await _sut.CreateBackupAsync(BackupKind.Manual);

        for (var day = 1; day <= 14; day++)
        {
            _clock.Today = Today.AddDays(day);
            _clock.UtcNow = Today.AddDays(day).ToDateTime(new TimeOnly(9, 0), DateTimeKind.Utc);
            await _sut.BackUpAtStartupAsync(updatePending: false);
        }

        var backups = await _sut.ListBackupsAsync();
        Assert.Equal(BackupService.Retention(BackupKind.Daily), backups.Count(b => b.Kind == BackupKind.Daily));
        Assert.Single(backups, b => b.Kind == BackupKind.Manual);

        // Newest first, and the oldest daily ones are the ones that went.
        Assert.Equal(Today.AddDays(14), DateOnly.FromDateTime(backups[0].CreatedUtc));
        Assert.Equal(Today.AddDays(5), DateOnly.FromDateTime(backups.Last(b => b.Kind == BackupKind.Daily).CreatedUtc));
    }

    [Fact]
    public async Task ABackupFromVersion01_CountsAsADailyOne()
    {
        await SeedDatabaseAsync();
        Directory.CreateDirectory(_paths.BackupsDirectory);
        var legacy = Path.Combine(_paths.BackupsDirectory, "saldo_20261109_081500_pre-migration.db");
        File.Copy(await _sut.CreateBackupAsync(BackupKind.Manual), legacy);

        var listed = (await _sut.ListBackupsAsync()).Single(b => b.Path == legacy);

        Assert.Equal(BackupKind.Daily, listed.Kind);
        Assert.Equal(new DateTime(2026, 11, 9, 8, 15, 0, DateTimeKind.Utc), listed.CreatedUtc);
    }

    [Fact]
    public async Task RestoreAsync_PutsTheBackupBack_AndSetsTheCurrentDataAside()
    {
        await SeedDatabaseAsync(42.5m);
        var backup = await _sut.CreateBackupAsync(BackupKind.Manual);
        await SeedDatabaseAsync(7m);
        Assert.Equal([7m, 42.5m], await AmountsAsync());

        _clock.UtcNow = _clock.UtcNow.AddMinutes(5);
        await _sut.RestoreAsync(backup);

        Assert.Equal([42.5m], await AmountsAsync());

        // What was there before the restore can itself be restored.
        var aside = Assert.Single(await _sut.ListBackupsAsync(), b => b.Kind == BackupKind.BeforeRestore);
        _clock.UtcNow = _clock.UtcNow.AddMinutes(5);
        await _sut.RestoreAsync(aside.Path);
        Assert.Equal([7m, 42.5m], await AmountsAsync());
    }

    [Fact]
    public async Task RestoreAsync_RefusesAFileThatIsNotASaldoBackup()
    {
        await SeedDatabaseAsync();
        var garbage = Path.Combine(_tempDirectory, "notes.db");
        await File.WriteAllTextAsync(garbage, "this is not a database");

        var other = Path.Combine(_tempDirectory, "other.db");
        await using (var connection = new SqliteConnection($"Data Source={other};Pooling=False"))
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = "CREATE TABLE Things (Id INTEGER PRIMARY KEY)";
            await command.ExecuteNonQueryAsync();
        }

        Assert.Equal(BackupCheck.Unreadable, await _sut.CheckAsync(garbage));
        Assert.Equal(BackupCheck.Unreadable, await _sut.CheckAsync(Path.Combine(_tempDirectory, "missing.db")));
        Assert.Equal(BackupCheck.NotSaldo, await _sut.CheckAsync(other));

        await Assert.ThrowsAsync<UserErrorException>(() => _sut.RestoreAsync(garbage));
        await Assert.ThrowsAsync<UserErrorException>(() => _sut.RestoreAsync(other));
        Assert.Equal([42.5m], await AmountsAsync());
    }

    [Fact]
    public async Task ADatabaseFromANewerVersion_IsRecognised()
    {
        await SeedDatabaseAsync();
        var backup = await _sut.CreateBackupAsync(BackupKind.Manual);
        await using (var connection = new SqliteConnection($"Data Source={backup};Pooling=False"))
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = "INSERT INTO __EFMigrationsHistory (MigrationId, ProductVersion) VALUES ('29990101000000_FromTheFuture', '99.0')";
            await command.ExecuteNonQueryAsync();
        }

        Assert.Equal(BackupCheck.FromNewerVersion, await _sut.CheckAsync(backup));
    }

    [Fact]
    public async Task ADamagedDatabase_IsNotBackedUp_AndCanBeReplacedFromABackup()
    {
        await SeedDatabaseAsync();
        var backup = await _sut.CreateBackupAsync(BackupKind.Manual);
        Assert.True(await _sut.IsDatabaseHealthyAsync());

        // Scribble over the middle of the file, as a failing disk would.
        SqliteConnection.ClearAllPools();
        File.Delete(_paths.DatabaseFilePath + "-wal");
        File.Delete(_paths.DatabaseFilePath + "-shm");
        var bytes = await File.ReadAllBytesAsync(_paths.DatabaseFilePath);
        for (var i = 100; i < bytes.Length; i++)
        {
            bytes[i] = 0x5A;
        }

        await File.WriteAllBytesAsync(_paths.DatabaseFilePath, bytes);

        Assert.False(await _sut.IsDatabaseHealthyAsync());
        _clock.Today = Today.AddDays(1);
        _clock.UtcNow = Today.AddDays(1).ToDateTime(new TimeOnly(8, 0), DateTimeKind.Utc);
        Assert.Equal(StartupBackup.DatabaseDamaged, await _sut.BackUpAtStartupAsync(updatePending: false));
        Assert.Single(await _sut.ListBackupsAsync());

        await _sut.RestoreAsync(backup);

        Assert.True(await _sut.IsDatabaseHealthyAsync());
        Assert.Equal([42.5m], await AmountsAsync());
        Assert.Contains(await _sut.ListBackupsAsync(), b => b.Kind == BackupKind.Damaged);
    }

    [Fact]
    public async Task SaveCopyAsync_WritesAUsableCopyWhereAsked_ReplacingWhatWasThere()
    {
        await SeedDatabaseAsync();
        var destination = Path.Combine(_tempDirectory, "elsewhere", "my saldo copy.db");
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        await File.WriteAllTextAsync(destination, "an older file");

        await _sut.SaveCopyAsync(destination);

        Assert.Equal(BackupCheck.Usable, await _sut.CheckAsync(destination));
    }
}
