using Saldo.Core.Dtos;
using Saldo.Core.Entities;
using Saldo.Core.Enums;
using Saldo.Core.Services;
using Saldo.Core.Tests.TestSupport;
using Microsoft.EntityFrameworkCore;

namespace Saldo.Core.Tests;

public class EntryServiceTests : IDisposable
{
    private static readonly DateOnly Today = SqliteTestDatabase.DefaultToday;

    private readonly SqliteTestDatabase _db = new();
    private readonly EntryService _sut;
    private readonly CategoryService _categoryService;

    public EntryServiceTests()
    {
        _sut = _db.Entries;
        _categoryService = _db.Categories;
    }

    public void Dispose()
    {
        _db.Dispose();
        GC.SuppressFinalize(this);
    }

    private async Task<int> CreateCategoryAsync(string name = "Groceries")
    {
        var category = await _categoryService.CreateCategoryAsync(name);
        return category.Id;
    }

    private static EntryDraft Draft(int categoryId, decimal amount = 10m, DateOnly? date = null, EntryType type = EntryType.Expense) => new()
    {
        Date = date ?? Today,
        Amount = amount,
        Type = type,
        CategoryId = categoryId,
    };

    [Fact]
    public async Task TidyStoredAmounts_RoundsAndCapsWhatVersion01Stored_Once()
    {
        var categoryId = await CreateCategoryAsync();
        var portfolio = (await _categoryService.EnsureFixedCategoriesAsync())[0];

        // Written straight to the database, as 0.1 wrote them: past every check the service has now.
        await using (var context = await _db.ContextFactory.CreateDbContextAsync())
        {
            Entry Stored(decimal amount) => new()
            {
                Date = Today, Amount = amount, Type = EntryType.Expense, CategoryId = categoryId,
                CreatedUtc = DateTime.UtcNow, ModifiedUtc = DateTime.UtcNow,
            };

            context.Entries.AddRange(Stored(1.239m), Stored(0.005m), Stored(decimal.MaxValue), Stored(12.50m));
            context.PortfolioValuations.Add(new PortfolioValuation
            {
                CategoryId = portfolio.Id, Date = Today, Value = 100.005m, CreatedUtc = DateTime.UtcNow,
            });
            await context.SaveChangesAsync();
        }

        var changed = await _sut.TidyStoredAmountsAsync();

        Assert.Equal(4, changed);
        await using (var context = await _db.ContextFactory.CreateDbContextAsync())
        {
            var amounts = (await context.Entries.Select(e => e.Amount).ToListAsync()).Order().ToList();
            Assert.Equal([0.01m, 1.24m, 12.50m, Money.Largest], amounts);
            Assert.Equal(100.01m, (await context.PortfolioValuations.SingleAsync()).Value);

            // The sum that used to overflow and take the Ledger, Analytics and Emergency fund down.
            Assert.Equal(Money.Largest + 13.75m, amounts.Sum());
        }

        Assert.Equal(0, await _sut.TidyStoredAmountsAsync());
    }

