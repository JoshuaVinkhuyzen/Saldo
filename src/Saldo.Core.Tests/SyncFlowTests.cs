using Microsoft.EntityFrameworkCore;
using Saldo.Core.Cloud;
using Saldo.Core.Cloud.Sync;
using Saldo.Core.Entities;
using Saldo.Core.Services;
using Saldo.Core.Tests.TestSupport;

namespace Saldo.Core.Tests;

/// <summary>
/// Sync between two devices (two data folders sharing one cloud folder): the first sync each way,
/// changes travelling, and the two ledgers identical value for value once both have synced.
/// </summary>
public sealed class SyncFlowTests : IDisposable
{
    private readonly SyncTestCloud _cloud = new();

    public void Dispose() => _cloud.Dispose();

    [Fact]
    public async Task The_first_device_puts_its_ledger_up_and_a_new_empty_one_takes_it()
    {
        var pc = _cloud.Device("PC");
        await TransferSupport.SeedAsync(pc.Db);
        await pc.ConnectAsync();
        var first = await pc.SyncedAsync();
        Assert.Equal(SyncOutcome.Synced, first.Outcome);

        // Up there: one file, encrypted, named after the device.
        var file = Assert.Single(_cloud.SyncFiles());
        var raw = await File.ReadAllBytesAsync(Path.Combine(_cloud.Folder, file));
        Assert.Equal("SALDOENC"u8.ToArray(), raw[..8]);
        Assert.DoesNotContain("Supermarket", System.Text.Encoding.Latin1.GetString(raw), StringComparison.Ordinal);

        // A new phone with nothing on it (the built-ins, as after the setup) takes the cloud's ledger.
        var phone = _cloud.Device("Phone");
        await phone.Db.Categories.EnsureFixedCategoriesAsync();
        await phone.ConnectAsync();
        var joined = await phone.SyncedAsync();

        Assert.True(joined.Changes.Entries);
        await SyncTestCloud.AssertSameAsync(pc, phone);
        Assert.Equal(2, _cloud.SyncFiles().Length);

        // A checked backup came first on both.
        Assert.Contains(await pc.Backups.ListBackupsAsync(), b => b.Kind == BackupKind.BeforeSync);
        Assert.Contains(await phone.Backups.ListBackupsAsync(), b => b.Kind == BackupKind.BeforeSync);
    }

    [Fact]
    public async Task A_change_on_either_device_reaches_the_other()
    {
        var (pc, phone) = await TwoDevicesAsync();

        var coffee = await phone.AddEntryAsync("Food", 3.20m, "Coffee");
        await phone.SyncedAsync();
        await pc.SyncedAsync();
        Assert.Equal(3.20m, (await pc.EntryAsync(coffee.Uid))!.Amount);

        pc.Later();
        await pc.EditAmountAsync(coffee.Uid, 3.40m);
        await pc.SyncedAsync();
        var back = await phone.SyncedAsync();
        Assert.True(back.Changes.Entries);
        Assert.Equal(3.40m, (await phone.EntryAsync(coffee.Uid))!.Amount);
        Assert.Empty(await phone.ConflictsAsync());

        pc.Later();
        await pc.DeleteEntryAsync(coffee.Uid);
        await pc.SyncedAsync();
        await phone.SyncedAsync();
        Assert.True((await phone.EntryAsync(coffee.Uid))!.IsDeleted);
        await SyncTestCloud.AssertSameAsync(pc, phone);
    }

    [Fact]
    public async Task A_sync_with_nothing_new_puts_nothing_up_and_changes_nothing()
    {
        var (pc, phone) = await TwoDevicesAsync();
        await pc.SyncedAsync();
        await phone.SyncedAsync();
        var writes = (pc.Storage.Writes, phone.Storage.Writes);
        var before = await pc.ViewAsync();

        var again = await pc.SyncedAsync();
        await phone.SyncedAsync();

        Assert.False(again.Changes.Any);
        Assert.Equal(writes, (pc.Storage.Writes, phone.Storage.Writes));
        Assert.Empty(before.Differences(await pc.ViewAsync()));
    }

    [Fact]
    public async Task Removals_for_good_travel_too()
    {
        var (pc, phone) = await TwoDevicesAsync();
        var investment = (await pc.Db.Categories.GetPortfolioCategoriesAsync(Enums.PortfolioCategory.Investment)).Single();
        var saved = await pc.Db.Investments.AddValuationAsync(investment.Id, null, new DateOnly(2026, 6, 1), 1_000m);
        Guid valuationUid;
        await using (var c = await pc.Db.ContextFactory.CreateDbContextAsync())
        {
            valuationUid = (await c.PortfolioValuations.SingleAsync(v => v.Id == saved.ValuationId)).Uid;
        }

        var unused = await pc.Db.Categories.CreateCategoryAsync("Never used here");
        await pc.SyncedAsync();
        await phone.SyncedAsync();

        pc.Later();
        await pc.Db.Investments.DeleteValuationAsync(saved.ValuationId);
        await pc.Db.Categories.DeleteCategoryAsync(unused.Id);
        await pc.SyncedAsync();
        await phone.SyncedAsync();

        await using var context = await phone.Db.ContextFactory.CreateDbContextAsync();
        Assert.False(await context.PortfolioValuations.AnyAsync(v => v.Uid == valuationUid));
        Assert.False(await context.Categories.AnyAsync(c => c.Uid == unused.Uid));
        Assert.True(await context.DeletedRecords.AnyAsync(d => d.Uid == unused.Uid));
        await SyncTestCloud.AssertSameAsync(pc, phone);
    }

