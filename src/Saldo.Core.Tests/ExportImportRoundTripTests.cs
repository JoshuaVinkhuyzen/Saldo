using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Saldo.Core.Data;
using Saldo.Core.Entities;
using Saldo.Core.Services;
using Saldo.Core.Tests.TestSupport;
using Saldo.Core.Transfer;

namespace Saldo.Core.Tests;

/// <summary>
/// Data-safety rule 4: export, then import into an empty ledger, gives back exactly what was
/// exported — every row of every kind, value for value, by its Uid — for a ledger made through the
/// services and for each released version's golden database once updated.
/// </summary>
public sealed class ExportImportRoundTripTests : IDisposable
{
    private readonly SqliteTestDatabase _source = new();
    private readonly SqliteTestDatabase _target = new();

    public void Dispose()
    {
        _source.Dispose();
        _target.Dispose();
    }

    [Fact]
    public async Task A_seeded_ledger_comes_back_value_for_value_into_an_empty_one()
    {
        await TransferSupport.SeedAsync(_source);
        var data = await TransferSupport.ExportAsync(_source);

        var result = await TransferSupport.Import(_target).ApplyAsync(data, new ImportChoices { ApplySettings = true });

        Assert.Empty(UidView.Of(_source.DatabaseFilePath).Differences(UidView.Of(_target.DatabaseFilePath)));
        Assert.Equal(data.Entries.Count, result.Entries);
        Assert.True(result.StartingBalance);
    }

    [Fact]
    public async Task The_export_leaves_deleted_entries_out_and_everything_else_in()
    {
        await TransferSupport.SeedAsync(_source);
        var data = await TransferSupport.ExportAsync(_source);

        await using var context = await _source.ContextFactory.CreateDbContextAsync();
        Assert.Equal(await context.Entries.CountAsync(), data.Entries.Count);
        Assert.DoesNotContain(data.Entries, e => e.Description == "Deleted");
        Assert.Equal(await context.Categories.CountAsync(), data.Categories.Count);
        Assert.Equal(await context.Subcategories.CountAsync(), data.Categories.Sum(c => c.Subcategories.Count));
        Assert.Equal(await context.PortfolioValuations.CountAsync(), data.Valuations.Count);
        Assert.NotNull(data.StartingBalance);
        Assert.Contains(data.Categories, c => c.IsArchived && c.Name == "Gifts");
        Assert.Contains(data.Categories.SelectMany(c => c.Subcategories), s => s.Name == "Student loan" && s.YearlyRate == 2.56m);

        // Settings: the user's choices, not what one device keeps about itself.
        Assert.Equal("US$", data.Settings[SettingKeys.CurrencySymbol]);
        Assert.Equal("nl", data.Settings[SettingKeys.Language]);
        Assert.False(data.Settings.ContainsKey(SettingKeys.SetupCompleted));

        // The theme is the device's own since 0.6.0 (a light PC, a dark phone): never exported.
        Assert.False(data.Settings.ContainsKey(SettingKeys.Theme));
    }

    [Fact]
    public async Task Into_a_new_ledger_with_its_built_ins_the_file_names_them_when_the_settings_are_taken()
    {
        await TransferSupport.SeedAsync(_source);
        await _target.Categories.EnsureFixedCategoriesAsync();
        var data = await TransferSupport.ExportAsync(_source);

        await TransferSupport.Import(_target).ApplyAsync(data, new ImportChoices { ApplySettings = true });

        // The built-ins are the target's own rows (the same fixed Uids): made when it was, changed now.
        var builtIns = new[] { Category.InvestmentUid, Category.PensionUid, Category.DebtUid }.Select(SaldoExport.Uid).ToHashSet();
        var differences = UidView.Of(_source.DatabaseFilePath).Differences(
            UidView.Of(_target.DatabaseFilePath),
            (table, uid, column) => table == "Categories" && builtIns.Contains(uid) && column is "CreatedUtc" or "ModifiedUtc");
        Assert.Empty(differences);
    }

    [Fact]
    public async Task Without_the_settings_the_ledger_keeps_its_own_and_its_built_ins_names()
    {
        await TransferSupport.SeedAsync(_source);
        await _target.Categories.EnsureFixedCategoriesAsync();
        await _target.Settings.SetAsync(SettingKeys.Language, "en");
        var data = await TransferSupport.ExportAsync(_source);

        await TransferSupport.Import(_target).ApplyAsync(data, new ImportChoices());

        Assert.Equal("en", await _target.Settings.GetAsync(SettingKeys.Language));
        Assert.Null(await _target.Settings.GetAsync(SettingKeys.CurrencySymbol));
        var investment = (await _target.Categories.GetPortfolioCategoriesAsync(Enums.PortfolioCategory.Investment)).Single();
        Assert.Equal("Investment", investment.Name);
    }

