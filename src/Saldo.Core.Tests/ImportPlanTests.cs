using Saldo.Core.Dtos;
using Saldo.Core.Enums;
using Saldo.Core.Tests.TestSupport;
using Saldo.Core.Transfer;

namespace Saldo.Core.Tests;

/// <summary>The preview: duplicates, categories Saldo doesn't know, refusals, and the ledger's rules.</summary>
public sealed class ImportPlanTests : IDisposable
{
    private readonly SqliteTestDatabase _db = new();

    public void Dispose() => _db.Dispose();

    private ImportService Import => TransferSupport.Import(_db);

    private async Task<int> AddAsync(DateOnly date, decimal amount, EntryType type, int categoryId, string? description, int? subcategoryId = null) =>
        (await _db.Entries.AddEntryAsync(new EntryDraft { Date = date, Amount = amount, Type = type, CategoryId = categoryId, SubcategoryId = subcategoryId, Description = description })).Id;

    [Fact]
    public async Task A_row_like_an_existing_entry_is_a_likely_duplicate_and_unticked()
    {
        var food = await _db.Categories.CreateCategoryAsync("Food");
        await AddAsync(new DateOnly(2026, 5, 2), 23.45m, EntryType.Expense, food.Id, "Albert Heijn");

        var plan = await Import.PlanAsync(TransferSupport.Read(
            "Date,Description,Amount,Category\n" +
            "2026-05-02,albert heijn ,-23.45,Food\n" +
            "2026-05-02,Albert Heijn,-23.45,Food\n" +
            "2026-05-02,Albert Heijn,23.45,Food\n"), new ImportChoices());

        // One match uses up the one entry; the second identical row is new; income is another thing.
        Assert.Equal([PlannedStatus.LikelyDuplicate, PlannedStatus.New, PlannedStatus.New], plan.Entries.Select(e => e.Status));
        Assert.Equal([false, true, true], plan.Entries.Select(e => e.Included));
    }

    [Fact]
    public async Task A_likely_duplicate_ticked_by_hand_comes_in()
    {
        var food = await _db.Categories.CreateCategoryAsync("Food");
        await AddAsync(new DateOnly(2026, 5, 2), 23.45m, EntryType.Expense, food.Id, "Albert Heijn");
        var data = TransferSupport.Read("Date,Description,Amount,Category\n2026-05-02,Albert Heijn,-23.45,Food\n");
        var choices = new ImportChoices();
        choices.Ticked[2] = true;

        var result = await Import.ApplyAsync(data, choices);

        Assert.Equal(1, result.Entries);
        Assert.Equal(2, (await _db.Entries.GetEntriesAsync(DateOnly.MinValue, DateOnly.MaxValue)).Count);
    }

    [Fact]
    public async Task Categories_go_by_name_into_the_ledger_and_the_rest_are_made_unless_matched()
    {
        var food = await _db.Categories.CreateCategoryAsync("Food");
        var data = TransferSupport.Read(
            "Date,Description,Amount,Category,Subcategory\n" +
            "2026-05-02,AH,-23.45,food,Groceries\n" +
            "2026-05-03,Pay,3100,Salary,\n" +
            "2026-05-04,Cinema,-12,Fun,Films\n");

        var plan = await Import.PlanAsync(data, new ImportChoices());
        var byName = plan.Categories.ToDictionary(c => c.Incoming.Name);
        Assert.Equal(CategoryMatch.Existing, byName["food"].Match);
        Assert.Equal(food.Id, byName["food"].ExistingId);
        Assert.Equal(["Groceries"], byName["food"].NewSubcategories);
        Assert.Equal(CategoryMatch.New, byName["Salary"].Match);
        Assert.Equal(CategoryMatch.New, byName["Fun"].Match);

        // The user puts Fun into Food instead; its subcategory goes along under Food.
        var choices = new ImportChoices();
        choices.Categories[byName["Fun"].Incoming] = CategoryChoice.Into(food.Id);
        var result = await Import.ApplyAsync(data, choices);

        Assert.Equal(1, result.Categories);
        Assert.Equal(["Food", "Salary"], (await _db.Categories.GetActiveCategoriesAsync()).Select(c => c.Name));
        Assert.Equal(["Films", "Groceries"], (await _db.Categories.GetSubcategoriesAsync(food.Id)).Select(s => s.Name));
    }

