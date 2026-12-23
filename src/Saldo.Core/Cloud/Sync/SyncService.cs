using Microsoft.EntityFrameworkCore;
using Saldo.Core.Data;
using Saldo.Core.Diagnostics;
using Saldo.Core.Entities;
using Saldo.Core.Services;

namespace Saldo.Core.Cloud.Sync;

/// <summary>What stopped the last sync, as the user is told it.</summary>
public enum SyncIssue
{
    /// <summary>No connection: it waits and tries again; nothing to do.</summary>
    Offline,

    /// <summary>The sign-in was withdrawn or ran out.</summary>
    NotSignedIn,

    Full,

    /// <summary>Another device changed the passphrase: type the new one here. Nothing here changes until then.</summary>
    PassphraseChanged,

    /// <summary>Another device runs a newer Saldo, whose file this one can't read: update Saldo here.</summary>
    NewerVersion,

    /// <summary>The backup before the first sync could not be made or checked; nothing was synced.</summary>
    BackupFailed,

    /// <summary>Anything else; the details are in the log.</summary>
    Failed,

    /// <summary>The user's own server showed another certificate than the one trusted.</summary>
    Untrusted,
}

/// <summary>How a device that already holds data joins a cloud that does too.</summary>
public enum JoinChoice
{
    /// <summary>Keep both: everything from this device and from the cloud, the same rows matched by identity.</summary>
    Merge,

    /// <summary>This device's data is replaced by the cloud's (a backup of it is made first).</summary>
    Replace,
}

public enum SyncOutcome
{
    Synced,

    /// <summary>Not tried: no cloud, or no passphrase here.</summary>
    Skipped,

    /// <summary>The first sync of a device with data, into a cloud with data: the user chooses how (<see cref="JoinChoice"/>).</summary>
    NeedsChoice,

    /// <summary><see cref="SyncStatus.Issue"/> says why. Nothing here was changed.</summary>
    Failed,
}

public sealed record SyncResult(SyncOutcome Outcome, SyncChanges Changes, int NewConflicts)
{
    public static SyncResult Of(SyncOutcome outcome) => new(outcome, new SyncChanges(), 0);
}

/// <summary>Where sync stands on this device, for Settings.</summary>
public sealed record SyncStatus(
    bool IsReady,
    DateTime? LastSyncUtc,
    SyncIssue? Issue,
    bool NeedsChoice,
    int OpenConflicts,
    IReadOnlyList<string> OtherDevices,
    int KeptConflicts,
    int DevicesOnOtherPassphrase,
    JoinSummary? Join = null);

/// <summary>A conflict as Settings lists it: the row's names looked up, both sides whole.</summary>
public sealed record SyncConflictInfo(
    Guid Id,
    string Table,
    SyncConflictKind Kind,
    SyncConflictStatus Status,
    DateTime DetectedUtc,
    SyncVersion? Lost,
    SyncVersion? Won,
    IReadOnlyDictionary<string, string> Names)
{
    /// <summary>Whether the other side can be put back (a merge of two categories, or a category kept because it was in use, can't).</summary>
    public bool CanPutBack => Kind is SyncConflictKind.Edited or SyncConflictKind.SameDay or SyncConflictKind.StartingBalance && Lost is not null;
}

/// <summary>
/// Sync between devices (0.5.0), through the same cloud, passphrase and sign-in as the backup
/// (<see cref="CloudBackupService"/>), and nothing of any one storage's: it lists, reads, writes and
/// deletes files, all encrypted.
/// <list type="number">
/// <item><b>Each device writes only its own file</b> (<see cref="SyncFileData"/>): its whole ledger, each
/// row with a <see cref="VersionVector"/>. It reads the others' files that changed since it last
/// did, merges (<see cref="SyncMerge"/>), writes the result here, and puts up its own file when it
/// has something new.</item>
/// <item><b>What changed here</b> is found by comparing every row with what it was at the last sync
/// (<see cref="SyncRow"/>): any path that changed it — a service, an import, an undo — is seen.</item>
/// <item><b>Nothing is lost</b>: a conflict keeps the losing version (<see cref="SyncConflict"/>),
/// which can be put back; the first sync on a device makes a checked backup first; a wrong or
/// changed passphrase, a newer Saldo elsewhere, a failed backup or a lost connection stop it before
/// anything here changes; and everything it writes here is written in one transaction.</item>
/// </list>
/// </summary>
public sealed class SyncService
{
    /// <summary>The name this device's id is kept under in <see cref="SecretStore"/>: it binds the id to this device.</summary>
    public const string DeviceSecretName = "sync-device";

