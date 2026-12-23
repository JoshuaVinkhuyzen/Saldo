using System.IO.Compression;
using System.Text;
using Microsoft.Data.Sqlite;
using Saldo.Core.Cloud.Sync;
using Saldo.Core.Entities;
using Saldo.Core.Safety;
using Saldo.Core.Tests.TestSupport;
using Saldo.Core.Transfer;

namespace Saldo.Core.Tests;

/// <summary>
/// Balance checks travel as every row does: in the export (<c>balance-checks.csv</c>, since format 2),
/// back through import and its undo, in the inventory, and between devices through sync, where two
/// on one day keep the later and set the other aside.
/// </summary>
public sealed class BalanceCheckTransferTests : IDisposable
{
    private static readonly DateOnly Today = SqliteTestDatabase.DefaultToday;

    private readonly SqliteTestDatabase _source = new();
    private readonly SqliteTestDatabase _target = new();
    private readonly SyncTestCloud _cloud = new();

    public void Dispose()
    {
        _source.Dispose();
        _target.Dispose();
        _cloud.Dispose();
    }

    private async Task SeedWithChecksAsync()
    {
        await TransferSupport.SeedAsync(_source);
        await _source.BalanceChecks.SaveAsync(5_230.10m, new DateOnly(2026, 2, 14));
        await _source.BalanceChecks.SaveAsync(4_900m, new DateOnly(2026, 6, 1));
    }

    // ---- export and import --------------------------------------------------------------------

    [Fact]
    public async Task The_export_holds_the_checks_and_they_come_back_value_for_value()
    {
        await SeedWithChecksAsync();
        var data = await TransferSupport.ExportAsync(_source);
        Assert.Equal(2, data.BalanceChecks.Count);

        var result = await TransferSupport.Import(_target).ApplyAsync(data, new ImportChoices { ApplySettings = true });

        Assert.Equal(2, result.BalanceChecks);
        var target = UidView.Of(_target.DatabaseFilePath);
        Assert.Equal(2, target.Rows["BalanceChecks"].Count);
        Assert.Empty(UidView.Of(_source.DatabaseFilePath).Differences(target));
        Assert.Equal(
            (await _source.Analytics.GetCumulativeAsync(null, Today)).Closing,
            (await _target.Analytics.GetCumulativeAsync(null, Today)).Closing);
    }

    [Fact]
    public async Task The_export_is_format_3_and_a_format_1_export_still_reads()
    {
        await SeedWithChecksAsync();
        var path = Path.Combine(_source.TempDirectory, "export.zip");
        await TransferSupport.Import(_source).ExportAsync(path, "0.5.0");
        Assert.Equal(3, SaldoExport.FormatVersion);

        var older = Path.Combine(_source.TempDirectory, "older.zip");
        File.Copy(path, older);
        using (var zip = ZipFile.Open(older, ZipArchiveMode.Update))
        {
            var manifest = zip.GetEntry(SaldoExport.ManifestFile)!;
            string text;
            using (var reader = new StreamReader(manifest.Open()))
            {
                text = reader.ReadToEnd();
            }

            Assert.Contains("\"formatVersion\": 3", text);
            Assert.Contains("\"balanceChecks\": 2", text);
            manifest.Delete();
            using (var writer = new StreamWriter(zip.CreateEntry(SaldoExport.ManifestFile).Open(), new UTF8Encoding(false)))
            {
                writer.Write(text.Replace("\"formatVersion\": 3", "\"formatVersion\": 1", StringComparison.Ordinal));
            }

            zip.GetEntry(SaldoExport.BalanceChecksFile)!.Delete();
        }

        var data = SaldoExport.Read(await File.ReadAllBytesAsync(older), "older.zip");
        Assert.Empty(data.BalanceChecks);
        Assert.NotEmpty(data.Entries);
    }

    [Fact]
    public async Task Import_keeps_the_ledgers_own_check_on_a_day_and_leaves_out_what_breaks_the_rules()
    {
        await SeedWithChecksAsync();
        var data = await TransferSupport.ExportAsync(_source);

        // The target has its own starting balance (later than the file's) and a check on one of the file's days.
        await _target.StartingBalance.SetAsync(100m, new DateOnly(2026, 3, 1));
        await _target.BalanceChecks.SaveAsync(1m, new DateOnly(2026, 6, 1));

        var plan = await TransferSupport.Import(_target).PlanAsync(data, new ImportChoices());
        Assert.Equal(0, plan.BalanceChecksToAdd);
        Assert.Equal(
            ["A balance check can't be dated before the starting balance.", "Saldo already has a value for this on that day, and keeps it."],
            plan.BalanceChecks.OrderBy(c => c.Incoming.Date).Select(c => c.Note!.Key));
    }

