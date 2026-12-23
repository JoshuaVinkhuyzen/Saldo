namespace Saldo.Core.Services;

/// <summary>Why a backup was made. It decides how many of its kind are kept.</summary>
public enum BackupKind
{
    /// <summary>The first start of a day.</summary>
    Daily,

    /// <summary>Before a new version of Saldo changes the database.</summary>
    BeforeUpdate,

    /// <summary>The data as it was just before a backup was restored over it.</summary>
    BeforeRestore,

    /// <summary>Asked for by the user.</summary>
    Manual,

    /// <summary>A raw copy of a database that could not be read, kept before it is replaced.</summary>
    Damaged,

    /// <summary>Before this device's first sync with the cloud (0.5.0), checked as the one before an update is.</summary>
    BeforeSync,

    /// <summary>Before every amount is converted to another main currency (after 0.6.0), checked as the one before an update is.</summary>
    BeforeCurrency,
}

/// <summary>A backup file: where it is, when it was made (from its name, so copying it changes nothing), how big, and why.</summary>
public sealed record BackupInfo(string Path, DateTime CreatedUtc, long SizeBytes, BackupKind Kind)
{
    public string FileName => System.IO.Path.GetFileName(Path);
}

/// <summary>What the backup at startup did.</summary>
public enum StartupBackup
{
    /// <summary>There is no database yet, or today already has a backup.</summary>
    NotNeeded,

    Created,

    /// <summary>The database fails its integrity check. Nothing was backed up, so the good backups stay.</summary>
    DatabaseDamaged,

    /// <summary>The backup could not be written (disk full, folder not writable). The app can still start.</summary>
    Failed,
}

/// <summary>Whether a file can be restored.</summary>
public enum BackupCheck
{
    Usable,

    /// <summary>Missing, not a SQLite database, or one that fails its integrity check.</summary>
    Unreadable,

    /// <summary>A database, but not one of Saldo's.</summary>
    NotSaldo,

    /// <summary>Made by a newer version of Saldo than this one, which could not read it properly.</summary>
    FromNewerVersion,
}

public interface IBackupService
{
    /// <summary>Snapshots the current database to the Backups folder via VACUUM INTO. Returns the backup file path, or empty if there was no database yet to back up.</summary>
    Task<string> CreateBackupAsync(BackupKind kind, CancellationToken ct = default);

    /// <summary>
    /// The backup made when Saldo starts: one a day, and always one before a database update, but
    /// never of a database that fails its integrity check — that would push the good backups out.
    /// Never throws: a backup that cannot be made must not keep the app from starting.
    /// </summary>
    Task<StartupBackup> BackUpAtStartupAsync(bool updatePending, CancellationToken ct = default);

    /// <summary>
    /// A backup that is proven good: it opens read-only, passes SQLite's integrity check, and holds
    /// as many rows in every table as the data in use. A copy that fails is deleted and older ones
    /// are kept. Returns its path; empty when there is no data yet.
    /// </summary>
    /// <exception cref="BackupNotGoodException">The copy could not be made, or is not a faithful copy.</exception>
    Task<string> BackUpCheckedAsync(BackupKind kind, CancellationToken ct = default);

    /// <summary>Every backup in the Backups folder, newest first.</summary>
    Task<IReadOnlyList<BackupInfo>> ListBackupsAsync(CancellationToken ct = default);

    /// <summary>Whether the current database passes SQLite's integrity check. True when there is none yet.</summary>
    Task<bool> IsDatabaseHealthyAsync(CancellationToken ct = default);

    /// <summary>Whether a file — a backup, or a copy from somewhere else — can be restored.</summary>
    Task<BackupCheck> CheckAsync(string path, CancellationToken ct = default);

    /// <summary>
    /// Replaces the database with <paramref name="path"/>, after setting the current one aside as a
    /// <see cref="BackupKind.BeforeRestore"/> backup (or a raw <see cref="BackupKind.Damaged"/> copy
    /// when it cannot be read). Nothing else may be using the database: the caller restarts the
    /// app afterwards, which also brings an older backup up to date. Throws
    /// <see cref="UserErrorException"/> when the file cannot be used.
    /// </summary>
    Task RestoreAsync(string path, CancellationToken ct = default);

    /// <summary>Writes a copy of the current database to a file the user chose, for keeping somewhere else.</summary>
    Task SaveCopyAsync(string destinationPath, CancellationToken ct = default);

    /// <summary>
    /// Takes a database that cannot be opened out of the way, keeping it as a
    /// <see cref="BackupKind.Damaged"/> copy, so the app can start again with empty data. The last
    /// resort when there is no backup to restore.
    /// </summary>
    Task SetDatabaseAsideAsync(CancellationToken ct = default);

    /// <summary>
    /// Whether the database was last changed by a newer version of Saldo than this one — which
    /// this version could only misread. False when there is no database yet.
    /// </summary>
    Task<bool> IsDatabaseFromNewerVersionAsync(CancellationToken ct = default);
}