    private readonly CloudBackupService _cloud;
    private readonly IDbContextFactory<SaldoDbContext> _factory;
    private readonly IBackupService _backups;
    private readonly SecretStore _secrets;
    private readonly IDateTimeProvider _clock;
    private readonly ILog _log;
    private readonly string _statePath;
    private readonly string _tempFolder;
    private readonly SemaphoreSlim _one = new(1, 1);
    private SyncLocalState _local;
    private int _openConflicts;
    private int _keptConflicts;

    public SyncService(CloudBackupService cloud, IDbContextFactory<SaldoDbContext> factory, IBackupService backups, SecretStore secrets, AppPathsOptions paths, IDateTimeProvider clock, ILog log)
    {
        _cloud = cloud;
        _factory = factory;
        _backups = backups;
        _secrets = secrets;
        _clock = clock;
        _log = log;
        var folder = Path.Combine(paths.DataDirectory, "Cloud");
        _statePath = Path.Combine(folder, "sync.json");
        _tempFolder = Path.Combine(folder, "Temp");
        _local = SyncLocalState.Load(_statePath, log);
    }

    /// <summary>What this device calls itself in the other devices' Settings.</summary>
    public string DeviceName { get; init; } = OperatingSystem.IsAndroid() ? "Android" : Environment.MachineName;

    /// <summary>Raised (on any thread) when a sync changed data here, so the pages reload.</summary>
    public event EventHandler<SyncChanges>? Applied;

    /// <summary>Raised (on any thread) whenever <see cref="Status"/> may have changed.</summary>
    public event EventHandler? Changed;

    /// <summary>Whether sync can run at all: the cloud connected, with the passphrase on this device.</summary>
    public bool IsReady => _cloud.IsReadyForSync;

    /// <summary>A sync is running now.</summary>
    public bool IsSyncing { get; private set; }

    public SyncStatus Status => new(
        IsReady,
        _local.LastSyncUtc,
        IsReady ? _local.Issue : null,
        IsReady && _local.NeedsChoice,
        _openConflicts,
        _local.OtherDevices,
        _keptConflicts,
        _local.DevicesOnOtherPassphrase,
        IsReady && _local.NeedsChoice ? _local.Join : null);

    /// <summary>
    /// Syncs once: reads the other devices' changes, merges, and puts up this device's. Never
    /// throws (but for cancellation): what went wrong is logged and kept in <see cref="Status"/>.
    /// </summary>
    /// <param name="choice">For a first sync where both this device and the cloud hold data: how to join.</param>
    public async Task<SyncResult> SyncAsync(JoinChoice? choice = null, CancellationToken ct = default)
    {
        if (!IsReady)
        {
            return SyncResult.Of(SyncOutcome.Skipped);
        }

        await _one.WaitAsync(ct);
        IsSyncing = true;
        Changed?.Invoke(this, EventArgs.Empty);
        SyncResult result;
        try
        {
            result = await _cloud.UseForSyncAsync((storage, key) => SyncLockedAsync(storage, key, choice, ct));
        }
        catch (CloudStorageException ex)
        {
            _log.Error($"Sync did not go through ({ex.Problem}).", ex.Problem == CloudProblem.Offline ? null : ex);
            result = Fail(ex.Problem switch
            {
                CloudProblem.Offline => SyncIssue.Offline,
                CloudProblem.NotSignedIn => SyncIssue.NotSignedIn,
                CloudProblem.Full => SyncIssue.Full,
                CloudProblem.Untrusted => SyncIssue.Untrusted,
                _ => SyncIssue.Failed,
            });
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Error("Sync failed.", ex);
            result = Fail(SyncIssue.Failed);
        }
        finally
        {
            IsSyncing = false;
            _one.Release();
        }

        await CountConflictsAsync(ct);
        Changed?.Invoke(this, EventArgs.Empty);
        if (result.Changes.Any)
        {
            Applied?.Invoke(this, result.Changes);
        }

        return result;
    }

