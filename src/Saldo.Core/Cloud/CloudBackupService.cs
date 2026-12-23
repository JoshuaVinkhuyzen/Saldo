using System.Globalization;
using System.Security.Cryptography;
using Saldo.Core.Cloud.WebDav;
using Saldo.Core.Data;
using Saldo.Core.Diagnostics;
using Saldo.Core.Services;

namespace Saldo.Core.Cloud;

/// <summary>A backup in the cloud, with when it was made (from its name).</summary>
public sealed record CloudBackup(CloudFile File, DateTime CreatedUtc)
{
    public string Name => File.Name;
}

/// <summary>Where this device stands with the cloud, for Settings to show.</summary>
public sealed record CloudStatus(
    bool IsAvailable,
    bool IsConnected,
    string? Account,
    bool HasPassphrase,
    DateTime? LastBackupUtc,
    DateTime? LastCheckedUtc,
    int? BackupsKept,
    CloudIssue? Issue);

/// <summary>Whether the cloud already has a passphrase (set on another device, or here before) or needs a new one.</summary>
public enum PassphraseSetup
{
    /// <summary>Nothing of Saldo's in the cloud yet: choose a passphrase.</summary>
    New,

    /// <summary>Saldo's files are there already: type the passphrase they were made with.</summary>
    Existing,
}

/// <summary>What a backup to the cloud did.</summary>
public enum CloudBackupOutcome
{
    Uploaded,

    /// <summary>Nothing changed since the last one, so nothing was sent.</summary>
    Unchanged,

    /// <summary>Not tried: not connected, no passphrase on this device, or not due yet.</summary>
    Skipped,

    /// <summary>Tried and failed; <see cref="CloudStatus.Issue"/> says why. The local data is untouched either way.</summary>
    Failed,
}

/// <summary>
/// The encrypted backup to the cloud (0.5.0): a checked snapshot of the database, locked with the
/// key from the user's passphrase, put in Saldo's folder in storage the user owns, and back again.
/// <list type="bullet">
/// <item><b>The local data is never touched by a backup</b>: the snapshot is the local backups'
/// own <c>VACUUM INTO</c> with its <c>quick_check</c>, and a failure is logged and kept in
/// <see cref="CloudState"/> for Settings to mention quietly.</item>
/// <item><b>Restore</b> downloads, decrypts and checks, then hands over to the local restore
/// (<see cref="IBackupService.RestoreAsync"/>: the current data set aside first, the app restarted after).</item>
/// <item>The passphrase check file in the folder says which passphrase is current, so a new
/// device can tell a wrong passphrase at once, and a device whose passphrase was changed elsewhere
/// stops backing up with the old one.</item>
/// </list>
/// One operation at a time: the daily timer and a button never overlap.
/// </summary>
public sealed class CloudBackupService
{
    /// <summary>A file holding nothing but proof of the current passphrase.</summary>
    public const string CheckFileName = "Saldo passphrase check.saldo";

    /// <summary>A day, give or take: a backup is due once this long has passed since the last.</summary>
    public static readonly TimeSpan DueAfter = TimeSpan.FromHours(20);

    /// <summary>The newest this many backups are kept…</summary>
    public const int KeepNewest = 10;

    /// <summary>…and the newest of each of this many months, so a mistake found late can still be undone.</summary>
    public const int KeepMonths = 12;

    private const string NamePrefix = "Saldo backup ";
    private const string NameFormat = "yyyy-MM-dd HH.mm.ss";
    private const string NameSuffix = " UTC.saldo";

    private readonly IReadOnlyList<ICloudConnector> _connectors;
    private readonly IBackupService _backups;
    private readonly SecretStore _secrets;
    private readonly IDateTimeProvider _clock;
    private readonly ILog _log;
    private readonly string _statePath;
    private readonly string _tempFolder;
    private readonly SemaphoreSlim _one = new(1, 1);
    private CloudState _state;

