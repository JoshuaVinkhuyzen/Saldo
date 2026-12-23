using System.Globalization;
using Saldo.Core.Data;
using Saldo.Core.Diagnostics;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Saldo.Core.Services;

/// <summary>
/// Backups are whole copies of the database in the Backups folder, named
/// <c>saldo_&lt;UTC time&gt;_&lt;kind&gt;.db</c>. One is made on the first start of each day and before
/// every database update; a few of each kind are kept. Restoring swaps the database file, so it is
/// followed by a restart.
/// </summary>
public class BackupService(
    IDbContextFactory<SaldoDbContext> dbContextFactory,
    AppPathsOptions paths,
    IDateTimeProvider clock,
    ILog? log = null) : IBackupService
{
    private const string TimestampFormat = "yyyyMMdd_HHmmss";

    /// <summary>
    /// How many backups of each kind are kept. Daily ones cover the last ten days Saldo was used —
    /// ten restarts in one afternoon used to push every older backup out.
    /// </summary>
    public static int Retention(BackupKind kind) => kind switch
    {
        BackupKind.Daily => 10,
        BackupKind.Manual => 5,
        BackupKind.Damaged => 2,
        _ => 3,
    };

    private static string Suffix(BackupKind kind) => kind switch
    {
        BackupKind.BeforeUpdate => "before-update",
        BackupKind.BeforeRestore => "before-restore",
        BackupKind.Manual => "manual",
        BackupKind.Damaged => "damaged",
        BackupKind.BeforeSync => "before-sync",
        BackupKind.BeforeCurrency => "before-currency",
        _ => "daily",
    };

    public async Task<string> CreateBackupAsync(BackupKind kind, CancellationToken ct = default)
    {
        await Background.Hop();
        Directory.CreateDirectory(paths.BackupsDirectory);

        if (!File.Exists(paths.DatabaseFilePath))
        {
            return string.Empty;
        }

        var backupPath = NewBackupPath(kind);
        await VacuumIntoAsync(backupPath, ct);
        Prune();
        return backupPath;
    }

    /// <summary>
    /// The copy made before an update, and proof that it is a good one: it passes SQLite's
    /// integrity check when opened read-only, and holds as many rows in every table as the data
    /// in use. Without that proof there is no update. A copy that fails is deleted (it is no
    /// backup) and older ones are kept, so a failed attempt never pushes a good backup out.
    /// </summary>
    /// <returns>The backup's path; empty when there is no data yet.</returns>
    /// <exception cref="BackupNotGoodException">The copy could not be made, or is not a faithful copy.</exception>
    public Task<string> BackUpBeforeUpdateAsync(CancellationToken ct = default) => BackUpCheckedAsync(BackupKind.BeforeUpdate, ct);

    public async Task<string> BackUpCheckedAsync(BackupKind kind, CancellationToken ct = default)
    {
        await Background.Hop();
        if (!File.Exists(paths.DatabaseFilePath))
        {
            return string.Empty;
        }

        string backupPath;
        try
        {
            Directory.CreateDirectory(paths.BackupsDirectory);
            backupPath = NewBackupPath(kind);
            await VacuumIntoAsync(backupPath, ct);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SqliteException)
        {
            throw new BackupNotGoodException($"The {Suffix(kind)} backup could not be made.", ex);
        }

        if (await FindFaultAsync(backupPath, ct) is { } fault)
        {
            try
            {
                File.Delete(backupPath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                log?.Error("A backup that failed its check could not be deleted.", ex);
            }

            throw new BackupNotGoodException($"The {Suffix(kind)} backup failed its check: {fault}");
        }

        Prune();
        return backupPath;
    }

    /// <summary>
    /// Why the backup at <paramref name="backupPath"/> is not a faithful copy of the data in use,
    /// or null when it is: it must open read-only, pass <c>PRAGMA quick_check</c>, and have the
    /// same tables with the same number of rows in each.
    /// </summary>
    public virtual async Task<string?> FindFaultAsync(string backupPath, CancellationToken ct = default)
    {
        await Background.Hop();
        if (!File.Exists(backupPath))
        {
            return "it is not there";
        }

        try
        {
            await using var copy = OpenReadOnly(backupPath);
            await copy.OpenAsync(ct);
            if (!IsOk(await ReadColumnAsync(copy, "PRAGMA quick_check", ct)))
            {
                return "it fails SQLite's integrity check";
            }

            var copied = await CountRowsAsync(copy, ct);

            await using var context = await dbContextFactory.CreateDbContextAsync(ct);
            await context.Database.OpenConnectionAsync(ct);
            try
            {
                var live = await CountRowsAsync((SqliteConnection)context.Database.GetDbConnection(), ct);
                foreach (var (table, count) in live)
                {
                    if (!copied.TryGetValue(table, out var copiedCount))
                    {
                        return $"the table {table} is missing";
                    }

                    if (copiedCount != count)
                    {
                        return $"the table {table} holds {copiedCount} rows, not {count}";
                    }
                }
            }
            finally
            {
                await context.Database.CloseConnectionAsync();
            }

            return null;
        }
        catch (SqliteException ex)
        {
            return $"it cannot be read ({ex.SqliteErrorCode})";
        }
    }

    public async Task<StartupBackup> BackUpAtStartupAsync(bool updatePending, CancellationToken ct = default)
    {
        await Background.Hop();
        try
        {
            if (!File.Exists(paths.DatabaseFilePath))
            {
                return StartupBackup.NotNeeded;
            }

            if (!await IsDatabaseHealthyAsync(ct))
            {
                log?.Error("The database failed its integrity check; no backup was made.");
                return StartupBackup.DatabaseDamaged;
            }

            var today = clock.Today;
            var hasToday = (await ListBackupsAsync(ct))
                .Any(b => b.Kind != BackupKind.Damaged && DateOnly.FromDateTime(b.CreatedUtc.ToLocalTime()) == today);

            if (!updatePending && hasToday)
            {
                return StartupBackup.NotNeeded;
            }

            if (updatePending)
            {
                await BackUpBeforeUpdateAsync(ct);
            }
            else
            {
                await CreateBackupAsync(BackupKind.Daily, ct);
            }

            return StartupBackup.Created;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SqliteException or InvalidOperationException or BackupNotGoodException)
        {
            log?.Error("The startup backup could not be made.", ex);
            return StartupBackup.Failed;
        }
    }

    public async Task<IReadOnlyList<BackupInfo>> ListBackupsAsync(CancellationToken ct = default)
    {
        await Background.Hop();
        if (!Directory.Exists(paths.BackupsDirectory))
        {
            return [];
        }

        return new DirectoryInfo(paths.BackupsDirectory)
            .GetFiles("saldo_*.db")
            .Select(Describe)
            .OrderByDescending(b => b.CreatedUtc)
            .ToList();
    }

    public async Task<bool> IsDatabaseHealthyAsync(CancellationToken ct = default)
    {
        await Background.Hop();
        return !File.Exists(paths.DatabaseFilePath) || await QuickCheckLiveAsync(ct);
    }

    public async Task<BackupCheck> CheckAsync(string path, CancellationToken ct = default)
    {
        await Background.Hop();
        if (!File.Exists(path) || !await QuickCheckAsync(path, ct))
        {
            return BackupCheck.Unreadable;
        }

        try
        {
            await using var connection = OpenReadOnly(path);
            await connection.OpenAsync(ct);

            var tables = await ReadColumnAsync(connection, "SELECT name FROM sqlite_master WHERE type = 'table'", ct);
            if (!tables.Contains("Entries") || !tables.Contains("Categories") || !tables.Contains("__EFMigrationsHistory"))
            {
                return BackupCheck.NotSaldo;
            }

            // A database a later version has already changed has columns this one knows nothing of.
            await using var context = await dbContextFactory.CreateDbContextAsync(ct);
            var known = context.Database.GetMigrations().ToHashSet(StringComparer.Ordinal);
            var applied = await ReadColumnAsync(connection, "SELECT MigrationId FROM __EFMigrationsHistory", ct);
            return applied.All(known.Contains) ? BackupCheck.Usable : BackupCheck.FromNewerVersion;
        }
        catch (SqliteException)
        {
            return BackupCheck.Unreadable;
        }
    }

    public async Task RestoreAsync(string path, CancellationToken ct = default)
    {
        await Background.Hop();

        switch (await CheckAsync(path, ct))
        {
            case BackupCheck.Unreadable:
                throw new UserErrorException("That file can't be read as a Saldo backup. It may be damaged.");
            case BackupCheck.NotSaldo:
                throw new UserErrorException("That file is a database, but not one of Saldo's.");
            case BackupCheck.FromNewerVersion:
                throw new UserErrorException("That backup was made by a newer version of Saldo. Update Saldo first, then restore it.");
        }

        Directory.CreateDirectory(paths.BackupsDirectory);
        var source = Path.GetFullPath(path);

        // Set the current data aside first: restoring is itself something to be able to undo.
        if (File.Exists(paths.DatabaseFilePath))
        {
            if (await QuickCheckLiveAsync(ct))
            {
                await VacuumIntoAsync(NewBackupPath(BackupKind.BeforeRestore), ct);
            }
            else
            {
                // It cannot be read, so it cannot be vacuumed; keep the file as it is.
                File.Copy(paths.DatabaseFilePath, NewBackupPath(BackupKind.Damaged));
            }
        }

        // Let go of the file — pooled connections keep it open — then swap it. The write-ahead log
        // and its index belong to the old file and must not be replayed into the new one.
        SqliteConnection.ClearAllPools();
        try
        {
            File.Delete(paths.DatabaseFilePath + "-wal");
            File.Delete(paths.DatabaseFilePath + "-shm");
            File.Copy(source, paths.DatabaseFilePath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log?.Error("Restoring a backup failed while replacing the database file.", ex);
            throw new UserErrorException("The backup could not be put in place because the data file is in use. Close other copies of Saldo and try again.");
        }

        log?.Info($"Restored the backup {Path.GetFileName(source)}.");
        Prune();
    }

    public async Task SaveCopyAsync(string destinationPath, CancellationToken ct = default)
    {
        await Background.Hop();
        if (!File.Exists(paths.DatabaseFilePath))
        {
            throw new UserErrorException("There is no data to copy yet.");
        }

        try
        {
            // VACUUM INTO refuses to overwrite; the user already agreed to replace the file.
            File.Delete(destinationPath);
            await VacuumIntoAsync(destinationPath, ct);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SqliteException)
        {
            log?.Error("Saving a copy of the data failed.", ex);
            throw new UserErrorException("The copy could not be saved there. Choose another folder.");
        }
    }

    public async Task SetDatabaseAsideAsync(CancellationToken ct = default)
    {
        await Background.Hop();
        if (!File.Exists(paths.DatabaseFilePath))
        {
            return;
        }

        Directory.CreateDirectory(paths.BackupsDirectory);
        SqliteConnection.ClearAllPools();
        try
        {
            File.Move(paths.DatabaseFilePath, NewBackupPath(BackupKind.Damaged));
            File.Delete(paths.DatabaseFilePath + "-wal");
            File.Delete(paths.DatabaseFilePath + "-shm");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log?.Error("The damaged database could not be moved aside.", ex);
            throw new UserErrorException("The data file is in use and could not be set aside. Close other copies of Saldo and try again.");
        }

        log?.Info("The database was set aside as damaged; starting with empty data.");
    }

    public async Task<bool> IsDatabaseFromNewerVersionAsync(CancellationToken ct = default)
    {
        await Background.Hop();
        if (!File.Exists(paths.DatabaseFilePath))
        {
            return false;
        }

        await using var context = await dbContextFactory.CreateDbContextAsync(ct);
        var known = context.Database.GetMigrations().ToHashSet(StringComparer.Ordinal);
        var applied = await context.Database.GetAppliedMigrationsAsync(ct);
        return applied.Any(id => !known.Contains(id));
    }

    private string NewBackupPath(BackupKind kind)
    {
        var stamp = clock.UtcNow.ToString(TimestampFormat, CultureInfo.InvariantCulture);
        var path = Path.Combine(paths.BackupsDirectory, $"saldo_{stamp}_{Suffix(kind)}.db");

        // Two in the same second (a restore straight after a manual backup) must not collide.
        for (var n = 2; File.Exists(path); n++)
        {
            path = Path.Combine(paths.BackupsDirectory, $"saldo_{stamp}-{n}_{Suffix(kind)}.db");
        }

        return path;
    }

    private async Task VacuumIntoAsync(string backupPath, CancellationToken ct)
    {
        await using var context = await dbContextFactory.CreateDbContextAsync(ct);
        var connection = context.Database.GetDbConnection();
        await context.Database.OpenConnectionAsync(ct);
        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = "VACUUM INTO $backupPath";
            var parameter = command.CreateParameter();
            parameter.ParameterName = "$backupPath";
            parameter.Value = backupPath;
            command.Parameters.Add(parameter);
            await command.ExecuteNonQueryAsync(ct);
        }
        finally
        {
            await context.Database.CloseConnectionAsync();
        }
    }

    /// <summary>Deletes the oldest backups of each kind beyond what is kept.</summary>
    private void Prune()
    {
        if (!Directory.Exists(paths.BackupsDirectory))
        {
            return;
        }

        var backups = new DirectoryInfo(paths.BackupsDirectory).GetFiles("saldo_*.db").Select(Describe).ToList();
        foreach (var group in backups.GroupBy(b => b.Kind))
        {
            var newestFirst = group.OrderByDescending(b => b.CreatedUtc).ToList();
            var keep = newestFirst.Take(Retention(group.Key)).ToHashSet();

            // The copy from before an update is the only way back to the version it came from. An
            // update that keeps failing leaves the data between versions (each migration commits on
            // its own), and every retry makes a new copy, of that in-between data: three retries
            // would push the true one out. So the newest copy of each schema is kept as well.
            if (group.Key == BackupKind.BeforeUpdate)
            {
                keep.UnionWith(newestFirst.GroupBy(b => LastMigrationOf(b.Path)).Where(s => s.Key is not null).Select(s => s.First()));
            }

            foreach (var stale in newestFirst.Where(b => !keep.Contains(b)))
            {
                try
                {
                    File.Delete(stale.Path);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Open in another program; it will go next time.
                }
            }
        }
    }

    /// <summary>The last migration a backup had, which names its schema; null when it cannot be read.</summary>
    private static string? LastMigrationOf(string path)
    {
        try
        {
            using var connection = OpenReadOnly(path);
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT MAX(MigrationId) FROM \"__EFMigrationsHistory\"";
            return command.ExecuteScalar() as string;
        }
        catch (SqliteException)
        {
            return null;
        }
    }

    /// <summary>Reads a backup's time and kind back from its name: saldo_20261111_093000_daily.db.</summary>
    private static BackupInfo Describe(FileInfo file)
    {
        var parts = Path.GetFileNameWithoutExtension(file.Name).Split('_');
        var created = file.LastWriteTimeUtc;
        if (parts.Length >= 3
            && DateTime.TryParseExact(
                $"{parts[1]}_{parts[2].Split('-')[0]}",
                TimestampFormat,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out var stamped))
        {
            created = stamped;
        }

        var kind = (parts.Length >= 4 ? string.Join('_', parts.Skip(3)) : string.Empty) switch
        {
            "before-update" => BackupKind.BeforeUpdate,
            "before-restore" => BackupKind.BeforeRestore,
            "manual" => BackupKind.Manual,
            "damaged" => BackupKind.Damaged,
            "before-sync" => BackupKind.BeforeSync,
            "before-currency" => BackupKind.BeforeCurrency,

            // "daily", and the "pre-migration" backups versions before 0.2 made at every start.
            _ => BackupKind.Daily,
        };

        return new BackupInfo(file.FullName, created, file.Length, kind);
    }

    /// <summary>
    /// Opens a file that nothing is writing to — a backup — to look inside it. "immutable" tells
    /// SQLite so, which keeps it from creating a write-ahead log beside the backup just to read it.
    /// </summary>
    private static SqliteConnection OpenReadOnly(string path) => new(new SqliteConnectionStringBuilder
    {
        DataSource = new Uri(Path.GetFullPath(path)).AbsoluteUri + "?immutable=1",
        Mode = SqliteOpenMode.ReadOnly,

        // Not pooled, so the file is let go as soon as the check is done.
        Pooling = false,
    }.ToString());

    private static bool IsOk(HashSet<string> quickCheck) =>
        quickCheck.Count == 1 && string.Equals(quickCheck.First(), "ok", StringComparison.OrdinalIgnoreCase);

    /// <summary>SQLite's integrity check on a backup file.</summary>
    private static async Task<bool> QuickCheckAsync(string path, CancellationToken ct)
    {
        try
        {
            await using var connection = OpenReadOnly(path);
            await connection.OpenAsync(ct);
            return IsOk(await ReadColumnAsync(connection, "PRAGMA quick_check", ct));
        }
        catch (SqliteException)
        {
            return false;
        }
    }

    /// <summary>The same check on the database in use, through its own connection so its write-ahead log is seen.</summary>
    private async Task<bool> QuickCheckLiveAsync(CancellationToken ct)
    {
        try
        {
            await using var context = await dbContextFactory.CreateDbContextAsync(ct);
            await context.Database.OpenConnectionAsync(ct);
            try
            {
                return IsOk(await ReadColumnAsync((SqliteConnection)context.Database.GetDbConnection(), "PRAGMA quick_check", ct));
            }
            finally
            {
                await context.Database.CloseConnectionAsync();
            }
        }
        catch (SqliteException)
        {
            return false;
        }
    }

    /// <summary>Every table's row count, SQLite's own tables left out.</summary>
    private static async Task<Dictionary<string, long>> CountRowsAsync(SqliteConnection connection, CancellationToken ct)
    {
        var counts = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var table in await ReadColumnAsync(connection, "SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%'", ct))
        {
            await using var command = connection.CreateCommand();
            command.CommandText = $"SELECT COUNT(*) FROM \"{table.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";
            counts[table] = Convert.ToInt64(await command.ExecuteScalarAsync(ct), CultureInfo.InvariantCulture);
        }

        return counts;
    }

    private static async Task<HashSet<string>> ReadColumnAsync(SqliteConnection connection, string sql, CancellationToken ct)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        var values = new HashSet<string>(StringComparer.Ordinal);
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            values.Add(reader.GetString(0));
        }

        return values;
    }
}