    /// <summary>What each side holds, for the question of how to join (0.6.0).</summary>
    /// <summary>What another device's file holds that sync still shares (<see cref="SyncTables.IsShared"/>).</summary>
    private static Dictionary<SyncKey, SyncVersion> Shared(Dictionary<SyncKey, SyncVersion> versions) =>
        versions.Where(v => SyncTables.IsShared(v.Key)).ToDictionary(v => v.Key, v => v.Value);

    private static JoinSummary Summarise(int localEntries, DateTime? localChanged, List<SyncFileData> remotes)
    {
        var withData = remotes.Where(r => r.HasData).ToList();
        return new JoinSummary
        {
            LocalEntries = localEntries,
            LocalChangedUtc = localChanged,

            // The same entry is in every device's file: counted once, by its key.
            CloudEntries = withData.SelectMany(r => r.Items)
                .Where(i => i.T == SyncTables.Entries && !i.D)
                .Select(i => i.K)
                .Distinct(StringComparer.Ordinal)
                .Count(),
            CloudWrittenUtc = withData.Max(r => (DateTime?)r.WrittenUtc),
            CloudDevices = withData.Select(r => r.DeviceName).OfType<string>().Distinct(StringComparer.Ordinal).ToList(),
        };
    }

    private SyncResult Fail(SyncIssue issue)
    {
        _local.Issue = issue;
        SaveLocal();
        return SyncResult.Of(SyncOutcome.Failed);
    }

    private async Task<SyncResult> SyncLockedAsync(ICloudStorage storage, CloudKey key, JoinChoice? choice, CancellationToken ct)
    {
        await Background.Hop();
        var now = _clock.UtcNow;
        _local.LastAttemptUtc = now;

        // 1. The passphrase: a device whose key no longer fits stops here, before anything changes.
        if (!await _cloud.KeyFitsCloudAsync(storage, key, ct))
        {
            _log.Info("The cloud's passphrase was changed elsewhere; no sync until it is typed here.");
            _cloud.NotePassphraseChanged();
            return Fail(SyncIssue.PassphraseChanged);
        }

        // 2. Who holds what: every device's newest file, from one listing.
        var files = (await storage.ListAsync(ct))
            .Select(f => (File: f, Name: SyncFileData.ParseName(f.Name)))
            .Where(f => f.Name is not null)
            .GroupBy(f => f.Name!.Value.Device)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(f => f.Name!.Value.Counter).Select(f => (f.File, f.Name!.Value.Counter)).ToList());

        var account = _cloud.Account;
        var state = await EnsureIdentityAsync(files, account, ct);
        var me = state.DeviceId;

        // 3. The other devices' files that changed since this device last read them.
        Dictionary<Guid, SyncDevice> known;
        await using (var context = await _factory.CreateDbContextAsync(ct))
        {
            known = await context.SyncDevices.AsNoTracking().ToDictionaryAsync(d => d.DeviceId, ct);
        }

        var remotes = new List<SyncFileData>();
        var otherPassphrase = 0;
        foreach (var (device, list) in files.Where(f => f.Key != me))
        {
            var latest = list[0].File;
            if (state.Joined && known.GetValueOrDefault(device)?.FileName == latest.Name)
            {
                continue;
            }

            var data = await DownloadAsync(storage, latest.Name, key, ct);
            switch (data)
            {
                case Download.OtherPassphraseFile:
                    otherPassphrase++;
                    break;
                case Download.NewerVersionFile:
                    _log.Info("Another device runs a newer Saldo; no sync until this one is updated.");
                    return Fail(SyncIssue.NewerVersion);
                case Download.Read read:
                    remotes.Add(read.Data);
                    break;
            }
        }