    [Fact]
    public async Task Rows_without_a_category_go_to_the_fallback_or_where_the_user_says()
    {
        var food = await _db.Categories.CreateCategoryAsync("Food");
        var data = TransferSupport.Read("Date,Description,Amount\n2026-05-02,AH,-23.45\n2026-05-03,Pay,3100\n", fallback: "Geïmporteerd");

        var plan = await Import.PlanAsync(data, new ImportChoices());
        var fallback = Assert.Single(plan.Categories);
        Assert.Equal("Geïmporteerd", fallback.Incoming.Name);
        Assert.Equal(CategoryMatch.New, fallback.Match);

        var choices = new ImportChoices();
        choices.Categories[fallback.Incoming] = CategoryChoice.Into(food.Id);
        await Import.ApplyAsync(data, choices);
        Assert.Equal(["Food"], (await _db.Categories.GetActiveCategoriesAsync()).Select(c => c.Name));
    }

    [Fact]
    public async Task An_entry_in_Debt_must_name_a_debt_Saldo_knows()
    {
        await _db.Categories.EnsureFixedCategoriesAsync();
        await _db.Debts.AddDebtAsync("Car loan", 5000m, new DateOnly(2026, 1, 1), 6.9m);
        var plan = await Import.PlanAsync(TransferSupport.Read(
            "Date,Description,Amount,Category,Subcategory\n" +
            "2026-05-02,Repay,-200,Debt,Car loan\n" +
            "2026-05-03,Repay,-200,Debt,\n" +
            "2026-05-04,Repay,-200,Debt,Boat loan\n"), new ImportChoices());

        Assert.Equal([PlannedStatus.New, PlannedStatus.Skipped, PlannedStatus.Skipped], plan.Entries.Select(e => e.Status));
        Assert.Equal("An entry in Debt must say which debt it is for.", plan.Entries[1].Note!.Key);
        Assert.Equal("Saldo doesn't know the debt “{0}”. Add it on the Debt page first, then import again.", plan.Entries[2].Note!.Key);
        Assert.Equal(CategoryMatch.Existing, Assert.Single(plan.Categories).Match);
    }

    [Fact]
    public async Task Rows_that_cannot_be_read_are_skipped_with_the_reason()
    {
        var plan = await Import.PlanAsync(TransferSupport.Read(
            "Date,Description,Amount\n" +
            "2026-05-02,Fine,-1\n" +
            "someday,Bad date,-1\n" +
            "1850-01-01,Too early,-1\n" +
            "2026-05-03,Zero,0\n" +
            "2026-05-04,Too much,-1000000000000000\n" +
            "2026-05-05,Not a number,-twelve\n" +
            ",Total,-3\n"), new ImportChoices());

        Assert.Equal(
            [null, "Saldo can't read the date “{0}”.", "Saldo can't read the date “{0}”.", "The amount is zero.",
             "That amount is too large. The most Saldo accepts is {0}.", "Saldo can't read the amount “{0}”.", "There is no date."],
            plan.Entries.Select(e => e.Status == PlannedStatus.Skipped ? e.Note!.Key : null));
        Assert.Equal(1, plan.EntriesToAdd);
    }

    [Fact]
    public async Task Amounts_become_whole_cents()
    {
        await Import.ApplyAsync(TransferSupport.Read("Date,Description,Amount\n2026-05-02,Half,-12.345\n2026-05-03,Down,-0.004\n2026-05-04,Up,-0.005\n"), new ImportChoices());

        var amounts = (await _db.Entries.GetEntriesAsync(DateOnly.MinValue, DateOnly.MaxValue)).OrderBy(e => e.Date).Select(e => e.Amount);
        Assert.Equal([12.35m, 0.01m], amounts);
    }

    [Fact]
    public async Task An_opening_balance_stays_one_only_in_a_portfolio()
    {
        var source = new SqliteTestDatabase();
        try
        {
            await TransferSupport.SeedAsync(source);
            var data = await TransferSupport.ExportAsync(source);
            var opening = data.Entries.Single(e => e.IsOpeningBalance);
            Assert.Equal(PortfolioCategory.Investment, opening.Category!.Role);

            await Import.ApplyAsync(data, new ImportChoices());

            var entry = (await _db.Entries.GetEntriesAsync(DateOnly.MinValue, DateOnly.MaxValue)).Single(e => e.Uid == opening.Uid);
            Assert.True(entry.IsOpeningBalance);
            Assert.Equal(EntryType.Expense, entry.Type);

            // Its starting balance is not an opening balance, and comes in as a starting balance.
            var balance = await _db.StartingBalance.GetAsync();
            Assert.Equal(4_000m, balance!.Amount);
        }
        finally
        {
            source.Dispose();
        }
    }