    [Fact]
    public async Task Importing_the_same_export_again_adds_no_check()
    {
        await SeedWithChecksAsync();
        var data = await TransferSupport.ExportAsync(_source);
        await TransferSupport.Import(_target).ApplyAsync(data, new ImportChoices());

        var plan = await TransferSupport.Import(_target).PlanAsync(data, new ImportChoices());
        Assert.All(plan.BalanceChecks, c => Assert.Equal(PlannedStatus.AlreadyThere, c.Status));
    }

    [Fact]
    public async Task Undo_of_an_import_takes_its_checks_back_but_keeps_one_changed_since()
    {
        await SeedWithChecksAsync();
        var data = await TransferSupport.ExportAsync(_source);
        await _target.Categories.CreateCategoryAsync("Something");
        SqliteConnection.ClearAllPools();
        var before = DatabaseInventory.Read(_target.DatabaseFilePath);

        var import = TransferSupport.Import(_target);
        var result = await import.ApplyAsync(data, new ImportChoices());
        await import.UndoAsync(result.BatchId);

        SqliteConnection.ClearAllPools();
        var differences = InventoryComparison.Compare(before, DatabaseInventory.Read(_target.DatabaseFilePath))
            .Where(d => d is not { Table: "DeletedRecords", What: "row added" })
            .ToList();
        Assert.Empty(differences);

        // Again, with one of the imported checks changed by hand since: that one stays.
        result = await import.ApplyAsync(data, new ImportChoices());
        var june = (await _target.BalanceChecks.GetAllAsync()).Single(c => c.Date == new DateOnly(2026, 6, 1));
        _target.Clock.UtcNow = _target.Clock.UtcNow.AddMinutes(5);
        await _target.BalanceChecks.SaveAsync(4_950m, june.Date, june.Id);
        var undone = await import.UndoAsync(result.BatchId);

        Assert.Equal(4_950m, Assert.Single(await _target.BalanceChecks.GetAllAsync()).Amount);
        Assert.True(undone.OthersKept >= 1);
    }

    // ---- the inventory ------------------------------------------------------------------------

    [Fact]
    public async Task The_inventory_reads_the_checks_and_its_running_total_agrees_with_the_services()
    {
        await SeedWithChecksAsync();
        SqliteConnection.ClearAllPools();
        var inventory = DatabaseInventory.Read(_source.DatabaseFilePath);
        Assert.Equal(2, inventory.Table("BalanceChecks")!.Rows.Count);

        foreach (var asOf in new[] { new DateOnly(2026, 1, 31), new DateOnly(2026, 2, 14), new DateOnly(2026, 4, 30), Today })
        {
            var rows = InventoryFigures.FromRows(inventory, asOf);
            var services = await InventoryFigures.FromServicesAsync(_source.DatabaseFilePath, asOf);
            Assert.Equal(services!.RunningTotal, rows.RunningTotal);
            Assert.Equal(2, rows.BalanceChecks);
        }

        Assert.Equal((new DateOnly(2026, 6, 1), 4_900m), InventoryFigures.FromRows(inventory, Today).LatestCheck);
        Assert.Null(InventoryFigures.FromRows(inventory, new DateOnly(2026, 1, 31)).LatestCheck);
    }

    // ---- sync ---------------------------------------------------------------------------------

    private async Task<(SyncTestDevice Pc, SyncTestDevice Phone)> TwoDevicesAsync()
    {
        var pc = _cloud.Device("PC");
        var phone = _cloud.Device("Phone");
        await pc.Db.Categories.EnsureFixedCategoriesAsync();
        await phone.Db.Categories.EnsureFixedCategoriesAsync();
        await pc.AddEntryAsync("Food", 25m, "Lunch", new DateOnly(2026, 6, 2));
        await pc.ConnectAsync();
        await pc.SyncedAsync();
        await phone.ConnectAsync();
        await phone.SyncedAsync();
        return (pc, phone);
    }

