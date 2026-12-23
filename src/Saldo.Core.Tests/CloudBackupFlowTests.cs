using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Saldo.Core.Cloud;
using Saldo.Core.Data;
using Saldo.Core.Dtos;
using Saldo.Core.Enums;
using Saldo.Core.Safety;
using Saldo.Core.Services;
using Saldo.Core.Tests.TestSupport;

namespace Saldo.Core.Tests;

/// <summary>
/// The encrypted backup to the cloud, end to end through the folder storage: two data folders
/// stand in for two devices sharing one cloud folder. The ledger is the 0.4.0 golden database
/// (every kind of row a released version could hold), and the inventory shows that what comes
/// back from the cloud is, value for value, what went up.
/// </summary>
public sealed class CloudBackupFlowTests : IDisposable
{
    private const string Passphrase = "a long passphrase of mine";
    private const int FewIterations = 2_000;

    private readonly string _root = Path.Combine(Path.GetTempPath(), "SaldoCloudFlow_" + Guid.NewGuid());
    private readonly string _cloudRoot;
    private readonly List<CloudDevice> _devices = [];

    public CloudBackupFlowTests()
    {
        _cloudRoot = Path.Combine(_root, "cloud");
        Directory.CreateDirectory(_cloudRoot);
    }

    public void Dispose()
    {
        foreach (var device in _devices)
        {
            device.Dispose();
        }

        SqliteConnection.ClearAllPools();
        Directory.Delete(_root, recursive: true);
    }

    private string CloudFolder => Path.Combine(_cloudRoot, "Saldo");

    private async Task<CloudDevice> DeviceAsync(string name, bool withLedger = true)
    {
        var device = new CloudDevice(Path.Combine(_root, name), new FolderCloudStorage(_cloudRoot));
        _devices.Add(device);
        if (withLedger)
        {
            await device.UseGoldenLedgerAsync();
        }

        return device;
    }

    private string[] CloudFiles() => Directory.GetFiles(CloudFolder).Select(Path.GetFileName).Order(StringComparer.Ordinal).ToArray()!;

    [Fact]
    public async Task ABackup_GoesUpEncrypted_AndComesBackOnANewDevice_ValueForValue()
    {
        var pc = await DeviceAsync("pc");
        await pc.Cloud.SignInAsync();
        Assert.Equal(PassphraseSetup.New, await pc.Cloud.FindPassphraseSetupAsync());
        await pc.Cloud.SetPassphraseAsync(Passphrase);

        Assert.Equal(CloudBackupOutcome.Uploaded, await pc.Cloud.BackUpAsync(force: false));
        var backedUp = await pc.InventoryAsync();

        // In the cloud: the check file and one backup, neither readable without the passphrase.
        var files = CloudFiles();
        Assert.Contains(CloudBackupService.CheckFileName, files);
        var backupFile = Assert.Single(files, f => CloudBackupService.ParseBackupName(f) is not null);
        var raw = await File.ReadAllBytesAsync(Path.Combine(CloudFolder, backupFile));
        Assert.Equal("SALDOENC"u8.ToArray(), raw[..8]);
        Assert.DoesNotContain("SQLite format", System.Text.Encoding.Latin1.GetString(raw), StringComparison.Ordinal);

        // A new phone: no data at all yet. Sign in, type the passphrase, restore.
        var phone = await DeviceAsync("phone", withLedger: false);
        await phone.Cloud.SignInAsync();
        Assert.Equal(PassphraseSetup.Existing, await phone.Cloud.FindPassphraseSetupAsync());
        await phone.Cloud.UnlockAsync(Passphrase);
        var backup = Assert.Single(await phone.Cloud.ListBackupsAsync());
        await phone.Cloud.RestoreAsync(backup);

        var restored = await phone.InventoryAsync();
        Assert.Empty(InventoryComparison.Compare(backedUp, restored));
        Assert.Empty(InventoryComparison.Compare(restored, backedUp));
        Assert.True(backedUp.Table("Entries")!.Count > 10);
    }