        // 4. The first sync on this device: a checked backup first, whatever happens next.
        var joining = !state.Joined;
        var replace = false;
        if (joining)
        {
            bool localHasData;
            int localEntries;
            DateTime? localChanged;
            await using (var context = await _factory.CreateDbContextAsync(ct))
            {
                var local = await SyncLedger.ReadAsync(context, ct);
                (localHasData, localEntries, localChanged) = (local.HasData, local.EntryCount, local.LastChangeUtc);
            }

            var cloudHasData = remotes.Any(r => r.HasData);
            if (cloudHasData && localHasData)
            {
                if (choice is null)
                {
                    _local.NeedsChoice = true;
                    _local.Join = Summarise(localEntries, localChanged, remotes);
                    _local.Issue = null;
                    SaveLocal();
                    _log.Info("This device and the cloud both hold data: sync waits for the user to choose how to join.");
                    return SyncResult.Of(SyncOutcome.NeedsChoice);
                }

                replace = choice == JoinChoice.Replace;
            }
            else
            {
                // Nothing here: it takes the cloud's. Nothing there: it puts this device's up.
                replace = cloudHasData;
            }

            try
            {
                await _backups.BackUpCheckedAsync(BackupKind.BeforeSync, ct);
            }
            catch (BackupNotGoodException ex)
            {
                _log.Error("The backup before the first sync could not be made; nothing was synced.", ex);
                return Fail(SyncIssue.BackupFailed);
            }

            _log.Info($"First sync on this device: {(replace ? "taking the cloud's data" : cloudHasData ? "merging with the cloud" : "putting this device's data up")}.");
        }

        // 5. The merge, written here in one transaction: all of it, or none.
        var found = new List<FoundConflict>();
        SyncChanges changes;
        List<SyncVersion> merged;
        await using (var context = await _factory.CreateDbContextAsync(ct))
        {
            await using var transaction = await context.Database.BeginTransactionAsync(ct);
            state = await context.SyncStates.SingleAsync(ct);
            var ledger = await SyncLedger.ReadAsync(context, ct);
            var rows = joining
                ? []
                : (await context.SyncRows.AsNoTracking().ToListAsync(ct))
                    .Select(r => (Key: new SyncKey(r.Table, r.Key), Row: r))
                    .Where(r => SyncTables.IsShared(r.Key))
                    .ToDictionary(r => r.Key, r => r.Row);

            var counter = state.Counter + 1;
            var used = false;
            var local = new Dictionary<SyncKey, SyncVersion>();
            foreach (var (id, version) in ledger.Versions)
            {
                var row = rows.GetValueOrDefault(id);
                var before = VersionVector.Parse(row?.Versions);
                if (row is not null && row.IsDeleted == version.Deleted && (version.Deleted || row.Hash == version.Hash))
                {
                    local[id] = version.WithVersions(before);
                }
                else if (row is { IsDeleted: true } && version.Deleted)
                {
                    local[id] = version.WithVersions(before);
                }
                else
                {
                    // Changed here since the last sync, by whatever path: a new version of this device's.
                    local[id] = version.WithVersions(before.With(me, counter));
                    used = true;
                }
            }

            foreach (var (id, row) in rows.Where(r => !ledger.Versions.ContainsKey(r.Key)))
            {
                local[id] = row.IsDeleted
                    ? new SyncVersion(id, VersionVector.Parse(row.Versions), row.Stamp, true, null)
                    : new SyncVersion(id, VersionVector.Parse(row.Versions).With(me, counter), now.Ticks, true, null);
                used |= !row.IsDeleted;
            }

            var lastLive = new Dictionary<SyncKey, SyncVersion>();
            var result = SyncMerge.MergeAll(replace ? new Dictionary<SyncKey, SyncVersion>() : local, remotes.Select(r => Shared(r.Versions())), found, lastLive);
            used |= SyncMerge.ApplyRules(result, lastLive, me, counter, now, found) > 0;
            used |= found.Count > 0;

            changes = await ledger.ApplyAsync(result, replace, ct);

            await context.SyncRows.ExecuteDeleteAsync(ct);
            context.SyncRows.AddRange(result.Values.Select(v => new SyncRow
            {
                Table = v.Key.Table,
                Key = v.Key.Key,
                Versions = v.Versions.ToString(),
                Hash = v.Deleted ? null : v.Hash,
                IsDeleted = v.Deleted,
                Stamp = v.Stamp,
            }));

            used |= await MergeConflictsAsync(context, found, remotes.SelectMany(r => r.Conflicts), now, ct);

            foreach (var remote in remotes)
            {
                var device = await context.SyncDevices.FindAsync([remote.Device], ct);
                if (device is null)
                {
                    device = new SyncDevice { DeviceId = remote.Device };
                    context.SyncDevices.Add(device);
                }

                device.Name = remote.DeviceName;
                device.FileName = SyncFileData.FileName(remote.Device, remote.Counter);
                device.WrittenUtc = remote.WrittenUtc;
            }

            if (used)
            {
                state.Counter = counter;
            }

            state.Joined = true;
            state.JoinedAccount = account;
            state.LastSyncUtc = now;
            await context.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            merged = result.Values.ToList();
        }

