using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Saldo.Core.Cloud;
using Saldo.Core.Cloud.Sync;
using Saldo.Core.Cloud.WebDav;
using Saldo.Core.Dtos;
using Saldo.Core.Entities;
using Saldo.Core.Enums;
using Saldo.Core.Services;

namespace Saldo.Core.Tests.TestSupport;

/// <summary>
/// A device for the sync tests: a data folder of its own (a fresh, migrated database with a clock
/// the test sets), signed in to a cloud folder that other devices share, with the encrypted backup
/// and sync on top, as the app wires them.
/// </summary>
public sealed class SyncTestDevice : IDisposable
{
    public const string Passphrase = "a long passphrase of mine";
    public const int FewIterations = 2_000;

    public SyncTestDevice(string cloudRoot, string name)
    {
        Name = name;
        Secrets = new SecretStore(Path.Combine(Db.TempDirectory, "Keys"), new TestProtector(), Log);
        Storage = new FlakyStorage(new FolderCloudStorage(cloudRoot));
        Connector = new TestConnector(Storage);
        Backups = new BackupService(Db.ContextFactory, Db.Paths, Db.Clock, Log);
        Server = new WebDavConnector(Secrets, Log);
        Cloud = new CloudBackupService([Connector, Server], Backups, Secrets, Db.Paths, Db.Clock, Log) { KeyIterations = FewIterations };
        Sync = new SyncService(Cloud, Db.ContextFactory, Backups, Secrets, Db.Paths, Db.Clock, Log) { DeviceName = name };
        Clock.UtcNow = new DateTime(2026, 6, 15, 9, 0, 0, DateTimeKind.Utc);
    }

    public string Name { get; }

    public SqliteTestDatabase Db { get; } = new();

    public FakeDateTimeProvider Clock => Db.Clock;

    public ListLog Log { get; } = new();

    public SecretStore Secrets { get; }

    public FlakyStorage Storage { get; }

    public TestConnector Connector { get; }

    /// <summary>The user's own server, connected with <see cref="ConnectServerAsync"/> in place of the shared folder.</summary>
    public WebDavConnector Server { get; }

    public BackupService Backups { get; }

    public CloudBackupService Cloud { get; }

    public SyncService Sync { get; }

    /// <summary>Moves this device's clock on: every change made after is stamped later.</summary>
    public void Later(int minutes = 1) => Clock.UtcNow = Clock.UtcNow.AddMinutes(minutes);

    /// <summary>Signs in and sets the passphrase (the first device) or types it (any other).</summary>
    public async Task ConnectAsync(string passphrase = Passphrase)
    {
        await Cloud.SignInAsync();
        await SetUpPassphraseAsync(passphrase);
    }

    /// <summary>Connects a server of the user's own, then sets or types the passphrase.</summary>
    public async Task ConnectServerAsync(ServerLogin login, string passphrase = Passphrase)
    {
        await Cloud.ConnectServerAsync(login);
        await SetUpPassphraseAsync(passphrase);
    }

    private async Task SetUpPassphraseAsync(string passphrase)
    {
        if (await Cloud.FindPassphraseSetupAsync() == PassphraseSetup.New)
        {
            await Cloud.SetPassphraseAsync(passphrase);
        }
        else
        {
            await Cloud.UnlockAsync(passphrase);
        }
    }

    public async Task<SyncResult> SyncAsync(JoinChoice? choice = null)
    {
        var result = await Sync.SyncAsync(choice);
        Assert.True(result.Outcome is SyncOutcome.Synced or SyncOutcome.NeedsChoice or SyncOutcome.Failed, result.Outcome.ToString());
        return result;
    }

    /// <summary>Syncs and insists it went through.</summary>
    public async Task<SyncResult> SyncedAsync(JoinChoice? choice = null)
    {
        var result = await Sync.SyncAsync(choice);
        Assert.True(result.Outcome == SyncOutcome.Synced, $"{Name}: {result.Outcome} ({Sync.Status.Issue})\n{Log.All}");
        return result;
    }

    // ---- making changes, as the app does --------------------------------------------------------

