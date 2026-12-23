using Microsoft.Data.Sqlite;
using Saldo.Core.Dtos;
using Saldo.Core.Enums;
using Saldo.Core.Safety;
using Saldo.Core.Services;
using Saldo.Core.Tests.TestSupport;
using Saldo.Core.Transfer;

namespace Saldo.Core.Tests;

/// <summary>
/// Data-safety rule 4: one import is one batch, undone as a whole. An undone import leaves the
/// inventory exactly as it was before it, row for row and value for value, but for the notes
/// <see cref="Entities.DeletedRecord"/> keeps of rows removed for good (which sync will need).
/// </summary>
public sealed class ImportUndoTests : IDisposable
{
    private readonly SqliteTestDatabase _db = new();
    private readonly SqliteTestDatabase _other = new();

    public void Dispose()
    {
        _db.Dispose();
        _other.Dispose();
    }

    private const string Bank =
        "Datum;Naam / Omschrijving;Af Bij;Bedrag (EUR);Categorie\r\n" +
        "20260502;Albert Heijn;Af;23,45;Boodschappen\r\n" +
        "20260503;Salaris;Bij;3.100,00;Inkomen\r\n" +
        "20260504;Bakker;Af;4,10;Boodschappen\r\n" +
        "20260505;Food stuff;Af;12,00;Food\r\n" +
        "20260506;Something;Af;8,00;\r\n";

    /// <summary>Everything but the notes of rows deleted for good is as it was.</summary>
    private static void AssertAsBefore(DatabaseInventory before, DatabaseInventory after)
    {
        var differences = InventoryComparison.Compare(before, after)
            .Where(d => d is not { Table: "DeletedRecords", What: "row added" })
            .ToList();
        Assert.Empty(differences);
    }

    private DatabaseInventory Inventory()
    {
        SqliteConnection.ClearAllPools();
        return DatabaseInventory.Read(_db.DatabaseFilePath);
    }

    [Fact]
    public async Task An_undone_spreadsheet_import_leaves_the_inventory_as_it_was()
    {
        await TransferSupport.SeedAsync(_db);
        var before = Inventory();
        var import = TransferSupport.Import(_db);

        var result = await import.ApplyAsync(TransferSupport.Read(Bank), new ImportChoices());
        Assert.Equal(5, result.Entries);
        Assert.Equal(3, result.Categories); // Boodschappen, Inkomen, Imported; Food is the ledger's
        var recent = Assert.Single(await import.RecentAsync());
        Assert.Equal(5, recent.Entries);

        var undone = await import.UndoAsync(recent.Id);

        Assert.Equal(5, undone.EntriesRemoved);
        Assert.Equal(0, undone.EntriesKept + undone.OthersKept);
        AssertAsBefore(before, Inventory());
        Assert.Empty(await import.RecentAsync());
    }

    [Fact]
    public async Task An_undone_export_import_with_its_settings_leaves_the_inventory_as_it_was()
    {
        await TransferSupport.SeedAsync(_other);
        var data = await TransferSupport.ExportAsync(_other);
        await _db.Categories.EnsureFixedCategoriesAsync();
        await _db.Settings.SetAsync(SettingKeys.Language, "en");
        await _db.Settings.SetAsync(SettingKeys.Theme, "Light");
        await _db.Entries.AddEntryAsync(new EntryDraft { Date = new DateOnly(2026, 1, 1), Amount = 1m, Type = EntryType.Income, CategoryId = (await _db.Categories.CreateCategoryAsync("Mine")).Id });
        var before = Inventory();
        var import = TransferSupport.Import(_db);

        var result = await import.ApplyAsync(data, new ImportChoices { ApplySettings = true });
        Assert.True(result.Changes > 0);
        Assert.Equal("nl", await _db.Settings.GetAsync(SettingKeys.Language));
        Assert.Equal("Light", await _db.Settings.GetAsync(SettingKeys.Theme)); // the device's own (0.6.0)

        var undone = await import.UndoAsync(result.BatchId);

        Assert.True(undone.ChangedSettings);
        AssertAsBefore(before, Inventory());
    }

