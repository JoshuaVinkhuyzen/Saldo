using Microsoft.EntityFrameworkCore;
using Saldo.Core.Cloud.Sync;
using Saldo.Core.Entities;
using Saldo.Core.Enums;
using Saldo.Core.Tests.TestSupport;

namespace Saldo.Core.Tests;

/// <summary>
/// Data-safety rule 5, sync never loses a change: two devices change the same thing before either
/// sees the other's change. The later change wins, the other is kept as a conflict on both devices
/// and can be put back, and afterwards both hold the same ledger value for value.
/// </summary>
public sealed class SyncConflictTests : IDisposable
{
    private readonly SyncTestCloud _cloud = new();

    public void Dispose() => _cloud.Dispose();

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Conflicting_edits_keep_the_later_and_the_other_can_be_put_back(bool phoneIsLater)
    {
        var (pc, phone, rent) = await TwoDevicesWithAnEntryAsync();

        // Both change the same entry, neither having seen the other's change.
        pc.Later(phoneIsLater ? 1 : 5);
        phone.Later(phoneIsLater ? 5 : 1);
        await pc.EditAmountAsync(rent, 801m, "PC's");
        await phone.EditAmountAsync(rent, 802m, "Phone's");

        // Either may sync first.
        await pc.SyncedAsync();
        await phone.SyncedAsync();
        await pc.SyncedAsync();

        var (later, earlier) = phoneIsLater ? (802m, 801m) : (801m, 802m);
        Assert.Equal(later, (await pc.EntryAsync(rent))!.Amount);
        Assert.Equal(later, (await phone.EntryAsync(rent))!.Amount);
        await SyncTestCloud.AssertSameAsync(pc, phone);

        // The one that lost is kept, on both devices, as one conflict.
        foreach (var device in new[] { pc, phone })
        {
            var conflict = Assert.Single(await device.ConflictsAsync());
            Assert.Equal(SyncConflictKind.Edited, conflict.Kind);
            Assert.Equal(SyncLedger.Number(earlier), conflict.Lost!["Amount"]);
            Assert.Equal(SyncLedger.Number(later), conflict.Won!["Amount"]);
            Assert.True(conflict.CanPutBack);
        }

        // Put back on the device whose change lost; it travels like any change.
        var loser = phoneIsLater ? pc : phone;
        var winner = phoneIsLater ? phone : pc;
        loser.Later(10);
        await loser.Sync.PutBackAsync((await loser.ConflictsAsync()).Single().Id);
        Assert.Equal(earlier, (await loser.EntryAsync(rent))!.Amount);
        await loser.SyncedAsync();
        await winner.SyncedAsync();
        Assert.Equal(earlier, (await winner.EntryAsync(rent))!.Amount);

        // The version it replaced is in the conflict now, so even that can be undone.
        var after = Assert.Single(await winner.ConflictsAsync());
        Assert.Equal(SyncConflictStatus.PutBack, after.Status);
        Assert.Equal(SyncLedger.Number(later), after.Lost!["Amount"]);
        await SyncTestCloud.AssertSameAsync(pc, phone);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_delete_against_an_edit_keeps_the_later_and_the_other_is_kept(bool deleteIsLater)
    {
        var (pc, phone, rent) = await TwoDevicesWithAnEntryAsync();

        pc.Later(deleteIsLater ? 5 : 1);
        phone.Later(deleteIsLater ? 1 : 5);
        await pc.DeleteEntryAsync(rent);
        await phone.EditAmountAsync(rent, 850m);

        await phone.SyncedAsync();
        await pc.SyncedAsync();
        await phone.SyncedAsync();

        var entry = (await phone.EntryAsync(rent))!;
        Assert.Equal(deleteIsLater, entry.IsDeleted);
        await SyncTestCloud.AssertSameAsync(pc, phone);

        var conflict = Assert.Single(await pc.ConflictsAsync());
        Assert.Equal(deleteIsLater ? "false" : "true", conflict.Lost!["Deleted"]);

        // Put back: the edit comes back from the bin, or the delete is done again.
        await pc.Sync.PutBackAsync(conflict.Id);
        await pc.SyncedAsync();
        await phone.SyncedAsync();
        entry = (await phone.EntryAsync(rent))!;
        Assert.Equal(!deleteIsLater, entry.IsDeleted);
        if (deleteIsLater)
        {
            Assert.Equal(850m, entry.Amount);
        }

        await SyncTestCloud.AssertSameAsync(pc, phone);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_removal_for_good_against_an_edit_keeps_the_later(bool removalIsLater)
    {
        var (pc, phone, _) = await TwoDevicesWithAnEntryAsync();
        var investment = (await pc.Db.Categories.GetPortfolioCategoriesAsync(PortfolioCategory.Investment)).Single();
        var saved = await pc.Db.Investments.AddValuationAsync(investment.Id, null, new DateOnly(2026, 6, 1), 1_000m);
        var uid = await ValuationUidAsync(pc, saved.ValuationId);
        await pc.SyncedAsync();
        await phone.SyncedAsync();

        pc.Later(removalIsLater ? 5 : 1);
        phone.Later(removalIsLater ? 1 : 5);
        await pc.Db.Investments.DeleteValuationAsync(saved.ValuationId);
        var onPhone = await ValuationIdAsync(phone, uid);
        await phone.Db.Investments.UpdateValuationAsync(onPhone!.Value, investment.Id, null, new DateOnly(2026, 6, 1), 1_100m);

        await pc.SyncedAsync();
        await phone.SyncedAsync();
        await pc.SyncedAsync();

        Assert.Equal(removalIsLater, await ValuationIdAsync(pc, uid) is null);
        Assert.Equal(removalIsLater, await ValuationIdAsync(phone, uid) is null);
        var conflict = Assert.Single(await phone.ConflictsAsync());
        Assert.Equal(removalIsLater ? "1100" : null, conflict.Lost!["Value"]);
        Assert.Equal(!removalIsLater, conflict.Lost.Deleted);
        await SyncTestCloud.AssertSameAsync(pc, phone);

        // The removed valuation comes back whole; or the removal is done again.
        await phone.Sync.PutBackAsync(conflict.Id);
        await phone.SyncedAsync();
        await pc.SyncedAsync();
        Assert.Equal(!removalIsLater, await ValuationIdAsync(pc, uid) is null);
        await SyncTestCloud.AssertSameAsync(pc, phone);
    }

    [Fact]
    public async Task Two_categories_of_one_name_become_one_with_everything_in_it()
    {
        var (pc, phone, _) = await TwoDevicesWithAnEntryAsync();

        // Each device makes its own "Pets", before either has seen the other's.
        pc.Later(1);
        phone.Later(2);
        var pcPets = await pc.Db.Categories.CreateCategoryAsync("Pets", "#112233");
        var phonePets = await phone.Db.Categories.CreateCategoryAsync("pets", "#445566");
        await pc.Db.Categories.CreateSubcategoryAsync(pcPets.Id, "Food");
        await phone.Db.Categories.CreateSubcategoryAsync(phonePets.Id, "food");
        await pc.AddEntryAsync("Pets", 10m, "Kibble");
        await phone.AddEntryAsync("pets", 20m, "Vet");

        await pc.SyncedAsync();
        await phone.SyncedAsync();
        await pc.SyncedAsync();

        foreach (var device in new[] { pc, phone })
        {
            await using var context = await device.Db.ContextFactory.CreateDbContextAsync();
            var pets = await context.Categories.Where(c => c.Name == "Pets" || c.Name == "pets").ToListAsync();
            var kept = Assert.Single(pets);
            Assert.Equal(pcPets.Uid, kept.Uid);
            Assert.Equal(2, await context.Entries.CountAsync(e => e.CategoryId == kept.Id));
            Assert.Single(await context.Subcategories.Where(s => s.CategoryId == kept.Id).ToListAsync());
            Assert.Contains(await device.ConflictsAsync(), c => c.Kind == SyncConflictKind.Merged && c.Lost!["Color"] == "#445566");
        }

        await SyncTestCloud.AssertSameAsync(pc, phone);
    }

    [Fact]
    public async Task Two_valuations_of_one_holding_on_one_day_keep_the_later_and_the_other_can_come_back()
    {
        var (pc, phone, _) = await TwoDevicesWithAnEntryAsync();
        var investment = (await pc.Db.Categories.GetPortfolioCategoriesAsync(PortfolioCategory.Investment)).Single();
        var day = new DateOnly(2026, 6, 30);

        pc.Later(1);
        phone.Later(2);
        await pc.Db.Investments.AddValuationAsync(investment.Id, null, day, 5_000m, "From the PC");
        await phone.Db.Investments.AddValuationAsync(investment.Id, null, day, 5_200m, "From the phone");

        await pc.SyncedAsync();
        await phone.SyncedAsync();
        await pc.SyncedAsync();

        foreach (var device in new[] { pc, phone })
        {
            var kept = Assert.Single(await device.Db.Investments.GetAllValuationsAsync(investment.Id), v => v.Date == day);
            Assert.Equal(5_200m, kept.Value);
        }

        var conflict = Assert.Single(await pc.ConflictsAsync());
        Assert.Equal(SyncConflictKind.SameDay, conflict.Kind);
        Assert.Equal("From the PC", conflict.Lost!["Notes"]);
        await SyncTestCloud.AssertSameAsync(pc, phone);

        pc.Later(10);
        await pc.Sync.PutBackAsync(conflict.Id);
        await pc.SyncedAsync();
        await phone.SyncedAsync();
        var back = Assert.Single(await phone.Db.Investments.GetAllValuationsAsync(investment.Id), v => v.Date == day);
        Assert.Equal(5_000m, back.Value);
        await SyncTestCloud.AssertSameAsync(pc, phone);
    }

    [Fact]
    public async Task Two_starting_balances_keep_the_later_and_the_other_can_come_back()
    {
        var pc = _cloud.Device("PC");
        var phone = _cloud.Device("Phone");
        await pc.Db.Categories.EnsureFixedCategoriesAsync();
        await phone.Db.Categories.EnsureFixedCategoriesAsync();
        await pc.ConnectAsync();
        await pc.SyncedAsync();
        await phone.ConnectAsync();
        await phone.SyncedAsync();

        pc.Later(1);
        phone.Later(2);
        await pc.Db.StartingBalance.SetAsync(1_000m, new DateOnly(2026, 1, 1));
        await phone.Db.StartingBalance.SetAsync(2_000m, new DateOnly(2026, 2, 1));
        await pc.SyncedAsync();
        await phone.SyncedAsync();
        await pc.SyncedAsync();

        Assert.Equal(2_000m, (await pc.Db.StartingBalance.GetAsync())!.Amount);
        Assert.Equal(2_000m, (await phone.Db.StartingBalance.GetAsync())!.Amount);
        var conflict = Assert.Single(await phone.ConflictsAsync());
        Assert.Equal(SyncConflictKind.StartingBalance, conflict.Kind);
        await SyncTestCloud.AssertSameAsync(pc, phone);

        await phone.Sync.PutBackAsync(conflict.Id);
        await phone.SyncedAsync();
        await pc.SyncedAsync();
        Assert.Equal(1_000m, (await pc.Db.StartingBalance.GetAsync())!.Amount);
        await SyncTestCloud.AssertSameAsync(pc, phone);
    }

    [Fact]
    public async Task A_category_deleted_on_one_device_while_used_on_the_other_is_kept()
    {
        var (pc, phone, _) = await TwoDevicesWithAnEntryAsync();
        var hobby = await pc.Db.Categories.CreateCategoryAsync("Hobby");
        await pc.SyncedAsync();
        await phone.SyncedAsync();

        pc.Later(5);
        phone.Later(1);
        await pc.Db.Categories.DeleteCategoryAsync(hobby.Id);
        var paint = await phone.AddEntryAsync("Hobby", 25m, "Paint");

        await pc.SyncedAsync();
        await phone.SyncedAsync();
        await pc.SyncedAsync();

        var onPc = (await pc.EntryAsync(paint.Uid))!;
        await using (var context = await pc.Db.ContextFactory.CreateDbContextAsync())
        {
            Assert.Equal(hobby.Uid, (await context.Categories.SingleAsync(c => c.Id == onPc.CategoryId)).Uid);
        }

        Assert.Contains(await pc.ConflictsAsync(), c => c.Kind == SyncConflictKind.KeptInUse && !c.CanPutBack);
        await SyncTestCloud.AssertSameAsync(pc, phone);
    }

    [Fact]
    public async Task A_dismissed_conflict_is_dismissed_on_the_other_device_too()
    {
        var (pc, phone, rent) = await TwoDevicesWithAnEntryAsync();
        pc.Later(1);
        phone.Later(2);
        await pc.EditAmountAsync(rent, 801m);
        await phone.EditAmountAsync(rent, 802m);
        await pc.SyncedAsync();
        await phone.SyncedAsync();
        await pc.SyncedAsync();
        Assert.Equal(1, phone.Sync.Status.OpenConflicts);

        await phone.Sync.DismissAsync((await phone.ConflictsAsync()).Single().Id);
        await phone.SyncedAsync();
        await pc.SyncedAsync();

        Assert.Empty(await pc.ConflictsAsync());
        Assert.Equal(0, pc.Sync.Status.OpenConflicts);
    }

    // ---- helpers ----------------------------------------------------------------------------------

    /// <summary>Two devices in step, sharing a ledger with one entry ("Rent", 800) in it.</summary>
    private async Task<(SyncTestDevice Pc, SyncTestDevice Phone, Guid Rent)> TwoDevicesWithAnEntryAsync()
    {
        var pc = _cloud.Device("PC");
        await pc.Db.Categories.EnsureFixedCategoriesAsync();
        var rent = await pc.AddEntryAsync("Housing", 800m, "Rent");
        await pc.ConnectAsync();
        await pc.SyncedAsync();

        var phone = _cloud.Device("Phone");
        await phone.Db.Categories.EnsureFixedCategoriesAsync();
        await phone.ConnectAsync();
        await phone.SyncedAsync();
        await SyncTestCloud.AssertSameAsync(pc, phone);
        return (pc, phone, rent.Uid);
    }

    private static async Task<Guid> ValuationUidAsync(SyncTestDevice device, int id)
    {
        await using var context = await device.Db.ContextFactory.CreateDbContextAsync();
        return (await context.PortfolioValuations.SingleAsync(v => v.Id == id)).Uid;
    }

    private static async Task<int?> ValuationIdAsync(SyncTestDevice device, Guid uid)
    {
        await using var context = await device.Db.ContextFactory.CreateDbContextAsync();
        return (await context.PortfolioValuations.SingleOrDefaultAsync(v => v.Uid == uid))?.Id;
    }
}
