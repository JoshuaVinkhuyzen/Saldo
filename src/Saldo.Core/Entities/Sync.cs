namespace Saldo.Core.Entities;

/// <summary>
/// This device's place in sync (0.5.0): one row at most. Local bookkeeping, like the import
/// batches: never exported and never synced itself. See <see cref="Cloud.Sync.SyncService"/>.
/// </summary>
public class SyncState
{
    public int Id { get; set; }

    /// <summary>
    /// Who this device is in the cloud: its file is named after it. Also kept in the device's
    /// <c>Keys</c> folder; when the two disagree (a database restored from another device, or a
    /// data folder copied to another computer) the device takes a new one and joins again.
    /// </summary>
    public Guid DeviceId { get; set; }

    /// <summary>The last of this device's own versions: every change it publishes is numbered after it.</summary>
    public long Counter { get; set; }

    /// <summary>The counter of the last file this device put in the cloud.</summary>
    public long UploadedCounter { get; set; }

    /// <summary>A fingerprint of the key the last file was locked with: a new passphrase means a new upload.</summary>
    public string? UploadedKeyCheck { get; set; }

    /// <summary>Whether this device has made its first sync with the cloud it is connected to.</summary>
    public bool Joined { get; set; }

    /// <summary>The account it joined: another account means joining again.</summary>
    public string? JoinedAccount { get; set; }

    /// <summary>A device id this device had before (a restored database): its file goes once the device has joined again.</summary>
    public Guid? PreviousDeviceId { get; set; }

    /// <summary>When the last sync went through.</summary>
    public DateTime? LastSyncUtc { get; set; }
}

/// <summary>
/// One row (or setting) as it was when this device last synced: which version it was (its
/// version vector) and a hash of what it held. A row whose hash no longer matches was changed
/// here since, by whatever path — a service, an import, an undo, a restore of one row — and gets a
/// new version at the next sync. Local bookkeeping, never synced itself.
/// </summary>
public class SyncRow
{
    /// <summary>Entries, Categories, Subcategories, PortfolioValuations, StartingBalances or AppSettings.</summary>
    public required string Table { get; set; }

    /// <summary>The row's Uid, or a setting's key (the formats are one item, "Format.*").</summary>
    public required string Key { get; set; }

    /// <summary>The version vector, "device:counter" pairs (<see cref="Cloud.Sync.VersionVector"/>).</summary>
    public required string Versions { get; set; }

    /// <summary>A hash of the row's values; null for a row removed for good.</summary>
    public string? Hash { get; set; }

    public bool IsDeleted { get; set; }

    /// <summary>The version's change time in ticks: what decides between two versions neither of which saw the other.</summary>
    public long Stamp { get; set; }
}

/// <summary>Another device's file, as last read: a file that has not changed is not read again.</summary>
public class SyncDevice
{
    public Guid DeviceId { get; set; }

    /// <summary>What the device calls itself ("Android", a computer's name), for Settings.</summary>
    public string? Name { get; set; }

    /// <summary>The file last merged. Its name carries the device's counter, so a new name is a new file.</summary>
    public string? FileName { get; set; }

    /// <summary>When that device wrote it, by its own clock.</summary>
    public DateTime? WrittenUtc { get; set; }
}

/// <summary>What kind of clash a <see cref="SyncConflict"/> was.</summary>
public enum SyncConflictKind
{
    /// <summary>One row changed on two devices before either saw the other's change (or changed on one, deleted on the other).</summary>
    Edited = 0,

    /// <summary>Two valuations or balance updates of one holding on one day; one per day is kept.</summary>
    SameDay = 1,

    /// <summary>Two starting balances; one per ledger is kept.</summary>
    StartingBalance = 2,

    /// <summary>Two categories (or two subcategories of one) of the same name, merged into one. Nothing to put back.</summary>
    Merged = 3,

    /// <summary>A category deleted on one device while another put entries in it: it was kept.</summary>
    KeptInUse = 4,
}

public enum SyncConflictStatus
{
    /// <summary>Waiting for the user to look.</summary>
    Open = 0,

    /// <summary>The other version was put back; the one that was current is kept here in its place.</summary>
    PutBack = 1,

    /// <summary>Seen, and left as it is.</summary>
    Dismissed = 2,
}

/// <summary>
/// A clash sync settled, with the version that lost kept whole, so nothing is ever lost (data-safety
/// rule 5): Settings shows it and can put it back. Conflicts travel with sync, so each device has
/// every one; one found on two devices at once is still one (its id comes from what clashed).
/// </summary>
public class SyncConflict
{
    public Guid Id { get; set; }

    public required string Table { get; set; }

    public required string RowKey { get; set; }

    public SyncConflictKind Kind { get; set; }

    public DateTime DetectedUtc { get; set; }

    /// <summary>The version that lost, as sync carries it (JSON); it says whether it was a removal.</summary>
    public string? Lost { get; set; }

    /// <summary>The version that was kept.</summary>
    public string? Won { get; set; }

    public SyncConflictStatus Status { get; set; }

    /// <summary>When <see cref="Status"/> last changed: the later change wins between devices.</summary>
    public DateTime StatusUtc { get; set; }
}
