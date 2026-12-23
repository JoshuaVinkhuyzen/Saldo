using System.Globalization;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Saldo.Core.Data;
using Saldo.Core.Safety;
using Saldo.Core.Services;

namespace Saldo.Core.Tests;

/// <summary>
/// Every released version's database comes through today's update value for value. Each golden
/// database (Golden/, see its README) was written by that version's own code; here a copy of it
/// is inventoried, updated with the current migrations, inventoried again and compared.
/// <para>
/// No branch merges while this fails. A change here is a change to someone's data.
/// </para>
/// </summary>
public sealed class GoldenDatabaseTests : IDisposable
{
    /// <summary>The figures are taken as of this date, a fixed one, after every fixture's last entry but one dated ahead.</summary>
    public static readonly DateOnly AsOf = new(2026, 11, 21);

    public static TheoryData<string> Versions => new() { "0.1.0", "0.2.0", "0.3.0", "0.4.0", "0.5.0", "0.6.0", "1.0.0" };

    /// <summary>The tables whose rows carry a permanent identity (ISyncable).</summary>
    private static readonly string[] SyncableTables = ["Categories", "Subcategories", "Entries", "PortfolioValuations", "StartingBalances", "BalanceChecks"];

    private readonly string _directory = Path.Combine(Path.GetTempPath(), "SaldoGolden_" + Guid.NewGuid());