    [Fact]
    public async Task ARestore_PutsTheBackupBack_AndSetsTheCurrentDataAsideFirst()
    {
        var pc = await DeviceAsync("pc");
        await pc.Cloud.SignInAsync();
        await pc.Cloud.SetPassphraseAsync(Passphrase);
        await pc.Cloud.BackUpAsync(force: false);
        var backedUp = await pc.InventoryAsync();

        await pc.AddEntryAsync(123.45m);
        var changed = await pc.InventoryAsync();
        Assert.NotEmpty(InventoryComparison.Compare(backedUp, changed));

        await pc.Cloud.RestoreAsync((await pc.Cloud.ListBackupsAsync())[0]);

        Assert.Empty(InventoryComparison.Compare(backedUp, await pc.InventoryAsync()));
        var aside = Assert.Single(await pc.Backups.ListBackupsAsync(), b => b.Kind == BackupKind.BeforeRestore);
        Assert.Empty(InventoryComparison.Compare(changed, DatabaseInventory.Read(aside.Path)));
        Assert.Empty(Directory.GetDirectories(pc.TempFolder));
    }

    [Fact]
    public async Task AWrongPassphrase_OnANewDevice_IsSaidPlainly_AndNothingIsKept()
    {
        var pc = await DeviceAsync("pc");
        await pc.Cloud.SignInAsync();
        await pc.Cloud.SetPassphraseAsync(Passphrase);
        await pc.Cloud.BackUpAsync(force: false);

        var phone = await DeviceAsync("phone", withLedger: false);
        await phone.Cloud.SignInAsync();
        await Assert.ThrowsAsync<WrongPassphraseException>(() => phone.Cloud.UnlockAsync("a long passphrase of yours"));

        Assert.False(phone.Cloud.Status.HasPassphrase);
        Assert.Equal(CloudBackupOutcome.Skipped, await phone.Cloud.BackUpAsync(force: true));
    }

    [Fact]
    public async Task ANewDevice_WaitsADayBeforeItsFirstBackup_SoItsEmptyLedgerDoesNotTopTheList()
    {
        var pc = await DeviceAsync("pc");
        await pc.Cloud.SignInAsync();
        await pc.Cloud.SetPassphraseAsync(Passphrase);
        await pc.Cloud.BackUpAsync(force: false);

        var phone = await DeviceAsync("phone", withLedger: false);
        await phone.Cloud.SignInAsync();
        await phone.Cloud.UnlockAsync(Passphrase);

        Assert.False(phone.Cloud.IsDue());
        Assert.Equal(CloudBackupOutcome.Skipped, await phone.Cloud.BackUpIfDueAsync());
        Assert.Single(await phone.Cloud.ListBackupsAsync());

        phone.Clock.UtcNow = phone.Clock.UtcNow.Add(CloudBackupService.DueAfter);
        Assert.True(phone.Cloud.IsDue());
    }

    [Fact]
    public async Task SettingASecondPassphrase_WhereTheCloudHasOne_IsRefused()
    {
        var pc = await DeviceAsync("pc");
        await pc.Cloud.SignInAsync();
        await pc.Cloud.SetPassphraseAsync(Passphrase);

        var phone = await DeviceAsync("phone");
        await phone.Cloud.SignInAsync();
        var ex = await Assert.ThrowsAsync<UserErrorException>(() => phone.Cloud.SetPassphraseAsync("another long passphrase"));
        Assert.Equal("Your cloud folder already has a passphrase. Type that one instead.", ex.Key);
    }

    [Fact]
    public async Task AShortPassphrase_IsRefused()
    {
        var pc = await DeviceAsync("pc");
        await pc.Cloud.SignInAsync();

        var ex = await Assert.ThrowsAsync<UserErrorException>(() => pc.Cloud.SetPassphraseAsync("short"));
        Assert.Equal("A passphrase needs at least 10 characters.", ex.Key);
        Assert.Empty(Directory.Exists(CloudFolder) ? Directory.GetFiles(CloudFolder) : []);
    }