    public CloudBackupService(ICloudConnector connector, IBackupService backups, SecretStore secrets, AppPathsOptions paths, IDateTimeProvider clock, ILog log)
        : this([connector], backups, secrets, paths, clock, log)
    {
    }

    /// <param name="connectors">The places a copy can go, one of them in use at a time: the one <see cref="CloudState.Connector"/> names, or the first until one is chosen.</param>
    public CloudBackupService(IReadOnlyList<ICloudConnector> connectors, IBackupService backups, SecretStore secrets, AppPathsOptions paths, IDateTimeProvider clock, ILog log)
    {
        _connectors = connectors;
        _backups = backups;
        _secrets = secrets;
        _clock = clock;
        _log = log;
        var folder = Path.Combine(paths.DataDirectory, "Cloud");
        _statePath = Path.Combine(folder, "state.json");
        _tempFolder = Path.Combine(folder, "Temp");
        _state = CloudState.Load(_statePath, log);
    }

    /// <summary>How hard a new passphrase is stretched; tests lower it for speed.</summary>
    public int KeyIterations { get; init; } = CloudKey.DefaultIterations;

    /// <summary>Raised (on any thread) whenever <see cref="Status"/> may have changed.</summary>
    public event EventHandler? Changed;

    /// <summary>The place in use, or the first when none is connected.</summary>
    private ICloudConnector Connector => _connectors.FirstOrDefault(c => c.Id == _state.Connector) ?? _connectors[0];

    /// <summary>Which connector is in use: "GoogleDrive", "WebDav" (the user's own server), or "Folder" for the test folder.</summary>
    public string ConnectorId => Connector.Id;

    /// <summary>Whether the first place (Google Drive, or the test folder) can be signed in to in this build.</summary>
    public bool OffersSignIn => _connectors[0].IsAvailable && CloudCipher.IsSupported;

    /// <summary>The user's own server; null where it isn't wired in.</summary>
    public WebDavConnector? Server => CloudCipher.IsSupported ? _connectors.OfType<WebDavConnector>().FirstOrDefault() : null;

    public CloudStatus Status => new(
        IsAvailable,
        IsConnected,
        IsConnected ? _state.Account : null,
        IsConnected && StoredKey() is not null,
        _state.LastBackupUtc,
        _state.LastCheckedUtc,
        _state.BackupsKept,
        IsConnected ? _state.Issue : null);

    /// <summary>Some place can be used in this build, and this device can encrypt.</summary>
    public bool IsAvailable => _connectors.Any(c => c.IsAvailable) && CloudCipher.IsSupported;

    private bool IsConnected => CloudCipher.IsSupported && Connector is { IsAvailable: true } connector && _state.Connector == connector.Id && connector.IsSignedIn;

    /// <summary>The name a backup made at <paramref name="utc"/> is given.</summary>
    public static string BackupName(DateTime utc) =>
        NamePrefix + utc.ToString(NameFormat, CultureInfo.InvariantCulture) + NameSuffix;

    /// <summary>When a backup of that name was made; null when the name is not a backup's.</summary>
    public static DateTime? ParseBackupName(string name)
    {
        if (!name.StartsWith(NamePrefix, StringComparison.Ordinal) || !name.EndsWith(NameSuffix, StringComparison.Ordinal))
        {
            return null;
        }

        var stamp = name[NamePrefix.Length..^NameSuffix.Length];
        return DateTime.TryParseExact(stamp, NameFormat, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var utc)
            ? utc
            : null;
    }

    // ---- signing in -------------------------------------------------------------------------------

    /// <summary>Signs in (interactively) and remembers the account. Throws what the connector throws.</summary>
    public Task<string> SignInAsync(CancellationToken ct = default) =>
        SignInAsync(_connectors[0], () => _connectors[0].SignInAsync(ct), ct);

