using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Saldo.Core.Entities;
using Saldo.Core.Formatting;
using Saldo.Core.Rates;
using Saldo.Core.Safety;
using Saldo.Core.Services;
using Saldo.Core.Tests.TestSupport;
using Saldo.Core.Transfer;

namespace Saldo.Core.Tests;

/// <summary>
/// A balance check made of several places, each in its own currency: its total, and that the places
/// come through changing, undo, export, import, sync and another main currency.
/// </summary>
public sealed class SavingsPlacesTests : IDisposable
{
    private static readonly DateOnly Day = new(2026, 6, 2);

    private readonly SqliteTestDatabase _db = new();
    private readonly SqliteTestDatabase _other = new();
    private readonly SyncTestCloud _cloud = new();
    private readonly FakeRates _rates = new();

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        _db.Dispose();
        _other.Dispose();
        _cloud.Dispose();
    }

    private static SavingsPlace Bank(decimal amount = 1_000m) => new() { Name = "Bank", Amount = amount };

    private static SavingsPlace Pounds() => new() { Name = "Pocket", Amount = 46m, OriginalAmount = 40m, OriginalCurrency = "GBP" };

    private static async Task<BalanceCheck> StoredAsync(SqliteTestDatabase db)
    {
        await using var context = await db.ContextFactory.CreateDbContextAsync();
        return await context.BalanceChecks.AsNoTracking().SingleAsync();
    }

    private static UidView View(SqliteTestDatabase db)
    {
        SqliteConnection.ClearAllPools();
        return UidView.Of(db.DatabaseFilePath);
    }

    [Fact]
    public async Task The_total_is_what_the_places_add_up_to_and_the_places_are_kept()
    {
        await _db.BalanceChecks.SaveAsync([Bank(), Pounds()], Day);

        var check = Assert.Single(await _db.BalanceChecks.GetAllAsync());
        Assert.Equal(1_046m, check.Amount);
        Assert.Equal([("Bank", 1_000m, null, null), ("Pocket", 46m, (decimal?)40m, "GBP")], check.Places.Select(p => (p.Name, p.Amount, p.OriginalAmount, p.OriginalCurrency)));
        Assert.Equal(1_046m, (await _db.EmergencyFund.EstimateSavedAsync()).Amount);
    }

    [Fact]
    public async Task One_place_without_a_name_is_stored_as_a_plain_total()
    {
        await _db.BalanceChecks.SaveAsync([new SavingsPlace { Amount = 46m, OriginalAmount = 40m, OriginalCurrency = "GBP" }], Day);

        var stored = await StoredAsync(_db);
        Assert.Equal((46m, 40m, "GBP", null), (stored.Amount, stored.OriginalAmount, stored.OriginalCurrency, stored.Places));
    }

    [Fact]
    public async Task Names_are_needed_and_differ_and_nothing_is_saved_otherwise()
    {
        await Assert.ThrowsAsync<UserErrorException>(() => _db.BalanceChecks.SaveAsync([Bank(), new SavingsPlace { Amount = 1m }], Day));
        await Assert.ThrowsAsync<UserErrorException>(() => _db.BalanceChecks.SaveAsync([Bank(), new SavingsPlace { Name = " bank ", Amount = 1m }], Day));
        await Assert.ThrowsAsync<UserErrorException>(() => _db.BalanceChecks.SaveAsync([Bank(Money.Largest), Pounds()], Day));
        await Assert.ThrowsAsync<UserErrorException>(() => _db.BalanceChecks.SaveAsync([], Day));
        Assert.Empty(await _db.BalanceChecks.GetAllAsync());
    }

    [Fact]
    public async Task Undo_and_putting_back_bring_the_places_back()
    {
        await _db.BalanceChecks.SaveAsync([Bank(), Pounds()], Day);
        var before = (await StoredAsync(_db)).Places;

        var changed = await _db.BalanceChecks.SaveAsync(500m, Day);
        Assert.Null((await StoredAsync(_db)).Places);
        await _db.BalanceChecks.UndoSaveAsync(changed);
        Assert.Equal((1_046m, before), ((await StoredAsync(_db)).Amount, (await StoredAsync(_db)).Places));

        var removed = await _db.BalanceChecks.DeleteAsync(changed.Id);
        await _db.BalanceChecks.RestoreAsync(removed);
        Assert.Equal(before, (await StoredAsync(_db)).Places);
    }

    [Fact]
    public async Task Export_and_import_bring_the_places_back_value_for_value()
    {
        await TransferSupport.SeedAsync(_db);
        await _db.BalanceChecks.SaveAsync([Bank(), Pounds()], Day);

        await TransferSupport.Import(_other).ApplyAsync(await TransferSupport.ExportAsync(_db), new ImportChoices { ApplySettings = true });

        Assert.Empty(View(_db).Differences(View(_other)));
        Assert.Contains(await _other.BalanceChecks.GetAllAsync(), c => c.Places.Count == 2);
    }

    [Fact]
    public async Task Sync_carries_the_places_and_their_removal()
    {
        var (pc, phone) = (_cloud.Device("PC"), _cloud.Device("Phone"));
        await pc.Db.Categories.EnsureFixedCategoriesAsync();
        await phone.Db.Categories.EnsureFixedCategoriesAsync();
        await pc.Db.BalanceChecks.SaveAsync([Bank(), Pounds()], Day);
        await pc.ConnectAsync();
        await pc.SyncedAsync();
        await phone.ConnectAsync();
        await phone.SyncedAsync();
        Assert.Equal((await StoredAsync(pc.Db)).Places, (await StoredAsync(phone.Db)).Places);

        phone.Later();
        await phone.Db.BalanceChecks.SaveAsync(500m, Day);
        await phone.SyncedAsync();
        await pc.SyncedAsync();
        Assert.Null((await StoredAsync(pc.Db)).Places);
        await SyncTestCloud.AssertSameAsync(pc, phone);
    }

    [Fact]
    public async Task Another_main_currency_converts_each_place_and_back_again_gives_exactly_the_same()
    {
        await new FormatSettingsService(_db.Settings).SaveAsync(FormatSettings.Default);
        await _db.BalanceChecks.SaveAsync([Bank(), Pounds()], Day);
        var before = View(_db);
        _db.Clock.UtcNow = _db.Clock.UtcNow.AddMinutes(1);
        var change = new CurrencyChangeService(_db.ContextFactory, _db.Backups, _rates, _db.Clock);

        await change.ConvertAsync("EUR", "GBP");

        var converted = Assert.Single(await _db.BalanceChecks.GetAllAsync());
        Assert.Equal([(869.57m, (decimal?)1_000m, "EUR"), (40m, null, null)], converted.Places.Select(p => (p.Amount, p.OriginalAmount, p.OriginalCurrency)));
        Assert.Equal(909.57m, converted.Amount);

        await change.ConvertAsync("GBP", "EUR");
        Assert.Empty(before.Differences(View(_db), (_, _, column) => column == "ModifiedUtc"));
    }

    [Fact]
    public async Task Rates_since_the_check_move_what_is_saved_now()
    {
        await _db.BalanceChecks.SaveAsync([Bank(), Pounds()], Day);
        var today = _db.Clock.Today;
        _rates.OnDay[("GBP", today)] = 1.265m; // a tenth more than on the day itself
        var parts = (await _db.EmergencyFund.EstimateSavedAsync()).LatestCheck!.Parts;

        Assert.Equal(4.6m, await RateMovement.SinceAsync(_rates, parts, "EUR", today));

        _rates.Offline = true;
        Assert.Equal(0m, await RateMovement.SinceAsync(_rates, parts, "EUR", today));
    }

    [Fact]
    public void Places_that_cannot_be_read_leave_the_total() =>
        Assert.Empty(new BalanceCheck { Amount = 5m, Places = "{not json" }.GetPlaces());
}