    public async Task<Category> CategoryAsync(string name)
    {
        return (await Db.Categories.GetActiveCategoriesAsync()).FirstOrDefault(c => CategoryService.NameOrder.Equals(c.Name, name))
            ?? await Db.Categories.CreateCategoryAsync(name);
    }

    public async Task<Entry> AddEntryAsync(string category, decimal amount, string? description = null, DateOnly? date = null, EntryType type = EntryType.Expense)
    {
        var c = await CategoryAsync(category);
        return await Db.Entries.AddEntryAsync(new EntryDraft
        {
            Date = date ?? new DateOnly(2026, 6, 1),
            Amount = amount,
            Type = type,
            CategoryId = c.Id,
            Description = description,
        });
    }

    /// <summary>The entry with this Uid, deleted or not.</summary>
    public async Task<Entry?> EntryAsync(Guid uid)
    {
        await using var context = await Db.ContextFactory.CreateDbContextAsync();
        return await context.Entries.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(e => e.Uid == uid);
    }

    public async Task EditAmountAsync(Guid uid, decimal amount, string? description = null)
    {
        var entry = (await EntryAsync(uid))!;
        await Db.Entries.UpdateEntryAsync(entry.Id, new EntryDraft
        {
            Date = entry.Date,
            Amount = amount,
            Type = entry.Type,
            CategoryId = entry.CategoryId,
            SubcategoryId = entry.SubcategoryId,
            Description = description ?? entry.Description,
        });
    }

    public async Task DeleteEntryAsync(Guid uid) => await Db.Entries.DeleteEntryAsync((await EntryAsync(uid))!.Id);

    public async Task<int> CountEntriesAsync()
    {
        await using var context = await Db.ContextFactory.CreateDbContextAsync();
        return await context.Entries.CountAsync();
    }

    // ---- what it holds ----------------------------------------------------------------------------

    /// <summary>The ledger by Uid, value for value (deleted entries included), read through a consistent copy.</summary>
    public async Task<UidView> ViewAsync()
    {
        var copy = Path.Combine(Db.TempDirectory, $"view-{Guid.NewGuid():N}.db");
        await Backups.SaveCopyAsync(copy);
        var view = UidView.Of(copy, includeDeleted: true);
        SqliteConnection.ClearAllPools();
        File.Delete(copy);
        return view;
    }

    public async Task<List<SyncConflictInfo>> ConflictsAsync() => (await Sync.ListConflictsAsync()).ToList();

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        Db.Dispose();
    }
}

/// <summary>Two or more devices sharing one cloud folder, cleaned up together.</summary>
public sealed class SyncTestCloud : IDisposable
{
    private readonly List<SyncTestDevice> _devices = [];

    public string Root { get; } = Path.Combine(Path.GetTempPath(), "SaldoSync_" + Guid.NewGuid());

    public SyncTestCloud() => Directory.CreateDirectory(Root);

    public string Folder => Path.Combine(Root, "Saldo");

    public SyncTestDevice Device(string name)
    {
        var device = new SyncTestDevice(Root, name);
        _devices.Add(device);
        return device;
    }

    public string[] Files() => Directory.Exists(Folder)
        ? Directory.GetFiles(Folder).Select(f => Path.GetFileName(f)).Order(StringComparer.Ordinal).ToArray()
        : [];

    public string[] SyncFiles() => Files().Where(f => SyncFileData.ParseName(f) is not null).ToArray();

    /// <summary>Both devices hold the same ledger, value for value.</summary>
    public static async Task AssertSameAsync(SyncTestDevice a, SyncTestDevice b)
    {
        var differences = (await a.ViewAsync()).Differences(await b.ViewAsync());
        Assert.True(differences.Count == 0, $"{a.Name} and {b.Name} differ:\n{string.Join('\n', differences.Take(30))}");
    }

    public void Dispose()
    {
        foreach (var device in _devices)
        {
            device.Dispose();
        }

        SqliteConnection.ClearAllPools();
        Directory.Delete(Root, recursive: true);
    }
}
