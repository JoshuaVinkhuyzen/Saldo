using Microsoft.EntityFrameworkCore;
using Saldo.Core.Cloud;
using Saldo.Core.Cloud.Sync;
using Saldo.Core.Entities;
using Saldo.Core.Enums;
using Saldo.Core.Services;
using Saldo.Core.Tests.TestSupport;

namespace Saldo.Core.Tests;

/// <summary>
/// Data-safety rule 5 where sync could go wrong: a device offline for a month, a wrong or changed
/// passphrase, an upload cut off, the first sync of a device that already holds data, and a database
/// restored from a backup. Each either syncs with nothing lost, or stops with nothing changed here.
/// </summary>
public sealed class SyncSafetyTests : IDisposable
{
    private readonly SyncTestCloud _cloud = new();

    public void Dispose() => _cloud.Dispose();

    [Fact]
    public async Task A_device_offline_for_a_month_catches_up_with_hundreds_of_changes_and_keeps_its_own()
    {
        var (pc, phone) = await TwoDevicesAsync();
        var rentUid = (await pc.AddEntryAsync("Housing", 800m, "Rent")).Uid;
        await pc.SyncedAsync();
        await phone.SyncedAsync();

        // The phone goes without a connection for a month; a sync then waits quietly.
        phone.Storage.FailEverything = CloudProblem.Offline;
        var before = await phone.ViewAsync();
        var offline = await phone.SyncAsync();
        Assert.Equal(SyncOutcome.Failed, offline.Outcome);
        Assert.Equal(SyncIssue.Offline, phone.Sync.Status.Issue);
        Assert.Empty(before.Differences(await phone.ViewAsync()));

        // Meanwhile the PC makes hundreds of changes, syncing as it goes.
        var added = new List<Guid>();
        for (var day = 0; day < 30; day++)
        {
            pc.Later(24 * 60);
            for (var i = 0; i < 10; i++)
            {
                added.Add((await pc.AddEntryAsync(i % 2 == 0 ? "Food" : "Transport", 5m + day + i / 10m, $"Day {day} #{i}", new DateOnly(2026, 6, 1).AddDays(day))).Uid);
            }

            await pc.EditAmountAsync(added[day * 10], 99m + day);
            await pc.DeleteEntryAsync(added[day * 10 + 1]);
            if (day % 7 == 0)
            {
                await pc.SyncedAsync();
            }
        }

        await pc.SyncedAsync();

        // The phone made changes of its own while offline.
        phone.Later(24 * 60 * 10);
        var phoneOwn = await phone.AddEntryAsync("Food", 7.77m, "Market, offline");
        await phone.EditAmountAsync(rentUid, 810m);

        phone.Storage.FailEverything = null;
        await phone.SyncedAsync();
        await pc.SyncedAsync();

        Assert.Equal(810m, (await pc.EntryAsync(rentUid))!.Amount);
        Assert.NotNull(await pc.EntryAsync(phoneOwn.Uid));
        foreach (var uid in added)
        {
            Assert.NotNull(await phone.EntryAsync(uid));
        }

        Assert.Empty(await phone.ConflictsAsync());
        await SyncTestCloud.AssertSameAsync(pc, phone);
        Assert.Null(phone.Sync.Status.Issue);
    }

    [Fact]
    public async Task A_wrong_passphrase_is_refused_and_a_wrong_key_here_stops_sync_with_nothing_changed()
    {
        var (pc, phone) = await TwoDevicesAsync();
        await pc.AddEntryAsync("Food", 12m, "After");
        await pc.SyncedAsync();

        // Typed wrong on a new device: refused, nothing kept.
        var tablet = _cloud.Device("Tablet");
        await tablet.Cloud.SignInAsync();
        await Assert.ThrowsAsync<WrongPassphraseException>(() => tablet.Cloud.UnlockAsync("not the passphrase at all"));
        Assert.Equal(SyncOutcome.Skipped, (await tablet.Sync.SyncAsync()).Outcome);

        // A device holding a key the cloud's files don't open with: sync stops before anything here changes.
        phone.Secrets.Write(SecretStore.CloudKeyName, CloudKey.Create("another passphrase", SyncTestDevice.FewIterations).ToBytes());
        var before = await phone.ViewAsync();
        var files = _cloud.Files();
        var result = await phone.SyncAsync();

        Assert.Equal(SyncOutcome.Failed, result.Outcome);
        Assert.Equal(SyncIssue.PassphraseChanged, phone.Sync.Status.Issue);
        Assert.Equal(CloudIssue.PassphraseChanged, phone.Cloud.Status.Issue);
        Assert.Empty(before.Differences(await phone.ViewAsync()));
        Assert.Equal(files, _cloud.Files());
    }

