using Saldo.Core.Dtos;
using Saldo.Core.Entities;
using Saldo.Core.Enums;
using Saldo.Core.Services;
using Saldo.Core.Tests.TestSupport;
using Microsoft.EntityFrameworkCore;

namespace Saldo.Core.Tests;

public class CategoryServiceTests : IDisposable
{
    private static readonly DateOnly Today = SqliteTestDatabase.DefaultToday;

    private readonly SqliteTestDatabase _db = new();
    private readonly CategoryService _sut;

    public CategoryServiceTests()
    {
        _sut = _db.Categories;
    }

    public void Dispose()
    {
        _db.Dispose();
        GC.SuppressFinalize(this);
    }

    private Task<Entry> AddEntryAsync(int categoryId, int? subcategoryId = null) => _db.Entries.AddEntryAsync(new EntryDraft
    {
        Date = Today,
        Amount = 1000m,
        Type = EntryType.Expense,
        CategoryId = categoryId,
        SubcategoryId = subcategoryId,
    });

    [Fact]
    public async Task ANewDatabase_HasNoCategoriesOfItsOwn()
    {
        // "Uncategorized" used to be created in every database and meant nothing.
        Assert.Empty(await _sut.GetActiveCategoriesAsync());
    }

    [Fact]
    public async Task CreateCategoryAsync_PersistsTrimmedNameAndCategory()
    {
        var category = await _sut.CreateCategoryAsync("  Groceries  ");

        Assert.Equal("Groceries", category.Name);
        var active = await _sut.GetActiveCategoriesAsync();
        Assert.Contains(active, t => t.Id == category.Id && t.Name == "Groceries");
    }