    [Fact]
    public async Task Settings_the_user_chose_travel_and_the_formats_as_one()
    {
        var (pc, phone) = await TwoDevicesAsync();
        pc.Later();
        await pc.Db.Settings.SetAsync(SettingKeys.Language, "nl");
        await new FormatSettingsService(pc.Db.Settings).SaveAsync(Formatting.FormatSettings.Default with { CurrencySymbol = "US$", CurrencyCode = "USD" });
        await pc.Db.Settings.SetAsync(SettingKeys.ScreenRotation, "Landscape");
        await pc.SyncedAsync();

        var result = await phone.SyncedAsync();

        Assert.True(result.Changes.Settings);
        Assert.Equal("nl", await phone.Db.Settings.GetAsync(SettingKeys.Language));
        Assert.Equal("US$", (await new FormatSettingsService(phone.Db.Settings).LoadAsync()).CurrencySymbol);

        // What one device keeps about itself stays there.
        Assert.Null(await phone.Db.Settings.GetAsync(SettingKeys.ScreenRotation));
        await SyncTestCloud.AssertSameAsync(pc, phone);
    }

    [Fact]
    public async Task Each_device_keeps_its_own_theme()
    {
        // Joshua, 2026-12-06: Light on the PC, Dark on the phone. The theme stays on its device (0.6.0).
        var (pc, phone) = await TwoDevicesAsync();
        pc.Later();
        await pc.Db.Settings.SetAsync(SettingKeys.Theme, "Light");
        await phone.Db.Settings.SetAsync(SettingKeys.Theme, "Dark");
        await pc.SyncedAsync();
        await phone.SyncedAsync();
        await pc.SyncedAsync();

        Assert.Equal("Light", await pc.Db.Settings.GetAsync(SettingKeys.Theme));
        Assert.Equal("Dark", await phone.Db.Settings.GetAsync(SettingKeys.Theme));
        await using var context = await pc.Db.ContextFactory.CreateDbContextAsync();
        Assert.False(await context.SyncRows.AnyAsync(r => r.Key == SettingKeys.Theme));
    }

    [Fact]
    public async Task A_theme_synced_by_0_5_0_is_forgotten_not_removed()
    {
        // 0.5.0 shared the theme, so a device's SyncRows may still hold it. It must not be read as
        // removed here: that would take the theme from a device still on 0.5.0.
        var (pc, phone) = await TwoDevicesAsync();
        await pc.Db.Settings.SetAsync(SettingKeys.Language, "nl");
        await pc.SyncedAsync();
        await using (var context = await pc.Db.ContextFactory.CreateDbContextAsync())
        {
            var language = await context.SyncRows.SingleAsync(r => r.Key == SettingKeys.Language);
            context.SyncRows.Add(new SyncRow { Table = language.Table, Key = SettingKeys.Theme, Versions = language.Versions, Hash = language.Hash, Stamp = language.Stamp });
            await context.SaveChangesAsync();
        }

        pc.Later();
        await pc.SyncedAsync();

        await using (var context = await pc.Db.ContextFactory.CreateDbContextAsync())
        {
            Assert.False(await context.SyncRows.AnyAsync(r => r.Key == SettingKeys.Theme));
        }

        await phone.SyncedAsync();
        await SyncTestCloud.AssertSameAsync(pc, phone);
    }

    [Fact]
    public async Task An_import_on_one_device_reaches_the_other_and_so_does_its_undo()
    {
        var (pc, phone) = await TwoDevicesAsync();
        var csv = "Date,Amount,Description,Category\n2026-05-02,-12.50,Bakery,Food\n2026-05-03,-40.00,Fuel,Car\n";
        var data = TransferSupport.Read(csv);
        var import = TransferSupport.Import(pc.Db);
        var imported = await import.ApplyAsync(data, new Transfer.ImportChoices());
        await pc.SyncedAsync();
        await phone.SyncedAsync();
        Assert.Equal(await pc.CountEntriesAsync(), await phone.CountEntriesAsync());
        await SyncTestCloud.AssertSameAsync(pc, phone);

        pc.Later();
        var batch = (await import.RecentAsync()).Single();
        await import.UndoAsync(batch.Id);
        await pc.SyncedAsync();
        await phone.SyncedAsync();

        await using var context = await phone.Db.ContextFactory.CreateDbContextAsync();
        Assert.False(await context.Entries.IgnoreQueryFilters().AnyAsync(e => e.Description == "Bakery"));
        Assert.False(await context.Categories.AnyAsync(c => c.Name == "Car"));
        await SyncTestCloud.AssertSameAsync(pc, phone);
        Assert.True(imported.Entries > 0);
    }

    /// <summary>A PC with a seeded ledger and a phone that took it, both synced once.</summary>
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
        await SyncTestCloud.AssertSameAsync(pc, phone);
        return (pc, phone);
    }
}