    [Fact]
    public async Task A_passphrase_changed_on_the_other_device_stops_sync_here_until_the_new_one_is_typed()
    {
        var (pc, phone) = await TwoDevicesAsync();
        await pc.Cloud.ChangePassphraseAsync("the new passphrase, longer");
        pc.Later();
        var fromPc = await pc.AddEntryAsync("Food", 30m, "After the change");
        await pc.SyncedAsync();

        // The phone, still on the old one, changes something and tries: it stops, nothing changes.
        phone.Later(2);
        var fromPhone = await phone.AddEntryAsync("Food", 40m, "Phone, old passphrase");
        var before = await phone.ViewAsync();
        Assert.Equal(SyncOutcome.Failed, (await phone.SyncAsync()).Outcome);
        Assert.Equal(SyncIssue.PassphraseChanged, phone.Sync.Status.Issue);
        Assert.Empty(before.Differences(await phone.ViewAsync()));

        // The PC carries on meanwhile, the phone's old file left alone.
        Assert.Equal(SyncOutcome.Synced, (await pc.SyncAsync()).Outcome);

        // Given the new one, the phone syncs, and its change made meanwhile goes over.
        await phone.Cloud.UnlockAsync("the new passphrase, longer");
        await phone.SyncedAsync();
        await pc.SyncedAsync();
        Assert.NotNull(await phone.EntryAsync(fromPc.Uid));
        Assert.NotNull(await pc.EntryAsync(fromPhone.Uid));
        await SyncTestCloud.AssertSameAsync(pc, phone);
        Assert.Equal(0, pc.Sync.Status.DevicesOnOtherPassphrase);
    }

    [Fact]
    public async Task An_upload_cut_off_leaves_the_last_file_whole_and_goes_up_next_time()
    {
        var (pc, phone) = await TwoDevicesAsync();
        var files = _cloud.SyncFiles();
        var coffee = await pc.AddEntryAsync("Food", 3m, "Coffee");

        pc.Storage.FailWrites = CloudProblem.Offline;
        var cut = await pc.SyncAsync();
        Assert.Equal(SyncOutcome.Failed, cut.Outcome);
        Assert.Equal(files, _cloud.SyncFiles());
        Assert.DoesNotContain(_cloud.Files(), f => f.EndsWith(".partial", StringComparison.Ordinal));

        // The other device sees the last whole file, and nothing new.
        var meanwhile = await phone.SyncedAsync();
        Assert.False(meanwhile.Changes.Any);

        pc.Storage.FailWrites = null;
        await pc.SyncedAsync();
        await phone.SyncedAsync();
        Assert.NotNull(await phone.EntryAsync(coffee.Uid));
        await SyncTestCloud.AssertSameAsync(pc, phone);
    }