        // 6. This device's own file, when it has something the cloud doesn't.
        var own = files.GetValueOrDefault(me) ?? [];
        var keyCheck = Convert.ToHexString(key.Check);
        if (own.Count == 0 || own[0].Counter < state.Counter || state.UploadedKeyCheck != keyCheck)
        {
            await UploadAsync(storage, key, state, merged, now, ct);
            await using var context = await _factory.CreateDbContextAsync(ct);
            var saved = await context.SyncStates.SingleAsync(ct);
            saved.UploadedCounter = state.Counter;
            saved.UploadedKeyCheck = keyCheck;
            var previous = saved.PreviousDeviceId;
            saved.PreviousDeviceId = null;
            await context.SaveChangesAsync(ct);

            // Older files of this device, and the one it had before it joined again, are merged in by now.
            var name = SyncFileData.FileName(me, state.Counter);
            foreach (var old in own.Select(o => o.File.Name).Concat(previous is { } p ? files.GetValueOrDefault(p)?.Select(o => o.File.Name) ?? [] : []).Where(n => n != name))
            {
                try
                {
                    await storage.DeleteAsync(old, ct);
                }
                catch (CloudStorageException ex)
                {
                    _log.Error("An old sync file could not be removed; it is tried again next time.", ex);
                }
            }
        }

        await using (var context = await _factory.CreateDbContextAsync(ct))
        {
            _local.OtherDevices = (await context.SyncDevices.AsNoTracking().ToListAsync(ct))
                .Where(d => files.ContainsKey(d.DeviceId) && d.DeviceId != me)
                .Select(d => d.Name ?? "?")
                .Order(StringComparer.Ordinal)
                .ToList();
        }

