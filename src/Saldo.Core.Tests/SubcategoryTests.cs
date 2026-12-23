using Saldo.Core.Appearance;
using Saldo.Core.Dtos;
using Saldo.Core.Enums;
using Saldo.Core.Services;
using Saldo.Core.Tests.TestSupport;
using Microsoft.EntityFrameworkCore;

namespace Saldo.Core.Tests;

public class SubcategoryTests : IDisposable
{
    private readonly SqliteTestDatabase _db = new();
    private readonly CategoryService _categories;
    private readonly EntryService _entries;

    public SubcategoryTests()
    {
        _categories = _db.Categories;
        _entries = _db.Entries;
    }

    public void Dispose()
    {
        _db.Dispose();
        GC.SuppressFinalize(this);
    }

    [Fact]
    public async Task CreateSubcategoryAsync_hangs_it_off_its_category()
    {
        var food = await _categories.CreateCategoryAsync("Food");

        var groceries = await _categories.CreateSubcategoryAsync(food.Id, "  Groceries  ");

        Assert.Equal("Groceries", groceries.Name);
        Assert.Equal(food.Id, groceries.CategoryId);
    }

    [Fact]
    public async Task CreateSubcategoryAsync_rejects_an_unknown_category()
    {
        await Assert.ThrowsAsync<UserErrorException>(
            () => _categories.CreateSubcategoryAsync(999, "Groceries"));
    }

    [Fact]
    public async Task CreateSubcategoryAsync_rejects_an_empty_name()
    {
        var food = await _categories.CreateCategoryAsync("Food");

        await Assert.ThrowsAsync<UserErrorException>(
            () => _categories.CreateSubcategoryAsync(food.Id, "   "));
    }

    [Fact]
    public async Task A_name_can_repeat_under_a_different_category()
    {
        var food = await _categories.CreateCategoryAsync("Food");
        var travel = await _categories.CreateCategoryAsync("Travel");

        await _categories.CreateSubcategoryAsync(food.Id, "Other");
        var second = await _categories.CreateSubcategoryAsync(travel.Id, "Other");

        Assert.Equal(travel.Id, second.CategoryId);
    }

    [Fact]
    public async Task A_name_cannot_repeat_within_one_category_and_the_message_says_subcategory()
    {
        var food = await _categories.CreateCategoryAsync("Food");
        await _categories.CreateSubcategoryAsync(food.Id, "Lunch");

        var error = await Assert.ThrowsAsync<UserErrorException>(
            () => _categories.CreateSubcategoryAsync(food.Id, "lunch"));

        // It used to say "A category named 'Lunch' already exists".
        Assert.StartsWith("A subcategory named", error.Message);
        Assert.Contains("Food", error.Message);
    }

    [Fact]
    public async Task Renaming_a_subcategory_onto_a_sibling_is_refused()
    {
        var food = await _categories.CreateCategoryAsync("Food");
        await _categories.CreateSubcategoryAsync(food.Id, "Lunch");
        var dinner = await _categories.CreateSubcategoryAsync(food.Id, "Dinner");

        await Assert.ThrowsAsync<UserErrorException>(() => _categories.RenameSubcategoryAsync(dinner.Id, "Lunch"));

        await _categories.RenameSubcategoryAsync(dinner.Id, "Supper");
        Assert.Equal(["Lunch", "Supper"], (await _categories.GetSubcategoriesAsync(food.Id)).Select(s => s.Name));
    }

    [Fact]
    public async Task GetSubcategoriesAsync_returns_only_the_active_ones_of_that_category()
    {
        var food = await _categories.CreateCategoryAsync("Food");
        var travel = await _categories.CreateCategoryAsync("Travel");
        await _categories.CreateSubcategoryAsync(food.Id, "Lunch");
        var gone = await _categories.CreateSubcategoryAsync(food.Id, "Dinner");
        await _categories.CreateSubcategoryAsync(travel.Id, "Flights");
        await _categories.ArchiveSubcategoryAsync(gone.Id);

        var active = await _categories.GetSubcategoriesAsync(food.Id);

        Assert.Equal(["Lunch"], active.Select(s => s.Name));
    }

    [Fact]
    public async Task An_archived_subcategory_can_be_restored()
    {
        var food = await _categories.CreateCategoryAsync("Food");
        var dinner = await _categories.CreateSubcategoryAsync(food.Id, "Dinner");
        await _categories.ArchiveSubcategoryAsync(dinner.Id);

        var archived = (await _categories.GetCategoryTreeAsync(includeArchived: true)).Single().Subcategories.Single();
        Assert.True(archived.Subcategory.IsArchived);

        await _categories.RestoreSubcategoryAsync(dinner.Id);

        Assert.Equal(["Dinner"], (await _categories.GetSubcategoriesAsync(food.Id)).Select(s => s.Name));
    }