    [Fact]
    public async Task A_damaged_file_from_another_device_is_left_out_and_the_rest_syncs()
    {
        var (pc, phone) = await TwoDevicesAsync();
        var pcFile = Path.Combine(_cloud.Folder, Assert.Single(_cloud.SyncFiles(), f => SyncFileData.ParseName(f)!.Value.Device != PhoneId(phone)));
        var bytes = await File.ReadAllBytesAsync(pcFile);

        // Cut in half, under a newer name, as if half an upload had landed.
        var name = SyncFileData.ParseName(Path.GetFileName(pcFile))!.Value;
        await File.WriteAllBytesAsync(Path.Combine(_cloud.Folder, SyncFileData.FileName(name.Device, name.Counter + 5)), bytes[..(bytes.Length / 2)]);

        var result = await phone.SyncAsync();
        Assert.Equal(SyncOutcome.Synced, result.Outcome);
        Assert.False(result.Changes.Any);
        Assert.Contains("could not be read", phone.Log.All, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Both_with_data_the_first_sync_asks_and_changes_nothing_until_the_user_chooses_to_merge()
    {
        var pc = await DeviceWithLedgerAsync("PC", "Rent", 800m);
        await pc.SyncedAsync();
        var phone = await DeviceWithLedgerAsync("Phone", "Groceries", 60m);
        var before = await phone.ViewAsync();

        var asked = await phone.SyncAsync();
        Assert.Equal(SyncOutcome.NeedsChoice, asked.Outcome);
        Assert.True(phone.Sync.Status.NeedsChoice);
        Assert.Empty(before.Differences(await phone.ViewAsync()));
        Assert.DoesNotContain(await phone.Backups.ListBackupsAsync(), b => b.Kind == BackupKind.BeforeSync);

        // What the question shows (0.6.0): what each side holds, and who wrote the cloud's.
        var join = phone.Sync.Status.Join;
        Assert.NotNull(join);
        Assert.Equal(1, join.LocalEntries);
        Assert.NotNull(join.LocalChangedUtc);
        Assert.Equal(1, join.CloudEntries);
        Assert.NotNull(join.CloudWrittenUtc);
        Assert.Equal(["PC"], join.CloudDevices);

        var merged = await phone.SyncedAsync(JoinChoice.Merge);
        await pc.SyncedAsync();

        Assert.Contains(await phone.Backups.ListBackupsAsync(), b => b.Kind == BackupKind.BeforeSync);
        Assert.False(phone.Sync.Status.NeedsChoice);
        Assert.Null(phone.Sync.Status.Join);
        Assert.True(merged.Changes.Entries);
        foreach (var device in new[] { pc, phone })
        {
            await using var context = await device.Db.ContextFactory.CreateDbContextAsync();
            Assert.True(await context.Entries.AnyAsync(e => e.Description == "Rent"));
            Assert.True(await context.Entries.AnyAsync(e => e.Description == "Groceries"));

            // Both made "Housing": one category now, holding both entries.
            Assert.Single(await context.Categories.Where(c => c.Name == "Housing").ToListAsync());
        }

        await SyncTestCloud.AssertSameAsync(pc, phone);
    }

    [Fact]
    public async Task Both_with_data_replace_puts_the_clouds_ledger_on_the_device_after_a_backup_of_its_own()
    {
        var pc = await DeviceWithLedgerAsync("PC", "Rent", 800m);
        await pc.SyncedAsync();
        var phone = await DeviceWithLedgerAsync("Phone", "Groceries", 60m);
        await phone.Db.Settings.SetAsync(SettingKeys.Language, "id");
        await phone.Db.Settings.SetAsync(SettingKeys.Theme, "Midnight");

        await phone.SyncedAsync(JoinChoice.Replace);

        await SyncTestCloud.AssertSameAsync(pc, phone);
        await using (var context = await phone.Db.ContextFactory.CreateDbContextAsync())
        {
            Assert.False(await context.Entries.AnyAsync(e => e.Description == "Groceries"));
        }

        Assert.Null(await phone.Db.Settings.GetAsync(SettingKeys.Language));

        // The theme is the phone's own (0.6.0): replacing the ledger leaves it.
        Assert.Equal("Midnight", await phone.Db.Settings.GetAsync(SettingKeys.Theme));

        // What the phone had is in the backup made first, and never reached the PC.
        var backup = Assert.Single(await phone.Backups.ListBackupsAsync(), b => b.Kind == BackupKind.BeforeSync);
        Assert.Contains(UidView.Of(backup.Path).Rows["Entries"].Values, e => e["Description"] == "Groceries");
        await pc.SyncedAsync();
        await using (var context = await pc.Db.ContextFactory.CreateDbContextAsync())
        {
            Assert.False(await context.Entries.AnyAsync(e => e.Description == "Groceries"));
        }
    }

    [Fact]
    public async Task A_database_restored_from_a_backup_joins_again_and_loses_nothing()
    {
        var (pc, phone) = await TwoDevicesAsync();
        var backup = await pc.Backups.CreateBackupAsync(BackupKind.Manual);
        var later = await pc.AddEntryAsync("Food", 55m, "Made after the backup");
        await pc.SyncedAsync();
        await phone.SyncedAsync();
        var oldFiles = _cloud.SyncFiles();

        // The PC goes back to the backup: its database is behind its own file in the cloud.
        await pc.Backups.RestoreAsync(backup);
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        var asked = await pc.SyncAsync();
        Assert.Equal(SyncOutcome.NeedsChoice, asked.Outcome);

        await pc.SyncedAsync(JoinChoice.Merge);
        await phone.SyncedAsync();

        // Merging brings back what was made after the backup; the PC's old file went, a new one came.
        Assert.NotNull(await pc.EntryAsync(later.Uid));
        Assert.Equal(2, _cloud.SyncFiles().Length);
        Assert.NotEqual(oldFiles.OrderBy(f => f), _cloud.SyncFiles().OrderBy(f => f));
        await SyncTestCloud.AssertSameAsync(pc, phone);
    }

    // ---- helpers ----------------------------------------------------------------------------------

    private static Guid PhoneId(SyncTestDevice phone)
    {
        using var context = phone.Db.ContextFactory.CreateDbContext();
        return context.SyncStates.Single().DeviceId;
    }

    private async Task<SyncTestDevice> DeviceWithLedgerAsync(string name, string description, decimal amount)
    {
        var device = _cloud.Device(name);
        await device.Db.Categories.EnsureFixedCategoriesAsync();
        await device.AddEntryAsync("Housing", amount, description);
        await device.ConnectAsync();
        return device;
    }

    private async Task<(SyncTestDevice Pc, SyncTestDevice Phone)> TwoDevicesAsync()
    {
        var pc = _cloud.Device("PC");
        await TransferSupport.SeedAsync(pc.Db);
        await pc.ConnectAsync();
        await pc.SyncedAsync();
        var phone = _cloud.Device("Phone");
        await phone.Db.Categories.EnsureFixedCategoriesAsync();
        await phone.ConnectAsync();
        await phone.SyncedAsync();
        return (pc, phone);
    }
}