    [Fact]
    public async Task NothingChanged_NothingIsSent_UnlessAskedFor()
    {
        var pc = await DeviceAsync("pc");
        await pc.Cloud.SignInAsync();
        await pc.Cloud.SetPassphraseAsync(Passphrase);

        Assert.Equal(CloudBackupOutcome.Uploaded, await pc.Cloud.BackUpAsync(force: false));
        pc.Clock.UtcNow = pc.Clock.UtcNow.AddDays(1);
        Assert.Equal(CloudBackupOutcome.Unchanged, await pc.Cloud.BackUpAsync(force: false));
        Assert.Equal(pc.Clock.UtcNow, pc.Cloud.Status.LastCheckedUtc);

        pc.Clock.UtcNow = pc.Clock.UtcNow.AddMinutes(1);
        Assert.Equal(CloudBackupOutcome.Uploaded, await pc.Cloud.BackUpAsync(force: true));

        await pc.AddEntryAsync(5m);
        pc.Clock.UtcNow = pc.Clock.UtcNow.AddMinutes(1);
        Assert.Equal(CloudBackupOutcome.Uploaded, await pc.Cloud.BackUpAsync(force: false));
        Assert.Equal(3, (await pc.Cloud.ListBackupsAsync()).Count);
    }

    [Fact]
    public async Task ABackup_IsDueADayAfterTheLast_AndNotBefore()
    {
        var pc = await DeviceAsync("pc");
        Assert.False(pc.Cloud.IsDue());
        await pc.Cloud.SignInAsync();
        Assert.False(pc.Cloud.IsDue());
        await pc.Cloud.SetPassphraseAsync(Passphrase);
        Assert.True(pc.Cloud.IsDue());

        Assert.Equal(CloudBackupOutcome.Uploaded, await pc.Cloud.BackUpIfDueAsync());
        Assert.False(pc.Cloud.IsDue());
        Assert.Equal(CloudBackupOutcome.Skipped, await pc.Cloud.BackUpIfDueAsync());

        pc.Clock.UtcNow = pc.Clock.UtcNow.Add(CloudBackupService.DueAfter);
        Assert.True(pc.Cloud.IsDue());
    }

    [Fact]
    public async Task NoConnection_ChangesNothingHere_AndItGoesUpOnceThereIsOne()
    {
        var pc = await DeviceAsync("pc");
        await pc.Cloud.SignInAsync();
        await pc.Cloud.SetPassphraseAsync(Passphrase);
        var before = await pc.InventoryAsync();
        var localBackups = (await pc.Backups.ListBackupsAsync()).Count;

        pc.Storage.FailEverything = CloudProblem.Offline;
        Assert.Equal(CloudBackupOutcome.Failed, await pc.Cloud.BackUpIfDueAsync());
        Assert.Equal(CloudIssue.Offline, pc.Cloud.Status.Issue);

        Assert.Empty(InventoryComparison.Compare(before, await pc.InventoryAsync()));
        Assert.Equal(localBackups, (await pc.Backups.ListBackupsAsync()).Count);
        Assert.Empty(Directory.GetDirectories(pc.TempFolder));

        // It stays due, so the next try (an hour later) sends it.
        Assert.True(pc.Cloud.IsDue());
        pc.Storage.FailEverything = null;
        Assert.Equal(CloudBackupOutcome.Uploaded, await pc.Cloud.BackUpIfDueAsync());
        Assert.Null(pc.Cloud.Status.Issue);
    }