    public GoldenDatabaseTests() => Directory.CreateDirectory(_directory);

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(_directory, recursive: true);
    }

    /// <summary>A copy of the version's golden database, to change; the committed file is never opened for writing.</summary>
    private string CopyOf(string version)
    {
        var source = Path.Combine(AppContext.BaseDirectory, "Golden", $"saldo-{version}.db");
        Assert.True(File.Exists(source), $"The golden database for {version} is missing: {source}");
        var copy = Path.Combine(_directory, $"saldo-{version}.db");
        File.Copy(source, copy);
        return copy;
    }

    private static SaldoDbContext Open(string path) =>
        new(new DbContextOptionsBuilder<SaldoDbContext>().UseSqlite($"Data Source={path};Pooling=False").Options);

    private static async Task MigrateAsync(string path)
    {
        await using var context = Open(path);
        await context.Database.MigrateAsync();
    }

    /// <summary>Before, after, and the path of the updated copy.</summary>
    private async Task<(DatabaseInventory Before, DatabaseInventory After, string Path)> UpdateAsync(string version)
    {
        var path = CopyOf(version);
        var before = DatabaseInventory.Read(path);
        await MigrateAsync(path);
        return (before, DatabaseInventory.Read(path), path);
    }

    [Theory]
    [MemberData(nameof(Versions))]
    public async Task Every_table_row_and_value_comes_through_the_update(string version)
    {
        var (before, after, _) = await UpdateAsync(version);

        Assert.Empty(InventoryComparison.Compare(before, after));

        // And the update is complete: the database is at this build's schema.
        await using var context = Open(after.Path);
        Assert.Equal(context.Database.GetMigrations(), after.Migrations);
    }

    [Theory]
    [MemberData(nameof(Versions))]
    public async Task Each_table_keeps_its_count(string version)
    {
        var (before, after, _) = await UpdateAsync(version);

        foreach (var (name, table) in before.Tables)
        {
            // 0.1.0's "Uncategorized", never used, is the one row an update removes on purpose.
            var removed = version == "0.1.0" && name == "Categories" ? 1 : 0;
            Assert.True(table.Count - removed == after.Table(name)!.Count, $"{name}: {table.Count} rows before, {after.Table(name)!.Count} after");
        }

        // A table an update adds starts empty.
        Assert.All(after.Tables.Keys.Except(before.Tables.Keys), name => Assert.True(after.Table(name)!.Count == 0, $"{name} is new and should be empty"));
    }

    [Fact]
    public async Task Only_an_unused_uncategorized_is_removed_from_010()
    {
        var (before, after, _) = await UpdateAsync("0.1.0");

        var intended = InventoryComparison.Intended(before, after);
        var (difference, change) = Assert.Single(intended);
        Assert.Equal(("Categories", "1", "row removed"), (difference.Table, difference.Row, difference.What));
        Assert.Equal("20261111202240_SyncIdentity", change.Migration);
        Assert.Equal("Uncategorized", before.Table("Categories")!.Rows["1"]["Name"]);
    }

    [Theory]
    [MemberData(nameof(Versions))]
    public async Task Every_row_has_a_permanent_identity_that_stays(string version)
    {
        var (before, after, path) = await UpdateAsync(version);

        foreach (var name in SyncableTables.Where(after.Tables.ContainsKey))
        {
            var uids = after.Table(name)!.Rows.Values.Select(r => r["Uid"]).ToList();
            Assert.All(uids, uid => Assert.True(Guid.TryParse(uid, out var g) && g != Guid.Empty, $"{name}: Uid {uid ?? "null"}"));
            Assert.Equal(uids.Count, uids.Distinct(StringComparer.OrdinalIgnoreCase).Count());

            // Where the version had them already, they are the same ones.
            if (before.Table(name) is { } old && old.Has("Uid"))
            {
                Assert.Equal(old.Rows.ToDictionary(r => r.Key, r => r.Value["Uid"]), after.Table(name)!.Rows.ToDictionary(r => r.Key, r => r.Value["Uid"]));
            }
        }

        // Stable: opening it again, through EF and the services, changes none of them.
        await MigrateAsync(path);
        await using (var context = Open(path))
        {
            _ = await context.Entries.IgnoreQueryFilters().ToListAsync();
        }

        var again = DatabaseInventory.Read(path);
        Assert.Empty(InventoryComparison.Compare(after, again));
        Assert.Empty(InventoryComparison.Compare(again, after));
    }

    [Theory]
    [MemberData(nameof(Versions))]
    public async Task Each_entry_reads_back_as_it_was_written(string version)
    {
        var (before, _, path) = await UpdateAsync(version);

        await using var context = Open(path);
        var entries = await context.Entries.IgnoreQueryFilters().AsNoTracking().ToDictionaryAsync(e => e.Id.ToString(CultureInfo.InvariantCulture));
        var old = before.Table("Entries")!.Rows;
        Assert.Equal(old.Keys.Order(), entries.Keys.Order());

        foreach (var (id, row) in old)
        {
            var entry = entries[id];
            Assert.Equal(DateOnly.ParseExact(row["Date"]!, "yyyy-MM-dd", CultureInfo.InvariantCulture), entry.Date);
            Assert.Equal(decimal.Parse(row["Amount"]!, CultureInfo.InvariantCulture), entry.Amount);
            Assert.Equal(row["Type"], ((int)entry.Type).ToString(CultureInfo.InvariantCulture));
            Assert.Equal(row["CategoryId"], entry.CategoryId.ToString(CultureInfo.InvariantCulture));
            Assert.Equal(row["SubcategoryId"], entry.SubcategoryId?.ToString(CultureInfo.InvariantCulture));
            Assert.Equal(row["Description"], entry.Description);
            Assert.Equal(row["IsOneTimeBigExpense"] == "1", entry.IsOneTimeBigExpense);
            Assert.Equal(row["IsDeleted"] == "1", entry.IsDeleted);
            if (row.ContainsKey("IsOpeningBalance"))
            {
                Assert.Equal(row["IsOpeningBalance"] == "1", entry.IsOpeningBalance);
            }
        }

        // Every fixture holds each kind: one-offs, an opening balance, a deleted entry, one dated ahead.
        Assert.Contains(entries.Values, e => e.IsOneTimeBigExpense);
        Assert.Single(entries.Values, e => e.IsOpeningBalance);
        Assert.Single(entries.Values, e => e.IsDeleted);
        Assert.Contains(entries.Values, e => e.Date > AsOf);
    }

    [Fact]
    public async Task What_010_booked_as_an_opening_balance_is_one_after_the_update_and_its_odd_amount_is_kept()
    {
        var (_, _, path) = await UpdateAsync("0.1.0");

        await using var context = Open(path);
        var opening = await context.Entries.SingleAsync(e => e.IsOpeningBalance);
        Assert.Equal(("Opening balance", 4000m), (opening.Description, opening.Amount));

        // The update keeps what 0.1.0 stored; the first start rounds it, once (SaldoStartup.TidyUpAsync).
        Assert.Equal(12.345m, (await context.Entries.SingleAsync(e => e.Description == "Three decimals")).Amount);
    }

    [Theory]
    [MemberData(nameof(Versions))]
    public async Task Sums_per_category_and_year_and_the_settings_are_the_same(string version)
    {
        var (before, after, _) = await UpdateAsync(version);

        Assert.Equal(InventoryFigures.FromRows(before, AsOf), InventoryFigures.FromRows(after, AsOf), new FiguresComparer());
        Assert.Equal(before.Settings.OrderBy(s => s.Key), after.Settings.OrderBy(s => s.Key));

        // Every setting the version had was changed from its default when it was written.
        Assert.Equal("nl", after.Settings[SettingKeys.Language]);
        Assert.Equal("Midnight", after.Settings[SettingKeys.Theme]);
        Assert.Equal("9", after.Settings[SettingKeys.EmergencyFundMonths]);
        Assert.Equal("USD", after.Settings[SettingKeys.CurrencyCode]);
    }

    [Theory]
    [MemberData(nameof(Versions))]
    public async Task The_pages_show_what_the_rows_say(string version)
    {
        var (before, after, path) = await UpdateAsync(version);
        var rows = InventoryFigures.FromRows(after, AsOf);
        var pages = await InventoryFigures.FromServicesAsync(path, AsOf);
        Assert.NotNull(pages);

        Assert.Equal(rows.RunningTotal, pages.RunningTotal);
        Assert.Equal(pages.RunningTotal, pages.Saved);
        foreach (var holding in rows.PaidIn)
        {
            Assert.Equal(holding.PaidIn, pages.Holdings.Single(h => h.Holding == holding.Holding).PaidIn);
        }

        // A version at today's schema can be read before the update too: nothing may move.
        if (await InventoryFigures.FromServicesAsync(before.Path, AsOf) is { } unchanged)
        {
            Assert.Equal(System.Text.Json.JsonSerializer.Serialize(unchanged), System.Text.Json.JsonSerializer.Serialize(pages));
        }
    }

    [Theory]
    [MemberData(nameof(Versions))]
    public async Task The_pages_show_the_figures_each_version_showed(string version)
    {
        var (_, _, path) = await UpdateAsync(version);
        var pages = (await InventoryFigures.FromServicesAsync(path, AsOf))!;
        var expected = GoldenFigures.For(version);

        Assert.Equal(expected.RunningTotal, pages.RunningTotal);
        Assert.Equal(expected.AverageMonth, pages.AverageMonth);
        Assert.Equal(expected.FundTarget, pages.FundTarget);
        Assert.Equal((9, true), (pages.FundMonths, pages.FundCountsOneOffs));
        Assert.Equal(expected.Holdings, pages.Holdings.Select(h => (h.Holding, h.PaidIn, h.Worth)));
        Assert.Equal(expected.Debts, pages.Debts.Select(d => (d.Debt, d.Owed)));
    }

    [Fact]
    public void Taking_an_inventory_changes_nothing_and_cannot_write()
    {
        var path = CopyOf("0.4.0");
        var bytes = File.ReadAllBytes(path);

        _ = DatabaseInventory.Read(path);
        Assert.Equal(bytes, File.ReadAllBytes(path));
        Assert.False(File.Exists(path + "-wal"));

        using var connection = DatabaseInventory.OpenReadOnly(path);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM Entries";
        Assert.Throws<SqliteException>(() => command.ExecuteNonQuery());
    }

    [Fact]
    public async Task A_changed_or_lost_value_is_caught()
    {
        var path = CopyOf("0.4.0");
        var before = DatabaseInventory.Read(path);
        await using (var context = Open(path))
        {
            await context.Database.ExecuteSqlRawAsync("UPDATE Entries SET Amount = '61.41' WHERE Id = 3; DELETE FROM PortfolioValuations WHERE Id = 2; UPDATE AppSettings SET Value = 'en' WHERE Key = 'Appearance.Language';");
        }

        var differences = InventoryComparison.Compare(before, DatabaseInventory.Read(path));
        Assert.Contains(differences, d => d is { Table: "Entries", Row: "3", Column: "Amount", What: "value changed" });
        Assert.Contains(differences, d => d is { Table: "AppSettings", Row: "Appearance.Language", Column: "Value" });
        Assert.Contains(differences, d => d is { Table: "PortfolioValuations", Row: "2", What: "row removed" });
    }

    private sealed class FiguresComparer : IEqualityComparer<RowFigures>
    {
        public bool Equals(RowFigures? x, RowFigures? y) =>
            System.Text.Json.JsonSerializer.Serialize(x) == System.Text.Json.JsonSerializer.Serialize(y);

        public int GetHashCode(RowFigures obj) => 0;
    }
}