    [Fact]
    public async Task AddEntryAsync_WithValidDraft_Persists()
    {
        var categoryId = await CreateCategoryAsync();
        var draft = new EntryDraft
        {
            Date = new DateOnly(2026, 6, 15),
            Amount = 55.25m,
            Type = EntryType.Expense,
            CategoryId = categoryId,
            Description = "  Weekly shop  ",
            IsOneTimeBigExpense = false,
        };

        var entry = await _sut.AddEntryAsync(draft);

        var fetched = await _sut.GetEntriesAsync(draft.Date, draft.Date);
        Assert.Single(fetched);
        Assert.Equal(entry.Id, fetched[0].Id);
        Assert.Equal(55.25m, fetched[0].Amount);
        Assert.Equal("Weekly shop", fetched[0].Description);
        Assert.NotEqual(Guid.Empty, fetched[0].Uid);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-10)]
    [InlineData(0.001)]
    public async Task AddEntryAsync_WithAnAmountThatIsNotAboveZero_IsAUserError(decimal amount)
    {
        var categoryId = await CreateCategoryAsync();

        var error = await Assert.ThrowsAsync<UserErrorException>(() => _sut.AddEntryAsync(Draft(categoryId, amount)));
        Assert.Equal("Enter an amount above zero.", error.Key);
    }

    [Fact]
    public async Task AddEntryAsync_RoundsToCents_AHalfAwayFromZero()
    {
        var categoryId = await CreateCategoryAsync();

        var up = await _sut.AddEntryAsync(Draft(categoryId, 1.239m));
        var half = await _sut.AddEntryAsync(Draft(categoryId, 2.125m));

        Assert.Equal(1.24m, up.Amount);

        // Banker's rounding would give 2.12; the formatter, and people, say 2.13.
        Assert.Equal(2.13m, half.Amount);
    }

    [Fact]
    public async Task AddEntryAsync_RefusesAnAbsurdAmount_SoTotalsCanNeverOverflow()
    {
        var categoryId = await CreateCategoryAsync();

        await Assert.ThrowsAsync<UserErrorException>(() => _sut.AddEntryAsync(Draft(categoryId, decimal.MaxValue)));
        await Assert.ThrowsAsync<UserErrorException>(() => _sut.AddEntryAsync(Draft(categoryId, Money.Largest + 0.01m)));

        var largest = await _sut.AddEntryAsync(Draft(categoryId, Money.Largest));
        Assert.Equal(Money.Largest, largest.Amount);
    }

    [Theory]
    [InlineData(1899)]
    [InlineData(2201)]
    public async Task AddEntryAsync_RefusesAYearThatCanOnlyBeATypo(int year)
    {
        var categoryId = await CreateCategoryAsync();

        await Assert.ThrowsAsync<UserErrorException>(() => _sut.AddEntryAsync(Draft(categoryId, date: new DateOnly(year, 1, 1))));
    }

    [Fact]
    public async Task AddEntryAsync_RefusesAMissingCategory_AndASubcategoryOfAnotherCategory()
    {
        var food = await CreateCategoryAsync("Food");
        var car = await CreateCategoryAsync("Car");
        var fuel = await _categoryService.CreateSubcategoryAsync(car, "Fuel");

        await Assert.ThrowsAsync<UserErrorException>(() => _sut.AddEntryAsync(Draft(9999)));
        await Assert.ThrowsAsync<UserErrorException>(() => _sut.AddEntryAsync(new EntryDraft
        {
            Date = Today, Amount = 10m, Type = EntryType.Expense, CategoryId = food, SubcategoryId = fuel.Id,
        }));
    }

    [Fact]
    public async Task AnArchivedCategory_TakesNoNewEntries_ButAnEntryThatHasItCanStillBeEdited()
    {
        var food = await CreateCategoryAsync("Food");
        var lunch = await _categoryService.CreateSubcategoryAsync(food, "Lunch");
        var entry = await _sut.AddEntryAsync(new EntryDraft
        {
            Date = Today, Amount = 10m, Type = EntryType.Expense, CategoryId = food, SubcategoryId = lunch.Id,
        });
        await _categoryService.ArchiveSubcategoryAsync(lunch.Id);
        await _categoryService.ArchiveCategoryAsync(food);

        await Assert.ThrowsAsync<UserErrorException>(() => _sut.AddEntryAsync(Draft(food)));

        await _sut.UpdateEntryAsync(entry.Id, new EntryDraft
        {
            Date = Today, Amount = 12m, Type = EntryType.Expense, CategoryId = food, SubcategoryId = lunch.Id,
        });

        var updated = Assert.Single(await _sut.GetEntriesAsync(Today, Today));
        Assert.Equal(12m, updated.Amount);
        Assert.Equal(lunch.Id, updated.SubcategoryId);
    }

    [Fact]
    public async Task AddEntryAsync_RefusesADescriptionThatIsTooLong()
    {
        var categoryId = await CreateCategoryAsync();
        var draft = new EntryDraft
        {
            Date = Today, Amount = 10m, Type = EntryType.Expense, CategoryId = categoryId,
            Description = new string('x', Entry.MaxDescriptionLength + 1),
        };

        await Assert.ThrowsAsync<UserErrorException>(() => _sut.AddEntryAsync(draft));
    }

    [Fact]
    public async Task OpeningBalance_IsOnlyHonouredOnAPortfolioCategory_WhereItIsAlwaysAnExpense()
    {
        var food = await CreateCategoryAsync("Food");
        var investment = (await _categoryService.EnsureFixedCategoriesAsync())[0].Id;

        var ordinary = await _sut.AddEntryAsync(new EntryDraft
        {
            Date = Today, Amount = 10m, Type = EntryType.Income, CategoryId = food, IsOpeningBalance = true,
        });
        var opening = await _sut.AddEntryAsync(new EntryDraft
        {
            Date = Today, Amount = 5000m, Type = EntryType.Income, CategoryId = investment, IsOpeningBalance = true, IsOneTimeBigExpense = true,
        });

        Assert.False(ordinary.IsOpeningBalance);
        Assert.Equal(EntryType.Income, ordinary.Type);
        Assert.True(opening.IsOpeningBalance);
        Assert.Equal(EntryType.Expense, opening.Type);
        Assert.False(opening.IsOneTimeBigExpense);
    }

    [Fact]
    public async Task LedgerSummary_LeavesOpeningBalancesOutOfTheTotals()
    {
        var salary = await CreateCategoryAsync("Salary");
        var food = await CreateCategoryAsync("Food");
        var investment = (await _categoryService.EnsureFixedCategoriesAsync())[0].Id;
        await _sut.AddEntryAsync(Draft(salary, 3000m, type: EntryType.Income));
        await _sut.AddEntryAsync(Draft(food, 250m));
        await _sut.AddEntryAsync(Draft(food, 50m));
        await _sut.AddEntryAsync(new EntryDraft { Date = Today, Amount = 50_000m, Type = EntryType.Expense, CategoryId = investment, IsOpeningBalance = true });

        var entries = await _sut.GetEntriesAsync(Today, Today);
        var summary = LedgerSummary.Of(entries);

        Assert.Equal(4, entries.Count);
        Assert.Equal(3000m, summary.TotalIncome);
        Assert.Equal(300m, summary.TotalExpense);
        Assert.Equal(2700m, summary.Net);
    }

    [Fact]
    public async Task UpdateEntryAsync_OverwritesFields()
    {
        var categoryId = await CreateCategoryAsync();
        var otherCategoryId = await CreateCategoryAsync("Rent");
        var entry = await _sut.AddEntryAsync(Draft(categoryId, 10m, new DateOnly(2026, 1, 1)));

        await _sut.UpdateEntryAsync(entry.Id, new EntryDraft
        {
            Date = new DateOnly(2026, 2, 2),
            Amount = 999m,
            Type = EntryType.Expense,
            CategoryId = otherCategoryId,
            Description = "corrected",
            IsOneTimeBigExpense = true,
        });

        var fetched = await _sut.GetEntriesAsync(new DateOnly(2026, 2, 2), new DateOnly(2026, 2, 2));
        var updated = Assert.Single(fetched);
        Assert.Equal(999m, updated.Amount);
        Assert.Equal(otherCategoryId, updated.CategoryId);
        Assert.Equal("corrected", updated.Description);
        Assert.True(updated.IsOneTimeBigExpense);
        Assert.Equal(entry.Uid, updated.Uid);
    }

    [Fact]
    public async Task OneOff_IsDroppedFromAnIncomeEntry()
    {
        var categoryId = await CreateCategoryAsync();

        var entry = await _sut.AddEntryAsync(new EntryDraft
        {
            Date = Today, Amount = 10m, Type = EntryType.Income, CategoryId = categoryId, IsOneTimeBigExpense = true,
        });

        Assert.False(entry.IsOneTimeBigExpense);
    }

    [Fact]
    public async Task DeleteEntryAsync_SoftDeletes_ExcludedFromNormalQueriesButRowRetained()
    {
        var categoryId = await CreateCategoryAsync();
        var entry = await _sut.AddEntryAsync(Draft(categoryId, 20m));

        await _sut.DeleteEntryAsync(entry.Id);

        // Deleting what is already gone is not an error.
        await _sut.DeleteEntryAsync(entry.Id);

        var fetched = await _sut.GetEntriesAsync(DateOnly.MinValue, DateOnly.MaxValue);
        Assert.DoesNotContain(fetched, e => e.Id == entry.Id);

        await using var context = _db.ContextFactory.CreateDbContext();
        var stillInDb = await context.Entries.IgnoreQueryFilters().FirstOrDefaultAsync(e => e.Id == entry.Id);
        Assert.NotNull(stillInDb);
        Assert.True(stillInDb!.IsDeleted);
        Assert.NotNull(stillInDb.DeletedUtc);
    }

    [Fact]
    public async Task RestoreEntryAsync_UndoesASoftDelete()
    {
        var categoryId = await CreateCategoryAsync();
        var entry = await _sut.AddEntryAsync(Draft(categoryId, 20m));

        await _sut.DeleteEntryAsync(entry.Id);
        await _sut.RestoreEntryAsync(entry.Id);

        var fetched = await _sut.GetEntriesAsync(DateOnly.MinValue, DateOnly.MaxValue);
        var restored = Assert.Single(fetched, e => e.Id == entry.Id);
        Assert.False(restored.IsDeleted);
        Assert.Null(restored.DeletedUtc);
    }

    [Fact]
    public async Task PurgeDeletedAsync_RemovesOldDeletedEntriesForGood_AndNotesThem()
    {
        var categoryId = await CreateCategoryAsync();
        var old = await _sut.AddEntryAsync(Draft(categoryId, 1m));
        var recent = await _sut.AddEntryAsync(Draft(categoryId, 2m));
        var kept = await _sut.AddEntryAsync(Draft(categoryId, 3m));

        await _sut.DeleteEntryAsync(old.Id);
        _db.Clock.Today = Today.AddDays(40);
        await _sut.DeleteEntryAsync(recent.Id);

        var purged = await _sut.PurgeDeletedAsync(TimeSpan.FromDays(30));

        Assert.Equal(1, purged);
        await using var context = _db.ContextFactory.CreateDbContext();
        var left = await context.Entries.IgnoreQueryFilters().Select(e => e.Id).ToListAsync();
        Assert.Equal([recent.Id, kept.Id], left.Order());

        // The purged row leaves a note, so another copy of the data can tell it was deleted.
        var note = Assert.Single(await context.DeletedRecords.ToListAsync());
        Assert.Equal(old.Uid, note.Uid);
        Assert.Equal("Entries", note.Kind);

        await Assert.ThrowsAsync<UserErrorException>(() => _sut.RestoreEntryAsync(old.Id));
    }

    [Fact]
    public async Task GetDateBoundsAsync_WithNoEntries_ReturnsNull()
    {
        Assert.Null(await _sut.GetDateBoundsAsync());
    }

    [Fact]
    public async Task GetDateBoundsAsync_ReturnsFirstAndLastDate_IgnoringDeleted()
    {
        var categoryId = await CreateCategoryAsync();

        Task<Entry> Add(DateOnly date) => _sut.AddEntryAsync(Draft(categoryId, date: date));

        await Add(new DateOnly(2024, 3, 9));
        await Add(new DateOnly(2025, 12, 31));
        await Add(new DateOnly(2024, 11, 1));
        var deletedEarliest = await Add(new DateOnly(2020, 1, 1));
        await _sut.DeleteEntryAsync(deletedEarliest.Id);

        var bounds = await _sut.GetDateBoundsAsync();

        Assert.Equal((new DateOnly(2024, 3, 9), new DateOnly(2025, 12, 31)), bounds);
    }

    [Fact]
    public async Task GetEntriesAsync_FiltersByDateRangeAndCategory()
    {
        var groceriesId = await CreateCategoryAsync("Groceries");
        var rentId = await CreateCategoryAsync("Rent");

        await _sut.AddEntryAsync(Draft(groceriesId, 30m, new DateOnly(2026, 1, 10)));
        await _sut.AddEntryAsync(Draft(rentId, 900m, new DateOnly(2026, 2, 5)));
        await _sut.AddEntryAsync(Draft(groceriesId, 40m, new DateOnly(2026, 3, 1)));

        var januaryAndFebruary = await _sut.GetEntriesAsync(new DateOnly(2026, 1, 1), new DateOnly(2026, 2, 28));
        Assert.Equal(2, januaryAndFebruary.Count);

        var groceriesOnly = await _sut.GetEntriesAsync(DateOnly.MinValue, DateOnly.MaxValue, categoryIds: [groceriesId]);
        Assert.Equal(2, groceriesOnly.Count);
        Assert.All(groceriesOnly, e => Assert.Equal(groceriesId, e.CategoryId));

        // Untracked, yet entries of one category share the one Category object.
        Assert.Same(groceriesOnly[0].Category, groceriesOnly[1].Category);
    }

    [Fact]
    public async Task EveryChange_MovesTheChangeStamp()
    {
        var categoryId = await CreateCategoryAsync();
        var entry = await _sut.AddEntryAsync(Draft(categoryId));
        var created = entry.ModifiedUtc;

        _db.Clock.Today = Today.AddDays(1);
        await _sut.UpdateEntryAsync(entry.Id, Draft(categoryId, 11m));

        var updated = Assert.Single(await _sut.GetEntriesAsync(Today, Today));
        Assert.True(updated.ModifiedUtc > created);
        Assert.Equal(_db.Clock.UtcNow, updated.ModifiedUtc);
    }
}