    [Fact]
    public async Task AFailedUpload_LeavesTheLocalDataAndTheCloudAsTheyWere()
    {
        var pc = await DeviceAsync("pc");
        await pc.Cloud.SignInAsync();
        await pc.Cloud.SetPassphraseAsync(Passphrase);
        await pc.Cloud.BackUpAsync(force: false);
        var cloudBefore = CloudFiles();
        var before = await pc.InventoryAsync();

        await pc.AddEntryAsync(7m);
        var changed = await pc.InventoryAsync();
        pc.Storage.FailWrites = CloudProblem.Full;
        pc.Clock.UtcNow = pc.Clock.UtcNow.AddDays(1);

        Assert.Equal(CloudBackupOutcome.Failed, await pc.Cloud.BackUpAsync(force: false));
        Assert.Equal(CloudIssue.Full, pc.Cloud.Status.Issue);
        Assert.Empty(InventoryComparison.Compare(changed, await pc.InventoryAsync()));
        Assert.Equal(cloudBefore, CloudFiles());
        Assert.NotEmpty(InventoryComparison.Compare(before, changed));
        Assert.Contains("did not go through (Full)", pc.Log.All, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ARevokedSignIn_StopsTheDailyBackup_UntilSignedInAgain()
    {
        var pc = await DeviceAsync("pc");
        await pc.Cloud.SignInAsync();
        await pc.Cloud.SetPassphraseAsync(Passphrase);
        pc.Storage.FailEverything = CloudProblem.NotSignedIn;

        Assert.Equal(CloudBackupOutcome.Failed, await pc.Cloud.BackUpIfDueAsync());
        Assert.Equal(CloudIssue.NotSignedIn, pc.Cloud.Status.Issue);
        Assert.False(pc.Cloud.IsDue());

        pc.Storage.FailEverything = null;
        await pc.Cloud.SignInAsync();
        Assert.True(pc.Cloud.IsDue());
        Assert.True(pc.Cloud.Status.HasPassphrase);
    }

    [Fact]
    public async Task ADamagedCloudBackup_IsRefused_AndTheLocalDataIsUntouched()
    {
        var pc = await DeviceAsync("pc");
        await pc.Cloud.SignInAsync();
        await pc.Cloud.SetPassphraseAsync(Passphrase);
        await pc.Cloud.BackUpAsync(force: false);
        var before = await pc.InventoryAsync();

        var backup = (await pc.Cloud.ListBackupsAsync())[0];
        var path = Path.Combine(CloudFolder, backup.Name);
        var bytes = await File.ReadAllBytesAsync(path);
        bytes[bytes.Length / 2] ^= 0xFF;
        await File.WriteAllBytesAsync(path, bytes);

        var ex = await Assert.ThrowsAsync<UserErrorException>(() => pc.Cloud.RestoreAsync(backup));
        Assert.Equal("That backup is damaged or was changed, so it can't be used. Choose another one.", ex.Key);
        Assert.Empty(InventoryComparison.Compare(before, await pc.InventoryAsync()));
        Assert.DoesNotContain(await pc.Backups.ListBackupsAsync(), b => b.Kind == BackupKind.BeforeRestore);
    }

    [Fact]
    public async Task ChangingThePassphrase_LocksEveryBackupAgain_AndTheOtherDeviceStopsUntilToldTheNewOne()
    {
        var pc = await DeviceAsync("pc");
        await pc.Cloud.SignInAsync();
        await pc.Cloud.SetPassphraseAsync(Passphrase);
        await pc.Cloud.BackUpAsync(force: false);
        var first = await pc.InventoryAsync();
        await pc.AddEntryAsync(1m);
        pc.Clock.UtcNow = pc.Clock.UtcNow.AddHours(1);
        await pc.Cloud.BackUpAsync(force: false);

        var phone = await DeviceAsync("phone", withLedger: false);
        await phone.Cloud.SignInAsync();
        await phone.Cloud.UnlockAsync(Passphrase);

        var steps = new List<(int, int)>();
        await pc.Cloud.ChangePassphraseAsync("the new passphrase", new SyncProgress(steps));
        Assert.Equal([(0, 2), (1, 2), (2, 2)], steps);

        // Every backup opens with the new passphrase alone, on a device that never knew the old.
        var laptop = await DeviceAsync("laptop", withLedger: false);
        await laptop.Cloud.SignInAsync();
        await Assert.ThrowsAsync<WrongPassphraseException>(() => laptop.Cloud.UnlockAsync(Passphrase));
        await laptop.Cloud.UnlockAsync("the new passphrase");
        var oldest = (await laptop.Cloud.ListBackupsAsync())[^1];
        await laptop.Cloud.RestoreAsync(oldest);
        Assert.Empty(InventoryComparison.Compare(first, await laptop.InventoryAsync()));

        // The phone still holds the old key: it backs nothing up with it, and says why.
        await phone.UseGoldenLedgerAsync();
        phone.Clock.UtcNow = pc.Clock.UtcNow.AddHours(1);
        Assert.Equal(CloudBackupOutcome.Failed, await phone.Cloud.BackUpAsync(force: true));
        Assert.Equal(CloudIssue.PassphraseChanged, phone.Cloud.Status.Issue);
        Assert.False(phone.Cloud.IsDue());
        await phone.Cloud.UnlockAsync("the new passphrase");
        Assert.Equal(CloudBackupOutcome.Uploaded, await phone.Cloud.BackUpAsync(force: true));
    }

    [Fact]
    public async Task AForgottenPassphrase_GivesANewOne_AndTheOldBackupsStayUnreadable()
    {
        var pc = await DeviceAsync("pc");
        await pc.Cloud.SignInAsync();
        await pc.Cloud.SetPassphraseAsync(Passphrase);
        await pc.Cloud.BackUpAsync(force: false);
        var old = (await pc.Cloud.ListBackupsAsync())[0];

        // A new device where the passphrase is not remembered.
        var phone = await DeviceAsync("phone");
        phone.Clock.UtcNow = pc.Clock.UtcNow.AddHours(1);
        await phone.Cloud.SignInAsync();
        await phone.Cloud.StartOverAsync("a fresh start for me");
        Assert.Equal(CloudBackupOutcome.Uploaded, await phone.Cloud.BackUpAsync(force: false));

        // The old backup is still there, and needs the old passphrase: Saldo can't open it.
        Assert.Contains(old.Name, CloudFiles());
        await Assert.ThrowsAsync<PassphraseNeededException>(() => phone.Cloud.RestoreAsync(old));
        await Assert.ThrowsAsync<WrongPassphraseException>(() => phone.Cloud.RestoreAsync(old, "a fresh start for me"));

        // Remembered after all: it still opens with the old passphrase, typed for that backup.
        await phone.Cloud.RestoreAsync(old, Passphrase);

        // The first device holds the old key and stops until told the new passphrase.
        Assert.Equal(CloudBackupOutcome.Failed, await pc.Cloud.BackUpAsync(force: true));
        Assert.Equal(CloudIssue.PassphraseChanged, pc.Cloud.Status.Issue);
    }

    [Fact]
    public async Task SigningOut_ForgetsTheKeyHere_AndLeavesTheCloudAndTheDataAlone()
    {
        var pc = await DeviceAsync("pc");
        await pc.Cloud.SignInAsync();
        await pc.Cloud.SetPassphraseAsync(Passphrase);
        await pc.Cloud.BackUpAsync(force: false);
        var before = await pc.InventoryAsync();
        var cloud = CloudFiles();

        await pc.Cloud.SignOutAsync();

        Assert.False(pc.Cloud.Status.IsConnected);
        Assert.Null(pc.Secrets.Read(SecretStore.CloudKeyName));
        Assert.Equal(1, pc.Connector.SignOuts);
        Assert.Equal(cloud, CloudFiles());
        Assert.Empty(InventoryComparison.Compare(before, await pc.InventoryAsync()));
    }

    [Fact]
    public async Task TheKeyAndTheSignIn_AreNeverInTheDatabase_OrTheLog()
    {
        var pc = await DeviceAsync("pc");
        await pc.Cloud.SignInAsync();
        await pc.Cloud.SetPassphraseAsync(Passphrase);
        await pc.Cloud.BackUpAsync(force: false);

        var key = CloudKey.FromBytes(pc.Secrets.Read(SecretStore.CloudKeyName))!;
        var keyHex = Convert.ToHexString(key.Key);
        var inventory = await pc.InventoryAsync();
        var everything = string.Join('\n', inventory.Tables.Values.SelectMany(t => t.Rows.Values).SelectMany(r => r.Values));
        Assert.DoesNotContain(keyHex, everything, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Passphrase, everything, StringComparison.Ordinal);
        Assert.DoesNotContain(Passphrase, pc.Log.All, StringComparison.Ordinal);

        // On disk the key file is what the protector made, not the key.
        var onDisk = await File.ReadAllBytesAsync(Path.Combine(pc.Secrets.Folder, SecretStore.CloudKeyName + ".bin"));
        Assert.DoesNotContain(keyHex, Convert.ToHexString(onDisk), StringComparison.Ordinal);
        var state = await File.ReadAllTextAsync(Path.Combine(pc.Paths.DataDirectory, "Cloud", "state.json"));
        Assert.DoesNotContain(keyHex, state, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AKeyCopiedFromAnotherDevice_IsNoKey()
    {
        var pc = await DeviceAsync("pc");
        await pc.Cloud.SignInAsync();
        await pc.Cloud.SetPassphraseAsync(Passphrase);
        await File.WriteAllBytesAsync(Path.Combine(pc.Secrets.Folder, SecretStore.CloudKeyName + ".bin"), [1, 2, 3]);

        Assert.False(pc.Cloud.Status.HasPassphrase);
        Assert.Contains("could not be unlocked", pc.Log.All, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OldBackups_ArePruned_TenNewestAndOnePerMonth_AndOtherFilesAreLeftAlone()
    {
        var pc = await DeviceAsync("pc");
        await pc.Cloud.SignInAsync();
        await pc.Cloud.SetPassphraseAsync(Passphrase);
        Directory.CreateDirectory(CloudFolder);
        await File.WriteAllTextAsync(Path.Combine(CloudFolder, "my notes.txt"), "mine");

        var start = new DateTime(2025, 1, 10, 9, 0, 0, DateTimeKind.Utc);
        for (var day = 0; day < 400; day += 7)
        {
            pc.Clock.UtcNow = start.AddDays(day);
            await pc.AddEntryAsync(day + 1);
            Assert.Equal(CloudBackupOutcome.Uploaded, await pc.Cloud.BackUpAsync(force: false));
        }

        var kept = await pc.Cloud.ListBackupsAsync();
        var expected = CloudBackupService.Keep(kept, pc.Clock.UtcNow);
        Assert.Equal(expected.Count, kept.Count);
        Assert.Equal(kept.Count, pc.Cloud.Status.BackupsKept);
        Assert.True(kept.Count is > 10 and <= 22);
        Assert.Contains("my notes.txt", CloudFiles());

        // Each of the last twelve months still has one.
        var months = kept.Select(b => (b.CreatedUtc.Year, b.CreatedUtc.Month)).Distinct().Count();
        Assert.True(months >= 12);
    }

    [Fact]
    public void TheRetentionRule_KeepsTheNewestTen_AndTheNewestOfEachOfTwelveMonths()
    {
        var now = new DateTime(2026, 11, 22, 12, 0, 0, DateTimeKind.Utc);
        var backups = Enumerable.Range(0, 60)
            .Select(i => now.AddDays(-i * 9))
            .Select(t => new CloudBackup(new CloudFile(CloudBackupService.BackupName(t), 1, t), t))
            .ToList();

        var keep = CloudBackupService.Keep(backups, now);

        Assert.All(backups.Take(10), b => Assert.Contains(b.Name, keep));
        var lastYear = backups.Where(b => b.CreatedUtc >= new DateTime(2025, 12, 1, 0, 0, 0, DateTimeKind.Utc));
        foreach (var month in lastYear.GroupBy(b => (b.CreatedUtc.Year, b.CreatedUtc.Month)))
        {
            Assert.Contains(month.First().Name, keep);
        }

        Assert.DoesNotContain(backups[^1].Name, keep);
    }

    [Fact]
    public void BackupNames_ReadBackTheirTime_AndOtherNamesAreNotBackups()
    {
        var at = new DateTime(2026, 11, 22, 9, 30, 5, DateTimeKind.Utc);

        Assert.Equal("Saldo backup 2026-11-22 09.30.05 UTC.saldo", CloudBackupService.BackupName(at));
        Assert.Equal(at, CloudBackupService.ParseBackupName(CloudBackupService.BackupName(at)));
        Assert.Null(CloudBackupService.ParseBackupName(CloudBackupService.CheckFileName));
        Assert.Null(CloudBackupService.ParseBackupName("Saldo backup tomorrow UTC.saldo"));
    }

    private sealed class SyncProgress(List<(int, int)> steps) : IProgress<(int Done, int Total)>
    {
        public void Report((int Done, int Total) value) => steps.Add(value);
    }

    /// <summary>One device: a data folder of its own, its backups, its secrets, and the shared cloud folder.</summary>
    private sealed class CloudDevice : IDisposable
    {
        private readonly ServiceProvider _services;

        public CloudDevice(string folder, FolderCloudStorage cloud)
        {
            Directory.CreateDirectory(folder);
            Paths = AppPathsOptions.In(folder);
            var services = new ServiceCollection();
            services.AddDbContextFactory<SaldoDbContext>(o => o.UseSqlite(Paths.ConnectionString));
            _services = services.BuildServiceProvider();
            Factory = _services.GetRequiredService<IDbContextFactory<SaldoDbContext>>();
            Backups = new BackupService(Factory, Paths, Clock, Log);
            Secrets = new SecretStore(Path.Combine(folder, "Keys"), new TestProtector(), Log);
            Storage = new FlakyStorage(cloud);
            Connector = new TestConnector(Storage);
            Cloud = new CloudBackupService(Connector, Backups, Secrets, Paths, Clock, Log) { KeyIterations = FewIterations };
        }

        public AppPathsOptions Paths { get; }

        public FakeDateTimeProvider Clock { get; } = new(new DateOnly(2026, 11, 22));

        public ListLog Log { get; } = new();

        public IDbContextFactory<SaldoDbContext> Factory { get; }

        public BackupService Backups { get; }

        public SecretStore Secrets { get; }

        public FlakyStorage Storage { get; }

        public TestConnector Connector { get; }

        public CloudBackupService Cloud { get; }

        public string TempFolder
        {
            get
            {
                var folder = Path.Combine(Paths.DataDirectory, "Cloud", "Temp");
                Directory.CreateDirectory(folder);
                return folder;
            }
        }

        /// <summary>The 0.4.0 golden database, brought up to date, as this device's ledger.</summary>
        public async Task UseGoldenLedgerAsync()
        {
            SqliteConnection.ClearAllPools();
            File.Copy(Path.Combine(AppContext.BaseDirectory, "Golden", "saldo-0.4.0.db"), Paths.DatabaseFilePath, overwrite: true);
            await using var context = await Factory.CreateDbContextAsync();
            await context.Database.MigrateAsync();
        }

        public async Task AddEntryAsync(decimal amount)
        {
            var category = (await new CategoryService(Factory, Clock).GetActiveCategoriesAsync()).First(c => c.PortfolioCategory == PortfolioCategory.None);
            await new EntryService(Factory, Clock).AddEntryAsync(new EntryDraft
            {
                Date = new DateOnly(2026, 11, 1),
                Amount = amount,
                Type = EntryType.Expense,
                CategoryId = category.Id,
            });
        }

        /// <summary>The data as it is now: read through a consistent copy, so the write-ahead log is included.</summary>
        public async Task<DatabaseInventory> InventoryAsync()
        {
            var copy = Path.Combine(Paths.DataDirectory, $"inventory-{Guid.NewGuid():N}.db");
            await Backups.SaveCopyAsync(copy);
            var inventory = DatabaseInventory.Read(copy);
            SqliteConnection.ClearAllPools();
            return inventory;
        }

        public void Dispose() => _services.Dispose();
    }
}