    [Fact]
    public async Task Undo_keeps_an_entry_changed_since_and_the_category_it_is_in()
    {
        var import = TransferSupport.Import(_db);
        var result = await import.ApplyAsync(TransferSupport.Read(Bank), new ImportChoices());
        var bakker = (await _db.Entries.GetEntriesAsync(DateOnly.MinValue, DateOnly.MaxValue)).Single(e => e.Description == "Bakker");
        _db.Clock.UtcNow = _db.Clock.UtcNow.AddHours(1);
        await _db.Entries.UpdateEntryAsync(bakker.Id, new EntryDraft { Date = bakker.Date, Amount = 4.20m, Type = EntryType.Expense, CategoryId = bakker.CategoryId, Description = "Bakker" });

        var undone = await import.UndoAsync(result.BatchId);

        Assert.Equal(4, undone.EntriesRemoved);
        Assert.Equal(1, undone.EntriesKept);
        var left = Assert.Single(await _db.Entries.GetEntriesAsync(DateOnly.MinValue, DateOnly.MaxValue));
        Assert.Equal("Bakker", left.Description);
        Assert.Equal("Boodschappen", left.Category!.Name);
        Assert.Single(await _db.Categories.GetActiveCategoriesAsync());
    }

    [Fact]
    public async Task Undo_keeps_a_category_the_user_has_used_since()
    {
        var import = TransferSupport.Import(_db);
        var result = await import.ApplyAsync(TransferSupport.Read(Bank), new ImportChoices());
        var inkomen = (await _db.Categories.GetActiveCategoriesAsync()).Single(c => c.Name == "Inkomen");
        await _db.Entries.AddEntryAsync(new EntryDraft { Date = new DateOnly(2026, 6, 1), Amount = 10m, Type = EntryType.Income, CategoryId = inkomen.Id });

        var undone = await import.UndoAsync(result.BatchId);

        Assert.Equal(5, undone.EntriesRemoved);
        Assert.Equal(["Inkomen"], (await _db.Categories.GetActiveCategoriesAsync()).Select(c => c.Name));
    }

    [Fact]
    public async Task Undo_removes_an_imported_entry_the_user_deleted_since()
    {
        var import = TransferSupport.Import(_db);
        var result = await import.ApplyAsync(TransferSupport.Read(Bank), new ImportChoices());
        var bakker = (await _db.Entries.GetEntriesAsync(DateOnly.MinValue, DateOnly.MaxValue)).Single(e => e.Description == "Bakker");
        await _db.Entries.DeleteEntryAsync(bakker.Id);

        var undone = await import.UndoAsync(result.BatchId);

        Assert.Equal(5, undone.EntriesRemoved);
        Assert.Empty(await _db.Categories.GetActiveCategoriesAsync());
    }

    [Fact]
    public async Task A_setting_changed_since_the_import_is_not_put_back()
    {
        await TransferSupport.SeedAsync(_other);
        var data = await TransferSupport.ExportAsync(_other);
        await _db.Settings.SetAsync(SettingKeys.Theme, "Light");
        var import = TransferSupport.Import(_db);
        var result = await import.ApplyAsync(data, new ImportChoices { ApplySettings = true });
        await _db.Settings.SetAsync(SettingKeys.Theme, "Dark");

        await import.UndoAsync(result.BatchId);

        Assert.Equal("Dark", await _db.Settings.GetAsync(SettingKeys.Theme));
        Assert.Null(await _db.Settings.GetAsync(SettingKeys.CurrencySymbol));
    }

    [Fact]
    public async Task An_import_is_offered_for_undo_for_30_days_and_then_forgotten()
    {
        var import = TransferSupport.Import(_db);
        await import.ApplyAsync(TransferSupport.Read(Bank), new ImportChoices());

        _db.Clock.Today = _db.Clock.Today.AddDays(29);
        Assert.Single(await import.RecentAsync());
        Assert.Equal(0, await import.ForgetOldImportsAsync());

        _db.Clock.Today = _db.Clock.Today.AddDays(2);
        Assert.Empty(await import.RecentAsync());
        Assert.Equal(1, await import.ForgetOldImportsAsync());

        // The rows themselves stay.
        Assert.Equal(5, (await _db.Entries.GetEntriesAsync(DateOnly.MinValue, DateOnly.MaxValue)).Count);
    }

    [Fact]
    public async Task Undoing_twice_says_it_can_no_longer_be_undone()
    {
        var import = TransferSupport.Import(_db);
        var result = await import.ApplyAsync(TransferSupport.Read(Bank), new ImportChoices());
        await import.UndoAsync(result.BatchId);

        var error = await Assert.ThrowsAsync<UserErrorException>(() => import.UndoAsync(result.BatchId));
        Assert.Equal("That import can no longer be undone.", error.Key);
    }
}