    /// <summary>Connects the user's own server and remembers it as the account.</summary>
    /// <exception cref="ServerSignInException">It didn't work, and why.</exception>
    public Task<string> ConnectServerAsync(ServerLogin login, CancellationToken ct = default)
    {
        var server = Server ?? throw new InvalidOperationException("There is no server connection in this build.");
        return SignInAsync(server, () => server.ConnectAsync(login, ct), ct);
    }

    private Task<string> SignInAsync(ICloudConnector connector, Func<Task<string>> signIn, CancellationToken ct) => OneAtATime(async () =>
    {
        var before = IsConnected ? Connector : null;
        var account = await signIn();
        if (before is not null && before != connector)
        {
            // One place at a time: the other's sign-in is forgotten, what is there stays.
            await before.SignOutAsync(ct);
        }

        // Another account, or the same one again: either way the old device key may not fit.
        if (_state.Connector != connector.Id || _state.Account != account)
        {
            _secrets.Delete(SecretStore.CloudKeyName);
            _state = new CloudState();
        }

        _state.Connector = connector.Id;
        _state.Account = account;
        _state.Issue = null;
        SaveState();
        _log.Info($"Signed in to the cloud ({connector.Id}).");
        return account;
    });

    /// <summary>
    /// Forgets the sign-in and the key on this device. The backups already in the cloud stay there,
    /// and the local data and backups are not touched.
    /// </summary>
    public Task SignOutAsync(CancellationToken ct = default) => OneAtATime(async () =>
    {
        try
        {
            await Connector.SignOutAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Error("Signing out at the service failed; the sign-in is forgotten here all the same.", ex);
        }

        _secrets.Delete(SecretStore.CloudKeyName);
        _state = new CloudState();
        SaveState();
        _log.Info("Signed out of the cloud.");
        return true;
    });

    // ---- the passphrase ---------------------------------------------------------------------------

    /// <summary>Whether the cloud already has Saldo's files, and so a passphrase.</summary>
    public Task<PassphraseSetup> FindPassphraseSetupAsync(CancellationToken ct = default) => OneAtATime(async () =>
    {
        var files = await RequireConnected().ListAsync(ct);
        return files.Any(f => f.Name == CheckFileName || ParseBackupName(f.Name) is not null) ? PassphraseSetup.Existing : PassphraseSetup.New;
    });

    /// <summary>
    /// The first passphrase, where the cloud has none yet: the key is made, the check file put in
    /// the cloud, and the key kept on this device.
    /// </summary>
    /// <exception cref="UserErrorException">The passphrase is unusable, or the cloud has one already.</exception>
    public Task SetPassphraseAsync(string passphrase, CancellationToken ct = default) => OneAtATime(async () =>
    {
        ThrowIfUnusable(passphrase);
        var storage = RequireConnected();
        if ((await storage.ListAsync(ct)).Any(f => f.Name == CheckFileName))
        {
            throw new UserErrorException("Your cloud folder already has a passphrase. Type that one instead.");
        }

        await SetKeyAsync(storage, await DeriveAsync(passphrase), ct);
        _log.Info("A passphrase was set for the cloud.");
        return true;
    });

    /// <summary>
    /// The passphrase the cloud's files were made with (on another device, or here before signing
    /// out), typed on this device: checked against the cloud, then kept.
    /// </summary>
    /// <exception cref="WrongPassphraseException">It is not the one.</exception>
    public Task UnlockAsync(string passphrase, CancellationToken ct = default) => OneAtATime(async () =>
    {
        var storage = RequireConnected();
        var files = await storage.ListAsync(ct);
        var sample = files.FirstOrDefault(f => f.Name == CheckFileName)
            ?? files.Where(f => ParseBackupName(f.Name) is not null).MaxBy(f => f.Name, StringComparer.Ordinal)
            ?? throw new UserErrorException("There is nothing in your cloud folder yet. Choose a new passphrase instead.");

        var header = await ReadHeaderAsync(storage, sample.Name, ct);
        var key = await DeriveAsync(passphrase, header);
        if (!header.OpensWith(key))
        {
            throw new WrongPassphraseException();
        }

        if (sample.Name != CheckFileName)
        {
            await WriteCheckFileAsync(storage, key, ct);
        }

        _secrets.Write(SecretStore.CloudKeyName, key.ToBytes());
        _state.Issue = null;

        // A device that has just joined holds little or nothing yet: its first backup waits a
        // day, so it doesn't land on top of the backups the user is about to restore from. Back
        // up now still sends one at once.
        _state.LastCheckedUtc ??= _clock.UtcNow;
        SaveState();
        _log.Info("The cloud's passphrase was typed on this device.");
        return true;
    });