        _local.Issue = null;
        _local.NeedsChoice = false;
        _local.Join = null;
        _local.LastSyncUtc = now;
        _local.DevicesOnOtherPassphrase = otherPassphrase;
        SaveLocal();
        _log.Info($"Synced: {remotes.Count} other device file(s) read, {found.Count} conflict(s) found{(changes.Any ? ", data here changed" : string.Empty)}.");
        return new SyncResult(SyncOutcome.Synced, changes, found.Count);
    }

    // ---- who this device is -----------------------------------------------------------------------

    /// <summary>
    /// This device's sync identity, checked against the cloud and the device's own key folder. It
    /// joins again, under a new id, when the database is not the one this device last synced: a
    /// first sync, a database restored from a backup (its own file in the cloud is ahead of it), a
    /// database from another device, or another account.
    /// </summary>
    private async Task<SyncState> EnsureIdentityAsync(Dictionary<Guid, List<(CloudFile File, long Counter)>> files, string? account, CancellationToken ct)
    {
        await using var context = await _factory.CreateDbContextAsync(ct);
        var state = await context.SyncStates.SingleOrDefaultAsync(ct);
        var kept = _secrets.Read(DeviceSecretName) is { Length: 16 } bytes ? new Guid(bytes) : (Guid?)null;

        string? why = null;
        Guid? previous = null;
        if (state is null)
        {
            state = new SyncState();
            context.SyncStates.Add(state);
            why = "first sync";
        }
        else if (kept != state.DeviceId)
        {
            why = "the database is not this device's";
        }
        else if (files.GetValueOrDefault(state.DeviceId) is [var newest, ..] && newest.Counter > state.Counter)
        {
            why = "the database is older than this device's own file in the cloud (restored from a backup)";
            previous = state.DeviceId;
        }
        else if (state.Joined && state.JoinedAccount != account)
        {
            why = "another account";
        }

        if (why is null)
        {
            return state;
        }

        state.DeviceId = Guid.NewGuid();
        state.Counter = 0;
        state.UploadedCounter = 0;
        state.UploadedKeyCheck = null;
        state.Joined = false;
        state.JoinedAccount = null;
        state.PreviousDeviceId = previous ?? state.PreviousDeviceId;
        await context.SyncRows.ExecuteDeleteAsync(ct);
        await context.SyncDevices.ExecuteDeleteAsync(ct);
        await context.SaveChangesAsync(ct);
        _secrets.Write(DeviceSecretName, state.DeviceId.ToByteArray());
        _log.Info($"Sync: this device joins as a new device ({why}).");
        return state;
    }

    // ---- files ------------------------------------------------------------------------------------

    private abstract record Download
    {
        public sealed record Read(SyncFileData Data) : Download;

        public sealed record OtherPassphraseFile : Download;

        public sealed record NewerVersionFile : Download;

        public sealed record Unusable : Download;

        public static readonly Download OtherPassphrase = new OtherPassphraseFile();
        public static readonly Download NewerVersion = new NewerVersionFile();
        public static readonly Download Skip = new Unusable();
    }

    private async Task<Download> DownloadAsync(ICloudStorage storage, string name, CloudKey key, CancellationToken ct)
    {
        using var encrypted = new MemoryStream();
        await storage.ReadAsync(name, encrypted, ct);
        encrypted.Position = 0;
        using var plain = new MemoryStream();
        try
        {
            await CloudCipher.DecryptAsync(encrypted, plain, key, ct);
            plain.Position = 0;
            return new Download.Read(await SyncFileData.ReadAsync(plain, ct));
        }
        catch (WrongPassphraseException)
        {
            // The cloud is on this device's passphrase (checked first), so that device hasn't been given it yet.
            _log.Info("Another device's sync file is locked with another passphrase; it is left until that device has the current one.");
            return Download.OtherPassphrase;
        }
        catch (CloudFileException ex) when (ex.Fault == CloudFileFault.FromNewerVersion)
        {
            return Download.NewerVersion;
        }
        catch (CloudFileException ex)
        {
            // Written whole or not at all, so damage is rare: that device's next file replaces it.
            _log.Error($"Another device's sync file could not be read ({ex.Fault}); it is left out this time.", ex);
            return Download.Skip;
        }
    }

    private async Task UploadAsync(ICloudStorage storage, CloudKey key, SyncState state, List<SyncVersion> merged, DateTime now, CancellationToken ct)
    {
        List<SyncConflict> conflicts;
        await using (var context = await _factory.CreateDbContextAsync(ct))
        {
            conflicts = await context.SyncConflicts.AsNoTracking().ToListAsync(ct);
        }

        var data = new SyncFileData
        {
            Device = state.DeviceId,
            DeviceName = DeviceName,
            WrittenUtc = now,
            Counter = state.Counter,
            Items = merged.OrderBy(v => v.Key.Table, StringComparer.Ordinal).ThenBy(v => v.Key.Key, StringComparer.Ordinal).Select(SyncItemData.From).ToList(),
            Conflicts = conflicts.Select(SyncConflictData.From).ToList(),
        };

        Directory.CreateDirectory(_tempFolder);
        var path = Path.Combine(_tempFolder, Guid.NewGuid().ToString("N") + ".saldo");
        try
        {
            using (var plain = new MemoryStream())
            {
                await data.WriteAsync(plain, ct);
                plain.Position = 0;
                await using var target = File.Create(path);
                await CloudCipher.EncryptAsync(plain, target, key, ct);
            }

            await using var upload = File.OpenRead(path);
            await storage.WriteAsync(SyncFileData.FileName(state.DeviceId, state.Counter), upload, ct);
            _log.Info($"Sync file put up ({upload.Length / 1024} kB, {data.Items.Count} rows).");
        }
        finally
        {
            try
            {
                File.Delete(path);
            }
            catch (IOException)
            {
                // Cleared with the temp folder at the next start.
            }
        }
    }

    // ---- conflicts --------------------------------------------------------------------------------

    /// <summary>Adds the conflicts found here and those another device found; a status changed later wins. True when any is new here.</summary>
    private static async Task<bool> MergeConflictsAsync(SaldoDbContext context, List<FoundConflict> found, IEnumerable<SyncConflictData> remote, DateTime now, CancellationToken ct)
    {
        var existing = await context.SyncConflicts.ToDictionaryAsync(c => c.Id, ct);
        var added = false;
        foreach (var conflict in found)
        {
            var id = conflict.Id;
            if (!existing.ContainsKey(id))
            {
                var row = new SyncConflict
                {
                    Id = id,
                    Table = conflict.Key.Table,
                    RowKey = conflict.Key.Key,
                    Kind = conflict.Kind,
                    DetectedUtc = now,
                    Lost = conflict.Lost is null ? null : SyncItemData.From(conflict.Lost).ToJson(),
                    Won = conflict.Won is null ? null : SyncItemData.From(conflict.Won).ToJson(),
                    Status = SyncConflictStatus.Open,
                    StatusUtc = now,
                };
                context.SyncConflicts.Add(row);
                existing[id] = row;
                added = true;
            }
        }

        foreach (var other in remote)
        {
            if (!existing.TryGetValue(other.Id, out var row))
            {
                row = new SyncConflict
                {
                    Id = other.Id,
                    Table = other.T,
                    RowKey = other.K,
                    Kind = other.Kind,
                    DetectedUtc = other.DetectedUtc,
                    Lost = other.Lost?.ToJson(),
                    Won = other.Won?.ToJson(),
                    Status = other.Status,
                    StatusUtc = other.StatusUtc,
                };
                context.SyncConflicts.Add(row);
                existing[other.Id] = row;
            }
            else if ((other.StatusUtc, other.Status).CompareTo((row.StatusUtc, row.Status)) > 0)
            {
                row.Status = other.Status;
                row.StatusUtc = other.StatusUtc;
                row.Lost = other.Lost?.ToJson();
                row.Won = other.Won?.ToJson();
            }
        }

        return added;
    }

    /// <summary>Every conflict not dismissed, newest first, with the names of what its rows point at.</summary>
    public async Task<IReadOnlyList<SyncConflictInfo>> ListConflictsAsync(CancellationToken ct = default)
    {
        await Background.Hop();
        await using var context = await _factory.CreateDbContextAsync(ct);
        var conflicts = await context.SyncConflicts.AsNoTracking().Where(c => c.Status != SyncConflictStatus.Dismissed).ToListAsync(ct);
        var names = (await context.Categories.AsNoTracking().Select(c => new { c.Uid, c.Name }).ToListAsync(ct)).ToDictionary(c => SyncLedger.Text(c.Uid), c => c.Name);
        foreach (var s in await context.Subcategories.AsNoTracking().Select(s => new { s.Uid, s.Name }).ToListAsync(ct))
        {
            names[SyncLedger.Text(s.Uid)] = s.Name;
        }

        return conflicts
            .OrderByDescending(c => c.DetectedUtc)
            .Select(c =>
            {
                var lost = SyncItemData.VersionFromJson(c.Lost);
                var won = SyncItemData.VersionFromJson(c.Won);

                // A category merged away is named by its own version.
                var own = new Dictionary<string, string>(names);
                foreach (var v in new[] { lost, won }.OfType<SyncVersion>().Where(v => v.Key.Table is SyncTables.Categories or SyncTables.Subcategories && v["Name"] is not null))
                {
                    own.TryAdd(v.Key.Key, v["Name"]!);
                }

                return new SyncConflictInfo(c.Id, c.Table, c.Kind, c.Status, c.DetectedUtc, lost, won, own);
            })
            .ToList();
    }

    /// <summary>
    /// Puts the version that lost back in place of the one that won, as a change made here now, so it
    /// goes to the other devices with the next sync. The one it replaces is kept in the conflict in
    /// its place, so this too can be undone.
    /// </summary>
    /// <exception cref="UserErrorException">It can't be put back as things are.</exception>
    public async Task PutBackAsync(Guid conflictId, CancellationToken ct = default)
    {
        await Background.Hop();
        await _one.WaitAsync(ct);
        try
        {
            await using var context = await _factory.CreateDbContextAsync(ct);
            await using var transaction = await context.Database.BeginTransactionAsync(ct);
            var conflict = await context.SyncConflicts.SingleAsync(c => c.Id == conflictId, ct);
            var lost = SyncItemData.VersionFromJson(conflict.Lost);
            if (lost is null || conflict.Kind is SyncConflictKind.Merged or SyncConflictKind.KeptInUse)
            {
                throw new UserErrorException("There is nothing to put back here.");
            }

            var ledger = await SyncLedger.ReadAsync(context, ct);
            var current = ledger.Versions.GetValueOrDefault(lost.Key);

            // A valuation of the same holding on the same day, a balance check on the same day, or
            // another starting balance, makes room.
            var makeRoom = conflict.Kind switch
            {
                SyncConflictKind.SameDay => ledger.Versions.Values
                    .Where(v => v.Key.Table == lost.Key.Table && !v.Deleted && v.Key != lost.Key
                        && v["Category"] == lost["Category"] && v["Subcategory"] == lost["Subcategory"] && v["Date"] == lost["Date"])
                    .ToList(),
                SyncConflictKind.StartingBalance => ledger.Versions.Values
                    .Where(v => v.Key.Table == SyncTables.StartingBalances && !v.Deleted && v.Key != lost.Key)
                    .ToList(),
                _ => [],
            };

            var replaced = makeRoom.FirstOrDefault() ?? current;
            await ledger.PutAsync(lost, makeRoom.Select(v => v.Key), _clock.UtcNow, ct);

            conflict.Lost = replaced is null ? null : SyncItemData.From(replaced).ToJson();
            conflict.Won = SyncItemData.From(lost).ToJson();
            conflict.Status = SyncConflictStatus.PutBack;
            conflict.StatusUtc = Later(_clock.UtcNow, conflict.StatusUtc);
            await context.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            _log.Info("A conflict's other side was put back.");
        }
        finally
        {
            _one.Release();
        }

        await CountConflictsAsync(ct);
        Changed?.Invoke(this, EventArgs.Empty);
        Applied?.Invoke(this, new SyncChanges { Entries = true, Categories = true, Valuations = true });
    }

    /// <summary>Leaves a conflict as it is: it is no longer listed, here or (after the next sync) on the other devices.</summary>
    public async Task DismissAsync(Guid conflictId, CancellationToken ct = default)
    {
        await Background.Hop();
        await _one.WaitAsync(ct);
        try
        {
            await using var context = await _factory.CreateDbContextAsync(ct);
            var conflict = await context.SyncConflicts.SingleAsync(c => c.Id == conflictId, ct);
            conflict.Status = SyncConflictStatus.Dismissed;
            conflict.StatusUtc = Later(_clock.UtcNow, conflict.StatusUtc);

            // A new version of this device's, so the dismissal travels with the next file.
            if (await context.SyncStates.SingleOrDefaultAsync(ct) is { } state)
            {
                state.Counter++;
            }

            await context.SaveChangesAsync(ct);
        }
        finally
        {
            _one.Release();
        }

        await CountConflictsAsync(ct);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Reads the number of open conflicts for <see cref="Status"/>; Settings calls it on a visit.</summary>
    public async Task CountConflictsAsync(CancellationToken ct = default)
    {
        await Background.Hop();
        await using var context = await _factory.CreateDbContextAsync(ct);
        _openConflicts = await context.SyncConflicts.CountAsync(c => c.Status == SyncConflictStatus.Open, ct);
        _keptConflicts = await context.SyncConflicts.CountAsync(c => c.Status != SyncConflictStatus.Dismissed, ct);
    }

    /// <summary>Now, or just after <paramref name="before"/> if this device's clock is behind it: a change of status always wins over the one it changes.</summary>
    private static DateTime Later(DateTime now, DateTime before) => now > before ? now : before.AddTicks(1);

    private void SaveLocal()
    {
        try
        {
            _local.Save(_statePath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Error("The sync state could not be saved.", ex);
        }
    }
}