    [Fact]
    public async Task An_entry_can_leave_the_subcategory_empty()
    {
        var food = await _categories.CreateCategoryAsync("Food");

        var entry = await _entries.AddEntryAsync(new EntryDraft
        {
            Date = new DateOnly(2026, 1, 1),
            Amount = 10m,
            Type = EntryType.Expense,
            CategoryId = food.Id,
        });

        Assert.Null(entry.SubcategoryId);
    }

    [Fact]
    public async Task An_entry_keeps_the_subcategory_it_was_given()
    {
        var food = await _categories.CreateCategoryAsync("Food");
        var lunch = await _categories.CreateSubcategoryAsync(food.Id, "Lunch");

        var entry = await _entries.AddEntryAsync(new EntryDraft
        {
            Date = new DateOnly(2026, 1, 1),
            Amount = 10m,
            Type = EntryType.Expense,
            CategoryId = food.Id,
            SubcategoryId = lunch.Id,
        });

        var loaded = (await _entries.GetEntriesAsync(new DateOnly(2026, 1, 1), new DateOnly(2026, 1, 1))).Single();

        Assert.Equal(lunch.Id, entry.SubcategoryId);
        Assert.Equal("Lunch", loaded.Subcategory!.Name);
    }

    [Fact]
    public async Task A_subcategory_in_use_cannot_be_deleted()
    {
        var food = await _categories.CreateCategoryAsync("Food");
        var lunch = await _categories.CreateSubcategoryAsync(food.Id, "Lunch");
        await _entries.AddEntryAsync(new EntryDraft
        {
            Date = new DateOnly(2026, 1, 1),
            Amount = 10m,
            Type = EntryType.Expense,
            CategoryId = food.Id,
            SubcategoryId = lunch.Id,
        });

        await Assert.ThrowsAsync<UserErrorException>(() => _categories.DeleteSubcategoryAsync(lunch.Id));
    }

    [Fact]
    public async Task A_holding_with_a_valuation_cannot_be_deleted()
    {
        var investment = (await _categories.EnsureFixedCategoriesAsync())[0];
        var broker = await _categories.CreateSubcategoryAsync(investment.Id, "Broker");
        await _db.Investments.AddValuationAsync(investment.Id, broker.Id, new DateOnly(2026, 1, 1), 100m);

        await Assert.ThrowsAsync<UserErrorException>(() => _categories.DeleteSubcategoryAsync(broker.Id));
    }

    [Fact]
    public async Task An_unused_subcategory_can_be_deleted()
    {
        var food = await _categories.CreateCategoryAsync("Food");
        var lunch = await _categories.CreateSubcategoryAsync(food.Id, "Lunch");

        await _categories.DeleteSubcategoryAsync(lunch.Id);

        Assert.Empty(await _categories.GetSubcategoriesAsync(food.Id));
    }

    [Fact]
    public async Task Deleting_a_category_takes_its_subcategories_with_it()
    {
        var food = await _categories.CreateCategoryAsync("Food");
        await _categories.CreateSubcategoryAsync(food.Id, "Lunch");

        await _categories.DeleteCategoryAsync(food.Id);

        await using var context = await _db.ContextFactory.CreateDbContextAsync();
        Assert.Empty(await context.Subcategories.ToListAsync());
    }

    [Fact]
    public async Task Each_new_category_gets_a_different_colour()
    {
        var first = await _categories.CreateCategoryAsync("Food");
        var second = await _categories.CreateCategoryAsync("Car");

        Assert.NotEqual(first.Color, second.Color);
        Assert.True(CategoryColors.IsValid(first.Color));
        Assert.True(CategoryColors.IsValid(second.Color));
    }

    [Fact]
    public async Task The_colour_can_be_changed_and_is_stored_uppercase()
    {
        var food = await _categories.CreateCategoryAsync("Food");

        await _categories.SetCategoryColorAsync(food.Id, "#aabbcc");

        var reloaded = (await _categories.GetActiveCategoriesAsync()).Single(c => c.Id == food.Id);
        Assert.Equal("#AABBCC", reloaded.Color);
    }

    [Theory]
    [InlineData("aabbcc")]
    [InlineData("#abc")]
    [InlineData("#gggggg")]
    [InlineData("")]
    public async Task A_colour_that_is_not_hex_is_rejected(string color)
    {
        var food = await _categories.CreateCategoryAsync("Food");

        await Assert.ThrowsAsync<UserErrorException>(() => _categories.SetCategoryColorAsync(food.Id, color));
    }

    [Fact]
    public void CategoryColors_cycles_through_shades_once_the_wheel_runs_out()
    {
        var first = CategoryColors.ForIndex(0);
        var ninth = CategoryColors.ForIndex(8);

        Assert.NotEqual(first, ninth);
        Assert.True(CategoryColors.IsValid(ninth));
        Assert.True(CategoryColors.IsValid(CategoryColors.ForIndex(47)));
    }
}
