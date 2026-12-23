using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Saldo.Core.Data;
using Saldo.Core.Diagnostics;
using Saldo.Core.Formatting;
using Saldo.Core.Safety;
using Saldo.Core.Services;
using Saldo.Presentation.Localization;
using Saldo.Presentation.Services;
using Saldo.Presentation.Startup;
using Saldo.Presentation.Tests.TestSupport;

namespace Saldo.Presentation.Tests;

/// <summary>
/// The start of an update (SaldoStartup.PrepareDatabaseAsync): the data is updated only after a
/// backup of it has been made and checked. Otherwise nothing changes, and the user is told so
/// and can try again or close Saldo. A daily backup that fails still lets Saldo start.
/// </summary>
public sealed class StartupUpdateGateTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "SaldoStartupGate_" + Guid.NewGuid());
    private readonly AppPathsOptions _paths;
    private readonly FakeDialogService _dialogs = new();
    private readonly FakeThemeService _theme = new();

    public StartupUpdateGateTests()
    {
        Directory.CreateDirectory(_directory);
        _paths = AppPathsOptions.In(_directory);
    }

    public void Dispose()
    {
        // The question is asked in the stored language (Dutch, in the golden databases).
        Loc.SetLanguage("en");
        SqliteConnection.ClearAllPools();
        Directory.Delete(_directory, recursive: true);
    }

    /// <summary>A golden database of <paramref name="version"/> as the data in use.</summary>
    private void UseGolden(string version) =>
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Golden", $"saldo-{version}.db"), _paths.DatabaseFilePath);

    private SaldoStartup Startup(IBackupService? backups = null)
    {
        var services = new ServiceCollection();
        services.AddSaldo(_paths, new FileLog(Path.Combine(_directory, "Logs")));
        services.AddSingleton<IDialogService>(_dialogs);
        services.AddSingleton<IPlatformService>(new FakePlatformService());
        services.AddSingleton<IThemeService>(_theme);
        if (backups is not null)
        {
            services.AddSingleton(backups);
        }

        return services.BuildServiceProvider().GetRequiredService<SaldoStartup>();
    }

    /// <summary>This build's last migration: what an update ends at.</summary>
    private static string Latest()
    {
        using var context = new SaldoDbContext(new DbContextOptionsBuilder<SaldoDbContext>().UseSqlite("Data Source=:memory:").Options);
        return context.Database.GetMigrations().Last();
    }

    private IReadOnlyList<string> Migrations()
    {
        SqliteConnection.ClearAllPools();
        return DatabaseInventory.Read(_paths.DatabaseFilePath).Migrations;
    }

    [Fact]
    public async Task A_good_backup_means_the_update_runs()
    {
        UseGolden("0.2.0");

        Assert.True(await Startup().PrepareDatabaseAsync());

        Assert.Equal(Latest(), Migrations()[^1]);
        Assert.Empty(_dialogs.Questions);
        Assert.Single(Directory.GetFiles(_paths.BackupsDirectory, "*_before-update.db"));
    }

    [Fact]
    public async Task No_backup_means_no_update_and_the_user_is_told()
    {
        UseGolden("0.2.0");
        var before = DatabaseInventory.Read(_paths.DatabaseFilePath);
        SqliteConnection.ClearAllPools();

        // The user closes Saldo.
        _dialogs.ConfirmAnswer = false;
        Assert.False(await Startup(new ScriptedBackups(StartupBackup.Failed)).PrepareDatabaseAsync());

        var question = Assert.Single(_dialogs.Questions);
        Assert.Equal(Loc.T("Saldo has not updated your data"), question.Title);
        Assert.Equal((Loc.T("Try again"), Loc.T("Close Saldo")), (question.ConfirmText, question.CancelText));
        // Asked in the user's own language and theme, read from their (unchanged) data.
        Assert.Contains("je gegevens zijn zoals ze waren", question.Message, StringComparison.Ordinal);
        Assert.Equal("nl", Loc.Current.Tag);
        Assert.Equal(AppTheme.Midnight, _theme.Current);

        SqliteConnection.ClearAllPools();
        var after = DatabaseInventory.Read(_paths.DatabaseFilePath);
        Assert.Equal(before.Migrations, after.Migrations);
        Assert.Empty(InventoryComparison.Compare(before, after));
        Assert.Empty(InventoryComparison.Compare(after, before));
    }

    [Fact]
    public async Task A_backup_folder_that_cannot_be_written_means_no_update()
    {
        UseGolden("0.1.0");
        File.WriteAllText(_paths.BackupsDirectory, "in the way");
        var before = File.ReadAllBytes(_paths.DatabaseFilePath);

        _dialogs.ConfirmAnswer = false;
        Assert.False(await Startup().PrepareDatabaseAsync());

        Assert.Single(_dialogs.Questions);
        SqliteConnection.ClearAllPools();
        Assert.Equal(before, File.ReadAllBytes(_paths.DatabaseFilePath));
        Assert.Equal(2, Migrations().Count);
    }

    [Fact]
    public async Task Try_again_makes_a_new_backup_and_updates_once_it_is_good()
    {
        UseGolden("0.2.0");
        var backups = new ScriptedBackups(StartupBackup.Failed, StartupBackup.Created);

        _dialogs.ConfirmAnswer = true;
        Assert.True(await Startup(backups).PrepareDatabaseAsync());

        Assert.Equal([true, true], backups.UpdatePending);
        Assert.Single(_dialogs.Questions);
        Assert.Equal(Latest(), Migrations()[^1]);
    }

    [Fact]
    public async Task A_failed_daily_backup_does_not_keep_Saldo_shut()
    {
        // 0.4.0 brought up to today's schema: no update, so only the daily backup is made, and it fails.
        UseGolden("0.4.0");
        using (var context = new SaldoDbContext(new DbContextOptionsBuilder<SaldoDbContext>().UseSqlite($"Data Source={_paths.DatabaseFilePath};Pooling=False").Options))
        {
            context.Database.Migrate();
        }

        Assert.True(await Startup(new ScriptedBackups(StartupBackup.Failed)).PrepareDatabaseAsync());
        Assert.Empty(_dialogs.Questions);
    }

    /// <summary>
    /// The real backup service, except that the startup backup gives the answers a test sets,
    /// one per start, and makes no file. "Created" here means made and checked.
    /// </summary>
    private sealed class ScriptedBackups(params StartupBackup[] answers) : IBackupService
    {
        private readonly Queue<StartupBackup> _answers = new(answers);

        public List<bool> UpdatePending { get; } = [];

        public Task<StartupBackup> BackUpAtStartupAsync(bool updatePending, CancellationToken ct = default)
        {
            UpdatePending.Add(updatePending);
            return Task.FromResult(_answers.Count > 1 ? _answers.Dequeue() : _answers.Peek());
        }

        public Task<bool> IsDatabaseFromNewerVersionAsync(CancellationToken ct = default) => Task.FromResult(false);

        public Task<string> CreateBackupAsync(BackupKind kind, CancellationToken ct = default) => throw new NotSupportedException();

        public Task<string> BackUpCheckedAsync(BackupKind kind, CancellationToken ct = default) => throw new NotSupportedException();

        public Task<IReadOnlyList<BackupInfo>> ListBackupsAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<BackupInfo>>([]);

        public Task<bool> IsDatabaseHealthyAsync(CancellationToken ct = default) => Task.FromResult(true);

        public Task<BackupCheck> CheckAsync(string path, CancellationToken ct = default) => throw new NotSupportedException();

        public Task RestoreAsync(string path, CancellationToken ct = default) => throw new NotSupportedException();

        public Task SaveCopyAsync(string destinationPath, CancellationToken ct = default) => throw new NotSupportedException();

        public Task SetDatabaseAsideAsync(CancellationToken ct = default) => throw new NotSupportedException();
    }
}