    [Fact]
    public async Task Importing_the_same_export_again_adds_nothing()
    {
        await TransferSupport.SeedAsync(_source);
        var data = await TransferSupport.ExportAsync(_source);
        var import = TransferSupport.Import(_target);
        await import.ApplyAsync(data, new ImportChoices { ApplySettings = true });
        var before = UidView.Of(_target.DatabaseFilePath);

        var plan = await import.PlanAsync(data, new ImportChoices { ApplySettings = true });

        Assert.All(plan.Entries, e => Assert.Equal(PlannedStatus.AlreadyThere, e.Status));
        Assert.All(plan.Valuations, v => Assert.Equal(PlannedStatus.AlreadyThere, v.Status));
        Assert.Equal(PlannedStatus.AlreadyThere, plan.StartingBalance);
        Assert.Empty(plan.Changes);
        Assert.All(plan.Categories, c => Assert.Equal(CategoryMatch.Same, c.Match));
        Assert.False(plan.HasAnything(applySettings: true));

        var error = await Assert.ThrowsAsync<UserErrorException>(() => import.ApplyAsync(data, new ImportChoices { ApplySettings = true }));
        Assert.Equal("There is nothing new in that file to import.", error.Key);
        Assert.Empty(before.Differences(UidView.Of(_target.DatabaseFilePath)));
    }

    [Fact]
    public async Task Into_a_ledger_with_data_only_what_is_new_comes_in()
    {
        await TransferSupport.SeedAsync(_source);
        var first = await TransferSupport.ExportAsync(_source, "first.zip");
        await TransferSupport.Import(_target).ApplyAsync(first, new ImportChoices());

        // The source moves on; the second export brings only that.
        var food = (await _source.Categories.GetActiveCategoriesAsync()).Single(c => c.Name == "Food");
        await _source.Entries.AddEntryAsync(new Dtos.EntryDraft { Date = new DateOnly(2026, 6, 1), Amount = 7m, Type = Enums.EntryType.Expense, CategoryId = food.Id, Description = "New one" });
        var second = await TransferSupport.ExportAsync(_source, "second.zip");

        var plan = await TransferSupport.Import(_target).PlanAsync(second, new ImportChoices());
        Assert.Equal(1, plan.EntriesToAdd);
        Assert.Equal("New one", plan.Entries.Single(e => e.Included).Incoming.Description);
    }

    // ---- the golden databases ------------------------------------------------------------------

    public static TheoryData<string> Versions => GoldenDatabaseTests.Versions;

    [Theory]
    [MemberData(nameof(Versions))]
    public async Task Each_golden_database_comes_back_value_for_value_once_updated(string version)
    {
        // A copy, updated as Saldo's start-up would: the migrations, then 0.1.0's amounts tidied.
        var copy = Path.Combine(_source.TempDirectory, $"golden-{version}.db");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Golden", $"saldo-{version}.db"), copy);
        var clock = new FakeDateTimeProvider(GoldenDatabaseTests.AsOf);
        var factory = new FileContextFactory(copy, clock);
        await using (var context = factory.CreateDbContext())
        {
            await context.Database.MigrateAsync();
        }

        await new EntryService(factory, clock).TidyStoredAmountsAsync();

        var zip = Path.Combine(_source.TempDirectory, $"golden-{version}.zip");
        await new ImportService(factory, clock).ExportAsync(zip, "0.5.0-test");
        var data = SaldoExport.Read(await File.ReadAllBytesAsync(zip), "golden.zip");
        _target.Clock.Today = GoldenDatabaseTests.AsOf;

        await TransferSupport.Import(_target).ApplyAsync(data, new ImportChoices { ApplySettings = true });

        SqliteConnection.ClearAllPools();
        Assert.Empty(UidView.Of(copy).Differences(UidView.Of(_target.DatabaseFilePath)));
    }

    /// <summary>Contexts on one database file, for a golden copy.</summary>
    private sealed class FileContextFactory(string path, IDateTimeProvider clock) : IDbContextFactory<SaldoDbContext>
    {
        public SaldoDbContext CreateDbContext() =>
            new(new DbContextOptionsBuilder<SaldoDbContext>().UseSqlite($"Data Source={path};Pooling=False").Options, clock);
    }
}