    [Fact]
    public async Task A_check_made_on_one_device_arrives_on_the_other_and_so_do_its_change_and_removal()
    {
        var (pc, phone) = await TwoDevicesAsync();

        pc.Later();
        await pc.Db.BalanceChecks.SaveAsync(3_000m, new DateOnly(2026, 6, 10));
        await pc.SyncedAsync();
        await phone.SyncedAsync();
        Assert.Equal(3_000m, Assert.Single(await phone.Db.BalanceChecks.GetAllAsync()).Amount);
        Assert.Equal(3_000m, (await phone.Db.EmergencyFund.EstimateSavedAsync()).Amount);
        await SyncTestCloud.AssertSameAsync(pc, phone);

        // Changed and moved on the phone.
        phone.Later();
        var there = Assert.Single(await phone.Db.BalanceChecks.GetAllAsync());
        await phone.Db.BalanceChecks.SaveAsync(3_100m, new DateOnly(2026, 6, 11), there.Id);
        await phone.SyncedAsync();
        await pc.SyncedAsync();
        var back = Assert.Single(await pc.Db.BalanceChecks.GetAllAsync());
        Assert.Equal((new DateOnly(2026, 6, 11), 3_100m), (back.Date, back.Amount));
        await SyncTestCloud.AssertSameAsync(pc, phone);

        // Removed on the PC.
        pc.Later();
        await pc.Db.BalanceChecks.DeleteAsync(back.Id);
        await pc.SyncedAsync();
        await phone.SyncedAsync();
        Assert.Empty(await phone.Db.BalanceChecks.GetAllAsync());
        await SyncTestCloud.AssertSameAsync(pc, phone);
    }

    [Fact]
    public async Task Two_checks_on_one_day_keep_the_later_and_the_other_can_be_put_back()
    {
        var (pc, phone) = await TwoDevicesAsync();
        var day = new DateOnly(2026, 6, 10);

        pc.Later(1);
        phone.Later(2);
        await pc.Db.BalanceChecks.SaveAsync(3_000m, day);
        await phone.Db.BalanceChecks.SaveAsync(3_050m, day);
        await pc.SyncedAsync();
        await phone.SyncedAsync();
        await pc.SyncedAsync();

        foreach (var device in new[] { pc, phone })
        {
            Assert.Equal(3_050m, Assert.Single(await device.Db.BalanceChecks.GetAllAsync()).Amount);
        }

        var conflict = Assert.Single(await pc.ConflictsAsync());
        Assert.Equal(SyncConflictKind.SameDay, conflict.Kind);
        Assert.Equal(SyncTables.BalanceChecks, conflict.Table);
        Assert.True(conflict.CanPutBack);
        Assert.Equal("3000", conflict.Lost!["Amount"]);
        await SyncTestCloud.AssertSameAsync(pc, phone);

        pc.Later(10);
        await pc.Sync.PutBackAsync(conflict.Id);
        await pc.SyncedAsync();
        await phone.SyncedAsync();
        Assert.Equal(3_000m, Assert.Single(await phone.Db.BalanceChecks.GetAllAsync()).Amount);
        await SyncTestCloud.AssertSameAsync(pc, phone);
    }

    [Fact]
    public async Task Two_devices_swapping_their_checks_days_end_the_same()
    {
        var (pc, phone) = await TwoDevicesAsync();
        pc.Later();
        await pc.Db.BalanceChecks.SaveAsync(1_000m, new DateOnly(2026, 6, 10));
        await pc.Db.BalanceChecks.SaveAsync(2_000m, new DateOnly(2026, 6, 12));
        await pc.SyncedAsync();
        await phone.SyncedAsync();

        // On the phone, the two trade days (by way of a third).
        phone.Later();
        var checks = (await phone.Db.BalanceChecks.GetAllAsync()).ToDictionary(c => c.Date);
        await phone.Db.BalanceChecks.SaveAsync(1_000m, new DateOnly(2026, 6, 11), checks[new DateOnly(2026, 6, 10)].Id);
        await phone.Db.BalanceChecks.SaveAsync(2_000m, new DateOnly(2026, 6, 10), checks[new DateOnly(2026, 6, 12)].Id);
        await phone.Db.BalanceChecks.SaveAsync(1_000m, new DateOnly(2026, 6, 12), checks[new DateOnly(2026, 6, 10)].Id);
        await phone.SyncedAsync();
        await pc.SyncedAsync();

        var onPc = (await pc.Db.BalanceChecks.GetAllAsync()).ToDictionary(c => c.Date, c => c.Amount);
        Assert.Equal(new Dictionary<DateOnly, decimal> { [new DateOnly(2026, 6, 10)] = 2_000m, [new DateOnly(2026, 6, 12)] = 1_000m }, onPc);
        await SyncTestCloud.AssertSameAsync(pc, phone);
    }
}