    /// <summary>
    /// A new passphrase in place of the current one. Every backup in the cloud is locked again with
    /// it, so there is only ever one passphrase to remember. A backup made with yet another
    /// passphrase is left as it is.
    /// </summary>
    /// <param name="progress">Backups done and how many there are, as each one is locked again.</param>
    public Task ChangePassphraseAsync(string newPassphrase, IProgress<(int Done, int Total)>? progress = null, CancellationToken ct = default) => OneAtATime(async () =>
    {
        ThrowIfUnusable(newPassphrase);
        var storage = RequireConnected();
        var old = StoredKey() ?? throw new InvalidOperationException("There is no passphrase on this device to change.");
        var key = await DeriveAsync(newPassphrase);

        var backups = Backups(await storage.ListAsync(ct));
        var done = 0;
        progress?.Report((0, backups.Count));
        foreach (var backup in backups)
        {
            await ReEncryptAsync(storage, backup.Name, old, key, ct);
            progress?.Report((++done, backups.Count));
        }

        // Last: until this, the device and the check file still agree on the old passphrase.
        await SetKeyAsync(storage, key, ct);
        _log.Info($"The cloud's passphrase was changed; {backups.Count} backups were locked again.");
        return true;
    });

    /// <summary>
    /// The passphrase is forgotten: a new one is set. The backups made with the old one stay in the
    /// cloud, but can't be read by anyone, Saldo included. New backups use the new passphrase.
    /// </summary>
    public Task StartOverAsync(string newPassphrase, CancellationToken ct = default) => OneAtATime(async () =>
    {
        ThrowIfUnusable(newPassphrase);
        var storage = RequireConnected();
        await SetKeyAsync(storage, await DeriveAsync(newPassphrase), ct);

        // Nothing of the old passphrase's is known any more, so the next backup must go up.
        _state.LastSnapshotHash = null;
        _state.LastCheckedUtc = null;
        SaveState();
        _log.Info("A new passphrase was set for the cloud in place of a forgotten one.");
        return true;
    });

    // ---- backing up -------------------------------------------------------------------------------

    /// <summary>Whether a backup is due: connected, with a passphrase here, nothing waiting on the user, and a day since the last.</summary>
    public bool IsDue()
    {
        if (!IsConnected || StoredKey() is null || _state.Issue is CloudIssue.NotSignedIn or CloudIssue.PassphraseChanged)
        {
            return false;
        }

        return _state.LastCheckedUtc is not { } last || _clock.UtcNow - last >= DueAfter;
    }

    /// <summary>The daily backup: done only when <see cref="IsDue"/>. Never throws.</summary>
    public async Task<CloudBackupOutcome> BackUpIfDueAsync(CancellationToken ct = default) =>
        IsDue() ? await BackUpAsync(force: false, ct) : CloudBackupOutcome.Skipped;