    [Fact]
    public async Task CreateCategoryAsync_TakesItsColourInTheSameWrite()
    {
        var category = await _sut.CreateCategoryAsync("Groceries", "#aabbcc");

        Assert.Equal("#AABBCC", category.Color);
        await Assert.ThrowsAsync<UserErrorException>(() => _sut.CreateCategoryAsync("Rent", "blue"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task CreateCategoryAsync_WithEmptyName_IsAUserError(string name)
    {
        var error = await Assert.ThrowsAsync<UserErrorException>(() => _sut.CreateCategoryAsync(name));

        // A sentence for the user, not an exception's "(Parameter 'name')".
        Assert.Equal("Enter a name.", error.Message);
    }

    [Fact]
    public async Task CreateCategoryAsync_RefusesANameThatIsTooLong()
    {
        await Assert.ThrowsAsync<UserErrorException>(() => _sut.CreateCategoryAsync(new string('x', Category.MaxNameLength + 1)));
    }

    [Fact]
    public async Task CreateCategoryAsync_WithDuplicateName_WhateverTheCase_IsAUserError()
    {
        await _sut.CreateCategoryAsync("Groceries");

        var error = await Assert.ThrowsAsync<UserErrorException>(() => _sut.CreateCategoryAsync("groceries"));
        Assert.Contains("Groceries", error.Message);
        Assert.Equal(["Groceries"], error.Args);
    }

    [Fact]
    public async Task UpdateCategoryAsync_RenamingToExistingName_IsAUserError_ButItsOwnNameIsFine()
    {
        await _sut.CreateCategoryAsync("Groceries");
        var rent = await _sut.CreateCategoryAsync("Rent");

        await Assert.ThrowsAsync<UserErrorException>(() => _sut.UpdateCategoryAsync(rent.Id, "Groceries"));

        // Changing only the capitals, or only the colour, is not a clash with itself.
        await _sut.UpdateCategoryAsync(rent.Id, "RENT", "#112233");
        var updated = (await _sut.GetActiveCategoriesAsync()).Single(c => c.Id == rent.Id);
        Assert.Equal(("RENT", "#112233"), (updated.Name, updated.Color));
    }

    [Fact]
    public async Task ArchiveCategoryAsync_RemovesCategoryFromActiveList_AndRestoreBringsItBack()
    {
        var category = await _sut.CreateCategoryAsync("Old Subscription");

        await _sut.ArchiveCategoryAsync(category.Id);
        Assert.DoesNotContain(await _sut.GetActiveCategoriesAsync(), t => t.Id == category.Id);
        Assert.Contains(await _sut.GetCategoryTreeAsync(includeArchived: true), n => n.Category.Id == category.Id && n.Category.IsArchived);

        await _sut.RestoreCategoryAsync(category.Id);
        Assert.Contains(await _sut.GetActiveCategoriesAsync(), t => t.Id == category.Id);
    }

    [Fact]
    public async Task AnArchivedName_IsStillTaken_AndTheMessageSaysItCanBeRestored()
    {
        var category = await _sut.CreateCategoryAsync("Groceries");
        await _sut.ArchiveCategoryAsync(category.Id);

        var error = await Assert.ThrowsAsync<UserErrorException>(() => _sut.CreateCategoryAsync("Groceries"));

        Assert.Contains("archived", error.Message);
        Assert.Contains("Restore", error.Message);
    }

    [Fact]
    public async Task DeleteCategoryAsync_WhenUnused_Succeeds_AndLeavesANote()
    {
        var category = await _sut.CreateCategoryAsync("Unused");

        await _sut.DeleteCategoryAsync(category.Id);

        Assert.DoesNotContain(await _sut.GetActiveCategoriesAsync(), t => t.Id == category.Id);
        await using var context = _db.ContextFactory.CreateDbContext();
        var note = Assert.Single(await context.DeletedRecords.ToListAsync());
        Assert.Equal((category.Uid, "Categories"), (note.Uid, note.Kind));
    }

    [Fact]
    public async Task DeleteCategoryAsync_WhenReferencedByEntry_IsAUserError()
    {
        var category = await _sut.CreateCategoryAsync("Rent");
        await AddEntryAsync(category.Id);

        await Assert.ThrowsAsync<UserErrorException>(() => _sut.DeleteCategoryAsync(category.Id));
    }

    [Fact]
    public async Task ADeletedEntry_NoLongerKeepsItsCategoryAlive()
    {
        var category = await _sut.CreateCategoryAsync("Rent");
        var lunch = await _sut.CreateSubcategoryAsync(category.Id, "Lunch");
        var entry = await AddEntryAsync(category.Id, lunch.Id);
        await _db.Entries.DeleteEntryAsync(entry.Id);

        await _sut.DeleteCategoryAsync(category.Id);

        await using var context = _db.ContextFactory.CreateDbContext();
        Assert.Empty(await context.Categories.ToListAsync());
        Assert.Empty(await context.Entries.IgnoreQueryFilters().ToListAsync());
        Assert.Equal(
            ["Categories", "Entries", "Subcategories"],
            (await context.DeletedRecords.Select(d => d.Kind).ToListAsync()).Order());
    }

    [Fact]
    public async Task GetCategoryTreeAsync_SaysWhatIsInUse_ByNameWhateverTheCase()
    {
        var food = await _sut.CreateCategoryAsync("food");
        var car = await _sut.CreateCategoryAsync("Car");
        var zoo = await _sut.CreateCategoryAsync("Zoo");
        var lunch = await _sut.CreateSubcategoryAsync(food.Id, "Lunch");
        await _sut.CreateSubcategoryAsync(food.Id, "dinner");
        await AddEntryAsync(food.Id, lunch.Id);
        await AddEntryAsync(food.Id);
        var deleted = await AddEntryAsync(zoo.Id);
        await _db.Entries.DeleteEntryAsync(deleted.Id);

        var tree = await _sut.GetCategoryTreeAsync();

        Assert.Equal(["Car", "food", "Zoo"], tree.Select(n => n.Category.Name));
        var foodNode = tree.Single(n => n.Category.Id == food.Id);
        Assert.Equal(2, foodNode.EntryCount);
        Assert.Equal(["dinner", "Lunch"], foodNode.Subcategories.Select(s => s.Subcategory.Name));
        Assert.True(foodNode.Subcategories.Single(s => s.Subcategory.Id == lunch.Id).IsInUse);
        Assert.False(foodNode.Subcategories.Single(s => s.Subcategory.Name == "dinner").IsInUse);
        Assert.False(tree.Single(n => n.Category.Id == car.Id).IsInUse);

        // Only an entry that still exists counts as use.
        Assert.False(tree.Single(n => n.Category.Id == zoo.Id).IsInUse);
    }

    [Fact]
    public async Task CreateStarterCategoriesAsync_AddsWhatIsMissing_Once()
    {
        await _sut.CreateCategoryAsync("groceries");
        StarterCategory[] starters =
        [
            new("Groceries", []),
            new("Home", ["Rent", "Energy", "rent"]),
            new("Salary", []),
        ];

        Assert.Equal(2, await _sut.CreateStarterCategoriesAsync(starters));
        Assert.Equal(0, await _sut.CreateStarterCategoriesAsync(starters));

        var tree = await _sut.GetCategoryTreeAsync();
        Assert.Equal(["groceries", "Home", "Salary"], tree.Select(n => n.Category.Name));
        Assert.Equal(["Energy", "Rent"], tree.Single(n => n.Category.Name == "Home").Subcategories.Select(s => s.Subcategory.Name));
        Assert.Equal(3, tree.Select(n => n.Category.Color).Distinct().Count());
    }

    [Fact]
    public async Task GetPortfolioCategoriesAsync_FiltersByCategory()
    {
        await _sut.CreateCategoryAsync("Groceries");
        var investment = (await _sut.EnsureFixedCategoriesAsync())[0];
        var pension = (await _sut.EnsureFixedCategoriesAsync())[1];

        var allPortfolioCategories = await _sut.GetPortfolioCategoriesAsync();
        Assert.Equal([investment.Id, pension.Id], allPortfolioCategories.Select(c => c.Id));

        var investmentOnly = await _sut.GetPortfolioCategoriesAsync(PortfolioCategory.Investment);
        Assert.Single(investmentOnly);
        Assert.Equal(investment.Id, investmentOnly[0].Id);

        var pensionOnly = await _sut.GetPortfolioCategoriesAsync(PortfolioCategory.Pension);
        Assert.Single(pensionOnly);
        Assert.Equal(pension.Id, pensionOnly[0].Id);
    }

    [Fact]
    public async Task EnsureFixedCategoriesAsync_CreatesInvestmentPensionAndDebtOnce()
    {
        var first = await _sut.EnsureFixedCategoriesAsync();
        var second = await _sut.EnsureFixedCategoriesAsync();

        Assert.Equal([PortfolioCategory.Investment, PortfolioCategory.Pension, PortfolioCategory.Debt], first.Select(c => c.PortfolioCategory));
        Assert.Equal(["Investment", "Pension", "Debt"], first.Select(c => c.Name));
        Assert.Equal(first.Select(c => c.Id), second.Select(c => c.Id));

        // Without a role asked for, the portfolios only: Debt is not one.
        Assert.Equal(2, (await _sut.GetPortfolioCategoriesAsync()).Count);
        Assert.Single(await _sut.GetPortfolioCategoriesAsync(PortfolioCategory.Debt));

        // The same identity in every database, so two copies agree on which is which.
        Assert.Equal([Category.InvestmentUid, Category.PensionUid, Category.DebtUid], second.Select(c => c.Uid));
    }

    [Fact]
    public async Task EnsureFixedCategoriesAsync_UsesTheNamesItIsGiven_OnlyWhenCreating()
    {
        var dutch = await _sut.EnsureFixedCategoriesAsync("Beleggingen", "Pensioen", "Schulden");
        var later = await _sut.EnsureFixedCategoriesAsync("Investment", "Pension", "Debt");

        Assert.Equal(["Beleggingen", "Pensioen", "Schulden"], dutch.Select(c => c.Name));
        Assert.Equal(["Beleggingen", "Pensioen", "Schulden"], later.Select(c => c.Name));
    }

    [Fact]
    public async Task EnsureFixedCategoriesAsync_AdoptsSameNamedOrdinaryCategory()
    {
        var existing = await _sut.CreateCategoryAsync("pension");

        var fixedOnes = await _sut.EnsureFixedCategoriesAsync();

        Assert.Equal(existing.Id, fixedOnes[1].Id);
        Assert.Equal(PortfolioCategory.Pension, fixedOnes[1].PortfolioCategory);
    }

    [Fact]
    public async Task EnsureFixedCategoriesAsync_OnAnExistingLedger_AddsDebt_AndAdoptsACategoryCalledDebt()
    {
        // A ledger from before 0.4.0: Investment and Pension, and the user's own "Schulden".
        await _sut.EnsureFixedCategoriesAsync("Beleggingen", "Pensioen", "Schulden");
        var ledger = _db.ContextFactory.CreateDbContext();
        var debt = ledger.Categories.Single(c => c.PortfolioCategory == PortfolioCategory.Debt);
        debt.PortfolioCategory = PortfolioCategory.None;
        await ledger.SaveChangesAsync();
        await ledger.DisposeAsync();

        var again = await _sut.EnsureFixedCategoriesAsync("Beleggingen", "Pensioen", "Schulden");

        // Adopted, by the name in the ledger's language: its history comes along.
        Assert.Equal(debt.Id, again[2].Id);
        Assert.Equal(PortfolioCategory.Debt, again[2].PortfolioCategory);
        Assert.Equal(3, (await _sut.GetActiveCategoriesAsync()).Count);
    }

    [Theory]
    [InlineData("Investment", "Pension", "Debt")]
    [InlineData("Beleggingen", "Pensioen", "Schulden")]
    [InlineData("Investasi", "Pensiun", "Utang")]
    public async Task EnsureFixedCategoriesAsync_GivesAnExistingLedgerDebtInItsLanguage(string investment, string pension, string debt)
    {
        // Created before Debt existed: only the first two are there.
        await _sut.CreateCategoryAsync("Groceries");
        await using (var context = _db.ContextFactory.CreateDbContext())
        {
            context.Categories.Add(new Category { Name = investment, PortfolioCategory = PortfolioCategory.Investment, Uid = Category.InvestmentUid });
            context.Categories.Add(new Category { Name = pension, PortfolioCategory = PortfolioCategory.Pension, Uid = Category.PensionUid });
            await context.SaveChangesAsync();
        }

        var builtIns = await _sut.EnsureFixedCategoriesAsync(investment, pension, debt);

        Assert.Equal([investment, pension, debt], builtIns.Select(c => c.Name));
        Assert.Equal(Category.DebtUid, builtIns[2].Uid);
    }

    [Fact]
    public async Task EnsureFixedCategoriesAsync_KeepsARenamedFixedCategory()
    {
        var investment = (await _sut.EnsureFixedCategoriesAsync())[0];
        await _sut.UpdateCategoryAsync(investment.Id, "Beleggen");

        var again = await _sut.EnsureFixedCategoriesAsync();

        // The role identifies it, not the name, so no second "Investment" appears.
        Assert.Equal(investment.Id, again[0].Id);
        Assert.Equal("Beleggen", again[0].Name);
    }

    [Fact]
    public async Task FixedCategories_CannotBeArchivedOrDeleted()
    {
        foreach (var category in await _sut.EnsureFixedCategoriesAsync())
        {
            await Assert.ThrowsAsync<UserErrorException>(() => _sut.ArchiveCategoryAsync(category.Id));
            await Assert.ThrowsAsync<UserErrorException>(() => _sut.DeleteCategoryAsync(category.Id));
        }

        Assert.Equal(3, (await _sut.GetActiveCategoriesAsync()).Count(c => c.PortfolioCategory != PortfolioCategory.None));
    }

    [Fact]
    public async Task CreateCategoryAsync_NeverCarriesARole()
    {
        await _sut.EnsureFixedCategoriesAsync();

        var broker = await _sut.CreateCategoryAsync("Broker B");

        Assert.Equal(PortfolioCategory.None, broker.PortfolioCategory);
        Assert.Equal(2, (await _sut.GetPortfolioCategoriesAsync()).Count);
    }
}