    [Fact]
    public async Task The_built_ins_are_found_by_role_whatever_they_are_called()
    {
        var source = new SqliteTestDatabase();
        try
        {
            await TransferSupport.SeedAsync(source); // Beleggen, Pensioen, Schulden
            await _db.Categories.EnsureFixedCategoriesAsync("Investeringen", "Pensioen", "Schuld");
            var data = await TransferSupport.ExportAsync(source);

            var plan = await Import.PlanAsync(data, new ImportChoices());

            Assert.All(plan.Categories.Where(c => c.Incoming.Role != PortfolioCategory.None), c => Assert.Equal(CategoryMatch.Same, c.Match));
            await Import.ApplyAsync(data, new ImportChoices());
            Assert.Equal(3, (await _db.Categories.GetPortfolioCategoriesAsync()).Count + (await _db.Categories.GetPortfolioCategoriesAsync(PortfolioCategory.Debt)).Count);
            Assert.Equal("Investeringen", (await _db.Categories.GetPortfolioCategoriesAsync(PortfolioCategory.Investment)).Single().Name);
        }
        finally
        {
            source.Dispose();
        }
    }

    [Fact]
    public async Task A_valuation_on_a_day_the_holding_already_has_one_is_kept_as_the_ledger_has_it()
    {
        var source = new SqliteTestDatabase();
        try
        {
            await TransferSupport.SeedAsync(source);
            var data = await TransferSupport.ExportAsync(source);
            await _db.Categories.EnsureFixedCategoriesAsync();
            var investment = (await _db.Categories.GetPortfolioCategoriesAsync(PortfolioCategory.Investment)).Single();
            await _db.Investments.AddValuationAsync(investment.Id, null, new DateOnly(2026, 3, 31), 1m);

            var plan = await Import.PlanAsync(data, new ImportChoices());

            var loose = plan.Valuations.Single(v => v.Incoming.Subcategory is null && v.Incoming.Category.Role == PortfolioCategory.Investment);
            Assert.Equal(PlannedStatus.Skipped, loose.Status);
            Assert.Equal(1, plan.Valuations.Count(v => v.Status == PlannedStatus.Skipped));
        }
        finally
        {
            source.Dispose();
        }
    }

    [Fact]
    public async Task A_starting_balance_the_ledger_has_is_kept()
    {
        var source = new SqliteTestDatabase();
        try
        {
            await TransferSupport.SeedAsync(source);
            var data = await TransferSupport.ExportAsync(source);
            await _db.StartingBalance.SetAsync(123m, new DateOnly(2026, 1, 1));

            var plan = await Import.PlanAsync(data, new ImportChoices());

            Assert.Equal(PlannedStatus.Skipped, plan.StartingBalance);
            await Import.ApplyAsync(data, new ImportChoices());
            Assert.Equal(123m, (await _db.StartingBalance.GetAsync())!.Amount);
        }
        finally
        {
            source.Dispose();
        }
    }

    [Fact]
    public async Task A_file_with_nothing_new_is_refused()
    {
        var plan = await Import.PlanAsync(TransferSupport.Read("Date,Description,Amount\nnever,x,1\n"), new ImportChoices());
        Assert.False(plan.HasAnything(false));
        await Assert.ThrowsAsync<UserErrorException>(() => Import.ApplyAsync(TransferSupport.Read("Date,Description,Amount\nnever,x,1\n"), new ImportChoices()));
    }

    [Fact]
    public async Task A_new_category_the_user_unticks_every_row_of_is_not_made()
    {
        var data = TransferSupport.Read("Date,Description,Amount,Category\n2026-05-02,A,-1,Food\n2026-05-03,B,-2,Fun\n");
        var choices = new ImportChoices();
        choices.Ticked[3] = false;

        var plan = await Import.PlanAsync(data, choices);
        Assert.Equal(1, plan.CategoriesToCreate);

        await Import.ApplyAsync(data, choices);
        Assert.Equal(["Food"], (await _db.Categories.GetActiveCategoriesAsync()).Select(c => c.Name));
    }

    [Fact]
    public async Task A_later_export_format_is_refused()
    {
        using var stream = new MemoryStream();
        using (var zip = new System.IO.Compression.ZipArchive(stream, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true))
        {
            using var writer = new StreamWriter(zip.CreateEntry(SaldoExport.ManifestFile).Open());
            writer.Write("{\"format\":\"saldo-export\",\"formatVersion\":99}");
        }

        var bytes = stream.ToArray();
        Assert.True(SaldoExport.IsExport(bytes));
        var error = Assert.Throws<UserErrorException>(() => SaldoExport.Read(bytes, "later.zip"));
        Assert.Equal("That export was made by a newer Saldo. Update Saldo, then import it.", error.Key);
    }
}