    /// <summary>
    /// Snapshots the data, checks it, locks it and uploads it, then prunes old backups. Never
    /// throws (but for cancellation): what went wrong is logged and kept in <see cref="CloudState.Issue"/>.
    /// </summary>
    /// <param name="force">Upload even when nothing changed since the last backup (Back up now).</param>
    public async Task<CloudBackupOutcome> BackUpAsync(bool force, CancellationToken ct = default)
    {
        if (!IsConnected || StoredKey() is not { } key)
        {
            return CloudBackupOutcome.Skipped;
        }

        await _one.WaitAsync(ct);
        try
        {
            return await BackUpLockedAsync(key, force, ct);
        }
        finally
        {
            _one.Release();
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    private async Task<CloudBackupOutcome> BackUpLockedAsync(CloudKey key, bool force, CancellationToken ct)
    {
        await Background.Hop();
        var storage = Connector.Storage;
        _state.LastAttemptUtc = _clock.UtcNow;
        var temp = NewTempFolder();
        try
        {
            // The same copy the local backups make, and the same check, so a damaged ledger never
            // goes up to push good backups out.
            var snapshot = Path.Combine(temp, "snapshot.db");
            await _backups.SaveCopyAsync(snapshot, ct);
            if (await _backups.CheckAsync(snapshot, ct) != BackupCheck.Usable)
            {
                _log.Error("The snapshot for the cloud failed its check; nothing was uploaded.");
                return Fail(CloudIssue.Failed);
            }

            var hash = Convert.ToHexString(await HashFileAsync(snapshot, ct));
            if (!force && hash == _state.LastSnapshotHash)
            {
                _state.LastCheckedUtc = _clock.UtcNow;
                _state.Issue = null;
                SaveState();
                return CloudBackupOutcome.Unchanged;
            }

            // The cloud must still be on this device's passphrase: if another device changed it,
            // a backup locked with the old one would be one nobody remembers how to open.
            if (!await CheckFileFitsAsync(storage, key, ct))
            {
                _log.Info("The cloud's passphrase was changed elsewhere; no backup until it is typed here.");
                return Fail(CloudIssue.PassphraseChanged);
            }

            var encrypted = Path.Combine(temp, "snapshot.saldo");
            await EncryptFileAsync(snapshot, encrypted, key, ct);
            var name = BackupName(_clock.UtcNow);
            await using (var upload = File.OpenRead(encrypted))
            {
                await storage.WriteAsync(name, upload, ct);
            }

            var kept = await PruneAsync(storage, name, ct);
            _state.LastBackupUtc = _state.LastCheckedUtc = _clock.UtcNow;
            _state.LastSnapshotHash = hash;
            _state.BackupsKept = kept;
            _state.Issue = null;
            SaveState();
            _log.Info($"Backed up to the cloud ({new FileInfo(encrypted).Length / 1024} kB); {kept} kept.");
            return CloudBackupOutcome.Uploaded;
        }
        catch (CloudStorageException ex)
        {
            _log.Error($"The backup to the cloud did not go through ({ex.Problem}).", ex.Problem == CloudProblem.Offline ? null : ex);
            return Fail(ex.Problem switch
            {
                CloudProblem.Offline => CloudIssue.Offline,
                CloudProblem.NotSignedIn => CloudIssue.NotSignedIn,
                CloudProblem.Full => CloudIssue.Full,
                CloudProblem.Untrusted => CloudIssue.Untrusted,
                _ => CloudIssue.Failed,
            });
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Error("The backup to the cloud failed.", ex);
            return Fail(CloudIssue.Failed);
        }
        finally
        {
            DeleteQuietly(temp);
        }
    }

    private CloudBackupOutcome Fail(CloudIssue issue)
    {
        _state.Issue = issue;
        SaveState();
        return CloudBackupOutcome.Failed;
    }

    /// <summary>
    /// Deletes backups beyond what is kept: the newest <see cref="KeepNewest"/>, and the newest of
    /// each of the last <see cref="KeepMonths"/> months. Files that are not Saldo's backups are left
    /// alone. The one just made is always kept. Returns how many are kept.
    /// </summary>
    private async Task<int> PruneAsync(ICloudStorage storage, string justMade, CancellationToken ct)
    {
        var backups = Backups(await storage.ListAsync(ct));
        var keep = Keep(backups, _clock.UtcNow);
        keep.Add(justMade);
        foreach (var stale in backups.Where(b => !keep.Contains(b.Name)))
        {
            try
            {
                await storage.DeleteAsync(stale.Name, ct);
            }
            catch (CloudStorageException ex)
            {
                // Tried again after the next backup.
                _log.Error("An old cloud backup could not be removed.", ex);
            }
        }

        return backups.Count(b => keep.Contains(b.Name)) + (backups.Any(b => b.Name == justMade) ? 0 : 1);
    }

    /// <summary>The names of the backups to keep, of those given (newest first).</summary>
    public static HashSet<string> Keep(IReadOnlyList<CloudBackup> newestFirst, DateTime nowUtc)
    {
        var keep = newestFirst.Take(KeepNewest).Select(b => b.Name).ToHashSet(StringComparer.Ordinal);
        var firstMonth = new DateTime(nowUtc.Year, nowUtc.Month, 1, 0, 0, 0, DateTimeKind.Utc).AddMonths(-(KeepMonths - 1));
        foreach (var month in newestFirst.Where(b => b.CreatedUtc >= firstMonth).GroupBy(b => (b.CreatedUtc.Year, b.CreatedUtc.Month)))
        {
            keep.Add(month.First().Name);
        }

        return keep;
    }

    // ---- restoring --------------------------------------------------------------------------------

    /// <summary>The backups in the cloud, newest first.</summary>
    public Task<IReadOnlyList<CloudBackup>> ListBackupsAsync(CancellationToken ct = default) => OneAtATime(async () =>
        (IReadOnlyList<CloudBackup>)Backups(await RequireConnected().ListAsync(ct)));

    /// <summary>
    /// Puts a cloud backup in place of the data: downloaded, decrypted, checked, then restored the
    /// usual way (the current data set aside as a backup first). The caller restarts the app.
    /// </summary>
    /// <param name="passphrase">For a backup made with another passphrase than this device's (an
    /// earlier one, or one from before it was forgotten); null to use the device's key.</param>
    /// <exception cref="PassphraseNeededException">The backup was made with another passphrase than this device's, and none was given.</exception>
    /// <exception cref="WrongPassphraseException">The passphrase given is not the one it was made with.</exception>
    /// <exception cref="UserErrorException">It can't be used: damaged, not Saldo's, or from a newer version.</exception>
    public Task RestoreAsync(CloudBackup backup, string? passphrase = null, CancellationToken ct = default) => OneAtATime(async () =>
    {
        var storage = RequireConnected();
        var temp = NewTempFolder();
        try
        {
            var encrypted = Path.Combine(temp, "download.saldo");
            await using (var target = File.Create(encrypted))
            {
                await storage.ReadAsync(backup.Name, target, ct);
            }

            CloudFileHeader header;
            await using (var source = File.OpenRead(encrypted))
            {
                header = await ReadHeaderOrExplainAsync(source, ct);
            }

            var key = StoredKey() is { } stored && header.OpensWith(stored)
                ? stored
                : passphrase is null
                    ? throw new PassphraseNeededException()
                    : await DeriveAsync(passphrase, header);

            var plain = Path.Combine(temp, "restore.db");
            try
            {
                await using var source = File.OpenRead(encrypted);
                await using var target = File.Create(plain);
                await CloudCipher.DecryptAsync(source, target, key, ct);
            }
            catch (CloudFileException ex)
            {
                _log.Error($"A cloud backup could not be decrypted ({ex.Fault}).", ex);
                throw Explain(ex);
            }

            // RestoreAsync checks it again (quick_check, Saldo's tables, not from a newer version)
            // and sets the current data aside before putting it in place.
            await _backups.RestoreAsync(plain, ct);
            _log.Info("A cloud backup was restored.");
            return true;
        }
        finally
        {
            DeleteQuietly(temp);
        }
    });

    // ---- for sync ---------------------------------------------------------------------------------

    /// <summary>Connected, with the passphrase's key on this device: all sync needs (it uses the same storage, key and sign-in).</summary>
    public bool IsReadyForSync => IsConnected && StoredKey() is not null;

    /// <summary>Who is signed in, as the user knows the account; null when not connected.</summary>
    public string? Account => IsConnected ? _state.Account : null;

    /// <summary>
    /// Runs sync's work with the storage and the key, one operation at a time with the backup's own
    /// (a passphrase being changed never meets a sync half-way).
    /// </summary>
    internal Task<T> UseForSyncAsync<T>(Func<ICloudStorage, CloudKey, Task<T>> work) => OneAtATime(async () =>
    {
        var storage = RequireConnected();
        var key = StoredKey() ?? throw new CloudStorageException(CloudProblem.NotSignedIn, "There is no passphrase on this device.");
        return await work(storage, key);
    });

    /// <summary>Whether the cloud is still on this key's passphrase (the check file); a missing check file is put back.</summary>
    internal Task<bool> KeyFitsCloudAsync(ICloudStorage storage, CloudKey key, CancellationToken ct) => CheckFileFitsAsync(storage, key, ct);

    /// <summary>Sync found the passphrase changed elsewhere: the card asks for the new one, as a backup would.</summary>
    internal void NotePassphraseChanged()
    {
        _state.Issue = CloudIssue.PassphraseChanged;
        SaveState();
    }

    // ---- helpers ----------------------------------------------------------------------------------

    private CloudKey? StoredKey() => CloudKey.FromBytes(_secrets.Read(SecretStore.CloudKeyName));

    private ICloudStorage RequireConnected() =>
        IsConnected ? Connector.Storage : throw new CloudStorageException(CloudProblem.NotSignedIn, "Not signed in to the cloud.");

    private static List<CloudBackup> Backups(IReadOnlyList<CloudFile> files) => files
        .Select(f => ParseBackupName(f.Name) is { } created ? new CloudBackup(f, created) : null)
        .OfType<CloudBackup>()
        .OrderByDescending(b => b.CreatedUtc)
        .ToList();

    private static void ThrowIfUnusable(string passphrase)
    {
        if (CloudKey.FindProblem(passphrase) is { } problem)
        {
            throw new UserErrorException(problem);
        }
    }

    /// <summary>Stretching the passphrase takes a moment on purpose; off the UI thread.</summary>
    private async Task<CloudKey> DeriveAsync(string passphrase, CloudFileHeader? like = null)
    {
        await Background.Hop();
        return like is null ? CloudKey.Create(passphrase, KeyIterations) : CloudKey.Derive(passphrase, like.Salt, like.Iterations);
    }

    private async Task SetKeyAsync(ICloudStorage storage, CloudKey key, CancellationToken ct)
    {
        await WriteCheckFileAsync(storage, key, ct);
        _secrets.Write(SecretStore.CloudKeyName, key.ToBytes());
        _state.Issue = null;
        SaveState();
    }

    private async Task WriteCheckFileAsync(ICloudStorage storage, CloudKey key, CancellationToken ct)
    {
        using var plain = new MemoryStream("Saldo passphrase check"u8.ToArray());
        using var encrypted = new MemoryStream();
        await CloudCipher.EncryptAsync(plain, encrypted, key, ct);
        encrypted.Position = 0;
        await storage.WriteAsync(CheckFileName, encrypted, ct);
    }

    /// <summary>Whether the check file in the cloud is this key's; a missing one is put back.</summary>
    private async Task<bool> CheckFileFitsAsync(ICloudStorage storage, CloudKey key, CancellationToken ct)
    {
        try
        {
            return (await ReadHeaderAsync(storage, CheckFileName, ct)).OpensWith(key);
        }
        catch (CloudStorageException ex) when (ex.Problem == CloudProblem.NotFound)
        {
            await WriteCheckFileAsync(storage, key, ct);
            return true;
        }
    }

    private static async Task<CloudFileHeader> ReadHeaderAsync(ICloudStorage storage, string name, CancellationToken ct)
    {
        // The files read for their header are small (the check file) or rare (once, on a new
        // device), so the whole file is fetched: the storage interface stays read-the-file.
        using var buffer = new MemoryStream();
        await storage.ReadAsync(name, buffer, ct);
        buffer.Position = 0;
        return await ReadHeaderOrExplainAsync(buffer, ct);
    }

    private static async Task<CloudFileHeader> ReadHeaderOrExplainAsync(Stream source, CancellationToken ct)
    {
        try
        {
            return await CloudCipher.ReadHeaderAsync(source, ct);
        }
        catch (CloudFileException ex)
        {
            throw Explain(ex);
        }
    }

    private static UserErrorException Explain(CloudFileException ex) => ex.Fault switch
    {
        CloudFileFault.FromNewerVersion => new UserErrorException("That backup was made by a newer version of Saldo. Update Saldo first, then restore it."),
        CloudFileFault.NotSaldo => new UserErrorException("That file in your cloud folder is not one of Saldo's backups."),
        _ => new UserErrorException("That backup is damaged or was changed, so it can't be used. Choose another one."),
    };

    private async Task ReEncryptAsync(ICloudStorage storage, string name, CloudKey from, CloudKey to, CancellationToken ct)
    {
        var temp = NewTempFolder();
        try
        {
            var encrypted = Path.Combine(temp, "old.saldo");
            await using (var target = File.Create(encrypted))
            {
                await storage.ReadAsync(name, target, ct);
            }

            var plain = Path.Combine(temp, "plain.db");
            try
            {
                await using var source = File.OpenRead(encrypted);
                await using var target = File.Create(plain);
                await CloudCipher.DecryptAsync(source, target, from, ct);
            }
            catch (Exception ex) when (ex is WrongPassphraseException or CloudFileException)
            {
                // Made with another passphrase, or damaged: left as it is.
                _log.Info($"A cloud backup was left as it was while changing the passphrase ({ex.GetType().Name}).");
                return;
            }

            var again = Path.Combine(temp, "new.saldo");
            await EncryptFileAsync(plain, again, to, ct);
            await using var upload = File.OpenRead(again);
            await storage.WriteAsync(name, upload, ct);
        }
        finally
        {
            DeleteQuietly(temp);
        }
    }

    private static async Task EncryptFileAsync(string plainPath, string encryptedPath, CloudKey key, CancellationToken ct)
    {
        await using var source = File.OpenRead(plainPath);
        await using var target = File.Create(encryptedPath);
        await CloudCipher.EncryptAsync(source, target, key, ct);
    }

    private static async Task<byte[]> HashFileAsync(string path, CancellationToken ct)
    {
        await using var stream = File.OpenRead(path);
        return await SHA256.HashDataAsync(stream, ct);
    }

    /// <summary>A folder of its own for one operation's files, in the data folder (never the system's temp, which other apps can read on some systems).</summary>
    private string NewTempFolder()
    {
        var folder = Path.Combine(_tempFolder, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        return folder;
    }

    private void DeleteQuietly(string folder)
    {
        try
        {
            Directory.Delete(folder, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Error("A temporary cloud folder could not be removed.", ex);
        }
    }

    /// <summary>Clears what an operation cut off (the app closed mid-upload) left behind. Called at start-up.</summary>
    public void TidyUp()
    {
        if (Directory.Exists(_tempFolder))
        {
            DeleteQuietly(_tempFolder);
        }
    }

    private void SaveState()
    {
        try
        {
            _state.Save(_statePath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Error("The cloud state could not be saved.", ex);
        }
    }

    private async Task<T> OneAtATime<T>(Func<Task<T>> work)
    {
        await _one.WaitAsync();
        try
        {
            await Background.Hop();
            return await work();
        }
        finally
        {
            _one.Release();
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    private Task OneAtATime(Func<Task<bool>> work) => OneAtATime<bool>(work);
}

/// <summary>The backup was made with another passphrase than the one kept on this device: ask for it.</summary>
public sealed class PassphraseNeededException() : Exception("The backup was made with another passphrase.");
