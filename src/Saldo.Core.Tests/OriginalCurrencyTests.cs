using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Saldo.Core.Dtos;
using Saldo.Core.Entities;
using Saldo.Core.Enums;
using Saldo.Core.Formatting;
using Saldo.Core.Safety;
using Saldo.Core.Services;
using Saldo.Core.Tests.TestSupport;
using Saldo.Core.Transfer;

namespace Saldo.Core.Tests;

/// <summary>
/// An amount given in another currency: kept beside the converted one through saving, editing,
/// undo, export, import and sync; and converting the whole ledger to another main currency.
/// </summary>
public sealed class OriginalCurrencyTests : IDisposable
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

    private CurrencyChangeService Change => new(_db.ContextFactory, _db.Backups, _rates, _db.Clock);

    private static async Task<Entry> AddAsync(SqliteTestDatabase db, decimal amount, decimal? original = null, string? currency = null, DateOnly? date = null)
    {
        var category = (await db.Categories.GetActiveCategoriesAsync()).FirstOrDefault(c => c.Name == "Food") ?? await db.Categories.CreateCategoryAsync("Food");
        return await db.Entries.AddEntryAsync(new EntryDraft
        {
            Date = date ?? Day, Amount = amount, OriginalAmount = original, OriginalCurrency = currency, Type = EntryType.Expense, CategoryId = category.Id,
        });
    }

    private static async Task<List<Entry>> StoredAsync(SqliteTestDatabase db)
    {
        await using var context = await db.ContextFactory.CreateDbContextAsync();
        return await context.Entries.IgnoreQueryFilters().AsNoTracking().OrderBy(e => e.Id).ToListAsync();
    }

    private static UidView View(SqliteTestDatabase db)
    {
        SqliteConnection.ClearAllPools();
        return UidView.Of(db.DatabaseFilePath, includeDeleted: true);
    }

    // ---- entries and valuations -----------------------------------------------------------------

    [Fact]
    public async Task An_entry_keeps_what_was_paid_in_whole_cents_and_an_edit_replaces_it()
    {
        var entry = await AddAsync(_db, 46m, 40.004m, "gbp");

        var stored = Assert.Single(await StoredAsync(_db));
        Assert.Equal((46m, 40m, "GBP"), (stored.Amount, stored.OriginalAmount, stored.OriginalCurrency));

        await _db.Entries.UpdateEntryAsync(entry.Id, new EntryDraft { Date = Day, Amount = 12m, Type = EntryType.Expense, CategoryId = entry.CategoryId });
        stored = Assert.Single(await StoredAsync(_db));
        Assert.Equal((12m, null, null), (stored.Amount, stored.OriginalAmount, stored.OriginalCurrency));
    }

    [Theory]
    [InlineData(40, "XXX")]
    [InlineData(0, "GBP")]
    [InlineData(-5, "GBP")]
    public async Task An_original_that_makes_no_sense_is_refused(int original, string currency)
    {
        await Assert.ThrowsAsync<UserErrorException>(() => AddAsync(_db, 46m, original, currency));
        Assert.Empty(await StoredAsync(_db));
    }

    [Fact]
    public async Task A_valuation_keeps_its_original_and_saving_over_it_says_what_was_there()
    {
        var investment = (await _db.Categories.EnsureFixedCategoriesAsync())[0];
        await _db.Investments.AddValuationAsync(investment.Id, null, Day, 115m, originalValue: 100m, originalCurrency: "GBP");

        var again = await _db.Investments.AddValuationAsync(investment.Id, null, Day, 120m);

        Assert.Equal((115m, 100m, "GBP"), (again.PreviousValue, again.PreviousOriginalAmount, again.PreviousOriginalCurrency));
        await using var context = await _db.ContextFactory.CreateDbContextAsync();
        var stored = await context.PortfolioValuations.SingleAsync();
        Assert.Equal((120m, null, null), (stored.Value, stored.OriginalAmount, stored.OriginalCurrency));
    }

    // ---- export, import, sync -------------------------------------------------------------------

    [Fact]
    public async Task Export_and_import_bring_the_originals_back_value_for_value()
    {
        await TransferSupport.SeedAsync(_db);
        await AddAsync(_db, 46m, 40m, "GBP");
        var investment = (await _db.Categories.GetPortfolioCategoriesAsync(PortfolioCategory.Investment)).Single();
        await _db.Investments.AddValuationAsync(investment.Id, null, Day, 115m, originalValue: 100m, originalCurrency: "GBP");

        await TransferSupport.Import(_other).ApplyAsync(await TransferSupport.ExportAsync(_db), new ImportChoices { ApplySettings = true });

        SqliteConnection.ClearAllPools();
        Assert.Empty(UidView.Of(_db.DatabaseFilePath).Differences(UidView.Of(_other.DatabaseFilePath)));
        Assert.Contains(await StoredAsync(_other), e => e is { Amount: 46m, OriginalAmount: 40m, OriginalCurrency: "GBP" });
    }

    [Fact]
    public async Task Sync_carries_the_originals_and_their_removal()
    {
        var (pc, phone) = (_cloud.Device("PC"), _cloud.Device("Phone"));
        await pc.Db.Categories.EnsureFixedCategoriesAsync();
        await phone.Db.Categories.EnsureFixedCategoriesAsync();
        var entry = await AddAsync(pc.Db, 46m, 40m, "GBP");
        await pc.ConnectAsync();
        await pc.SyncedAsync();
        await phone.ConnectAsync();
        await phone.SyncedAsync();

        var there = (await phone.EntryAsync(entry.Uid))!;
        Assert.Equal((46m, 40m, "GBP"), (there.Amount, there.OriginalAmount, there.OriginalCurrency));

        phone.Later();
        await phone.EditAmountAsync(entry.Uid, 50m);
        await phone.SyncedAsync();
        await pc.SyncedAsync();
        Assert.Null((await pc.EntryAsync(entry.Uid))!.OriginalCurrency);
        await SyncTestCloud.AssertSameAsync(pc, phone);
    }

    [Fact]
    public async Task Sync_carries_a_whole_conversion_and_its_main_currency()
    {
        var (pc, phone) = (_cloud.Device("PC"), _cloud.Device("Phone"));
        await pc.Db.Categories.EnsureFixedCategoriesAsync();
        await phone.Db.Categories.EnsureFixedCategoriesAsync();
        await new FormatSettingsService(pc.Db.Settings).SaveAsync(FormatSettings.Default);
        var entry = await AddAsync(pc.Db, 115m);
        await pc.ConnectAsync();
        await pc.SyncedAsync();
        await phone.ConnectAsync();
        await phone.SyncedAsync();

        pc.Later();
        await new CurrencyChangeService(pc.Db.ContextFactory, pc.Backups, _rates, pc.Clock).ConvertAsync("EUR", "GBP");
        await pc.SyncedAsync();
        await phone.SyncedAsync();

        var there = (await phone.EntryAsync(entry.Uid))!;
        Assert.Equal((100m, 115m, "EUR"), (there.Amount, there.OriginalAmount, there.OriginalCurrency));
        Assert.Equal("GBP", (await new FormatSettingsService(phone.Db.Settings).LoadAsync()).CurrencyCode);
        await SyncTestCloud.AssertSameAsync(pc, phone);
    }

    // ---- another main currency ------------------------------------------------------------------

    [Fact]
    public async Task Converting_uses_each_amounts_own_day_and_back_again_gives_exactly_the_same()
    {
        await TransferSupport.SeedAsync(_db);
        await new FormatSettingsService(_db.Settings).SaveAsync(FormatSettings.Default);
        await _db.BalanceChecks.SaveAsync(5_230.10m, new DateOnly(2026, 2, 14));
        await AddAsync(_db, 46m, 40m, "GBP");
        var plain = await AddAsync(_db, 100m, date: new DateOnly(2026, 6, 3));
        _rates.OnDay[("USD", new DateOnly(2026, 6, 3))] = 0.8m;
        var before = View(_db);

        _db.Clock.UtcNow = _db.Clock.UtcNow.AddMinutes(1);
        await Change.ConvertAsync("EUR", "USD");

        var converted = (await StoredAsync(_db)).Single(e => e.Id == plain.Id);
        Assert.Equal((125m, 100m, "EUR"), (converted.Amount, converted.OriginalAmount, converted.OriginalCurrency));
        var paidInPounds = (await StoredAsync(_db)).Single(e => e.OriginalCurrency == "GBP");
        Assert.Equal((51.11m, 40m), (paidInPounds.Amount, paidInPounds.OriginalAmount));
        Assert.Equal(("USD", "$"), await CodeAndSymbolAsync());
        Assert.Contains(await _db.Backups.ListBackupsAsync(), b => b.Kind == BackupKind.BeforeCurrency);

        await Change.ConvertAsync("USD", "EUR");

        Assert.Empty(before.Differences(View(_db), (_, _, column) => column == "ModifiedUtc"));
    }

    private async Task<(string, string)> CodeAndSymbolAsync()
    {
        var settings = await new FormatSettingsService(_db.Settings).LoadAsync();
        return (settings.CurrencyCode, settings.CurrencySymbol);
    }

    [Theory]
    [InlineData("offline")]
    [InlineData("old")]
    [InlineData("unpublished")]
    [InlineData("too large")]
    public async Task Without_every_rate_nothing_changes(string trouble)
    {
        await AddAsync(_db, 100m);
        await AddAsync(_db, trouble == "too large" ? Money.Largest : 5m, date: new DateOnly(2026, 6, 3));
        _rates.Offline = trouble == "offline";
        _rates.Old = trouble == "old";
        if (trouble == "unpublished")
        {
            // Only the second entry's day, so the first is already converted when it is met.
            _rates.InEuros.Remove("USD");
            _rates.OnDay[("USD", _db.Clock.Today)] = 0.9m;
            _rates.OnDay[("USD", Day)] = 0.9m;
        }

        var before = View(_db);
        await Assert.ThrowsAsync<UserErrorException>(() => Change.ConvertAsync("EUR", "USD"));

        Assert.Empty(before.Differences(View(_db)));
        Assert.Null(await _db.Settings.GetAsync(SettingKeys.CurrencyCode));
    }

    [Fact]
    public async Task An_original_in_a_currency_without_rates_is_converted_from_the_main_amount()
    {
        await AddAsync(_db, 90m, 8_000m, "RUB");

        await Change.ConvertAsync("EUR", "USD");

        var stored = Assert.Single(await StoredAsync(_db));
        Assert.Equal((100m, 8_000m, "RUB"), (stored.Amount, stored.OriginalAmount, stored.OriginalCurrency));
    }

    [Fact]
    public async Task The_smallest_amount_never_becomes_nothing()
    {
        _rates.InEuros["GBP"] = 1000m;
        await AddAsync(_db, 0.01m);

        await Change.ConvertAsync("EUR", "GBP");

        Assert.Equal(0.01m, Assert.Single(await StoredAsync(_db)).Amount);
        Assert.True(await Change.HasAmountsAsync());
    }

    [Fact]
    public async Task An_empty_ledger_has_nothing_to_convert() => Assert.False(await Change.HasAmountsAsync());

    [Theory]
    [InlineData("GBP", "£ 1.234,50")]
    [InlineData("EUR", "€ 1.234,50")]
    [InlineData("CHF", "CHF 1.234,50")]
    public void Another_currency_is_written_the_users_way(string code, string expected) =>
        Assert.Equal(expected, new ValueFormatter(FormatSettings.Default).FormatMoneyIn(1234.5m, code));
}
