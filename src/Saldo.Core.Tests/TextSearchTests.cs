using Saldo.Core.Analytics;
using Saldo.Core.Dtos;
using Saldo.Core.Entities;
using Saldo.Core.Enums;
using Saldo.Core.Services;
using Saldo.Core.Tests.TestSupport;

namespace Saldo.Core.Tests;

/// <summary>
/// Text search (0.5.0): how <see cref="TextQuery"/> matches, and Analytics and the Ledger's filter
/// counting only what it matched.
/// </summary>
public class TextSearchTests : IDisposable
{
    private readonly SqliteTestDatabase _db = new();
    private readonly AnalyticsService _analytics;
    private readonly EntryService _entries;
    private readonly CategoryService _categories;

    public TextSearchTests()
    {
        _analytics = _db.Analytics;
        _entries = _db.Entries;
        _categories = _db.Categories;
    }

    public void Dispose()
    {
        _db.Dispose();
        GC.SuppressFinalize(this);
    }

    // ---- matching ----------------------------------------------------------------------------

    [Theory]
    [InlineData("albert heijn", "Albert Heijn Utrecht")]
    [InlineData("ALBERT", "Albert Heijn")]
    [InlineData("cafe", "Café de Paris")]
    [InlineData("Café", "cafe de paris")]
    [InlineData("zloty", "Złoty")]
    [InlineData("eten", "Etentje")]
    [InlineData("heijn albert", "Albert Heijn")]
    [InlineData("alb hei", "Albert Heijn")]
    [InlineData("  netflix  ", "Netflix")]
    [InlineData("strasse", "Hauptstraße")]
    public void A_word_is_found_whatever_its_case_or_accents_and_as_part_of_a_word(string typed, string text) =>
        Assert.True(TextQuery.Parse(typed).Matches(text));

    [Theory]
    [InlineData("albert jumbo", "Albert Heijn")]
    [InlineData("netflix", "Spotify")]
    [InlineData("rent", "")]
    public void Every_word_must_be_found(string typed, string text) =>
        Assert.False(TextQuery.Parse(typed).Matches(text));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Nothing_typed_matches_everything(string? typed)
    {
        var query = TextQuery.Parse(typed);

        Assert.True(query.IsEmpty);
        Assert.Same(TextQuery.None, query);
        Assert.True(query.Matches("anything"));
        Assert.True(query.Matches(new Entry { Description = null }));
    }

    [Fact]
    public void An_entry_is_searched_in_its_description_subcategory_and_category()
    {
        var food = new Category { Id = 1, Name = "Food" };
        var groceries = new Subcategory { Id = 2, Name = "Groceries", CategoryId = 1 };
        var entry = new Entry { CategoryId = 1, Category = food, SubcategoryId = 2, Subcategory = groceries, Description = "Albert Heijn" };

        Assert.True(TextQuery.Parse("albert").Matches(entry));
        Assert.True(TextQuery.Parse("grocer").Matches(entry));
        Assert.True(TextQuery.Parse("food").Matches(entry));

        // Each word may be in another of the three.
        Assert.True(TextQuery.Parse("food albert").Matches(entry));
        Assert.False(TextQuery.Parse("food jumbo").Matches(entry));

        // Apply agrees with Matches.
        Assert.Single(TextQuery.Parse("food albert").Apply([entry]));
        Assert.Empty(TextQuery.Parse("food jumbo").Apply([entry]));
    }

    [Fact]
    public void A_query_is_its_text()
    {
        Assert.Equal(TextQuery.Parse("rent "), TextQuery.Parse(" rent"));
        Assert.NotEqual(TextQuery.Parse("rent"), TextQuery.Parse("Rent"));
        Assert.Equal("rent", TextQuery.Parse("  rent ").Text);
    }

    // ---- Analytics ---------------------------------------------------------------------------

    [Fact]
    public async Task A_search_narrows_the_pivot_and_the_totals_to_what_matches()
    {
        var (food, groceries, _) = await FoodAsync();
        await AddAsync("2026-01-05", 60m, EntryType.Expense, food.Id, groceries.Id, "Albert Heijn");
        await AddAsync("2026-01-20", 25m, EntryType.Expense, food.Id, groceries.Id, "Jumbo");
        await AddAsync("2026-02-03", 40m, EntryType.Expense, food.Id, null, "albert heijn to go");
        await AddAsync("2026-02-10", 12m, EntryType.Income, food.Id, null, "Albert Heijn refund");
        await AddAsync("2026-03-01", 999m, EntryType.Expense, food.Id, null, "Restaurant");

        var all = await _analytics.GetOverviewAsync(2026, TimeGranularity.Month);
        var search = await _analytics.GetOverviewAsync(2026, TimeGranularity.Month, search: TextQuery.Parse("albert heijn"));

        Assert.Equal(5, all.EntryCount);
        Assert.Equal(3, search.EntryCount);
        Assert.Equal(["Jan", "Feb"], search.Pivot.Columns.Select(c => c.Label));
        Assert.Equal(-88m, search.Pivot.GrandTotal);
        Assert.Equal([-60m, -28m], search.Pivot.ColumnTotals);

        var row = Assert.Single(search.Pivot.Rows);
        Assert.Equal([-60m, -28m], row.Values);

        // The subcategory lines still add up to the row: Groceries, and the "(none)" line.
        Assert.Equal([-60m, -28m], row.Children.Select(c => c.Total));
        Assert.Equal([groceries.Id, (int?)null], row.Children.Select(c => c.SubcategoryId));

        var totals = Assert.Single(search.CategoryTotals);
        Assert.Equal((12m, 100m), (totals.Income, totals.Expense));

        // The year list is every year with entries, matched or not.
        Assert.Equal(all.Years, search.Years);
    }

    [Fact]
    public async Task A_search_finds_a_subcategory_or_category_by_its_name()
    {
        var (food, groceries, lunch) = await FoodAsync();
        var travel = await _categories.CreateCategoryAsync("Travel");
        await AddAsync("2026-01-05", 60m, EntryType.Expense, food.Id, groceries.Id);
        await AddAsync("2026-01-06", 15m, EntryType.Expense, food.Id, lunch.Id);
        await AddAsync("2026-01-07", 300m, EntryType.Expense, travel.Id, null, "Train to the groceries fair");

        var grocer = await _analytics.GetOverviewAsync(2026, TimeGranularity.Month, search: TextQuery.Parse("Grocer"));
        Assert.Equal(-360m, grocer.Pivot.GrandTotal);
        Assert.Equal(["Food", "Travel"], grocer.Pivot.Rows.Select(r => r.Name));

        var travelSearch = await _analytics.GetOverviewAsync(null, TimeGranularity.Year, search: TextQuery.Parse("travel"));
        Assert.Equal(-300m, travelSearch.Pivot.GrandTotal);
    }

    [Fact]
    public async Task A_search_matching_nothing_gives_an_empty_page_but_keeps_the_years()
    {
        var (food, _, _) = await FoodAsync();
        await AddAsync("2025-01-05", 60m, EntryType.Expense, food.Id, null, "Albert Heijn");
        await AddAsync("2026-01-05", 60m, EntryType.Expense, food.Id, null, "Albert Heijn");

        var overview = await _analytics.GetOverviewAsync(2026, TimeGranularity.Month, search: TextQuery.Parse("xyz"));

        Assert.Equal(0, overview.EntryCount);
        Assert.Same(PivotResult.Empty, overview.Pivot);
        Assert.Empty(overview.CategoryTotals);
        Assert.Equal([2026, 2025], overview.Years);
    }

    [Fact]
    public async Task A_search_over_all_years_has_a_column_per_year_with_a_match()
    {
        var (food, _, _) = await FoodAsync();
        await AddAsync("2024-03-01", 10m, EntryType.Expense, food.Id, null, "Netflix");
        await AddAsync("2025-03-01", 11m, EntryType.Expense, food.Id, null, "Spotify");
        await AddAsync("2026-03-01", 12m, EntryType.Expense, food.Id, null, "netflix.com");

        var overview = await _analytics.GetOverviewAsync(null, TimeGranularity.Year, search: TextQuery.Parse("netflix"));

        Assert.Equal(["2024", "2026"], overview.Pivot.Columns.Select(c => c.Label));
        Assert.Equal(-22m, overview.Pivot.GrandTotal);
        Assert.Equal(2, overview.EntryCount);
    }

    [Fact]
    public async Task An_opening_balance_stays_out_whatever_is_searched()
    {
        var investment = (await _categories.EnsureFixedCategoriesAsync())[0];
        await AddAsync("2026-01-10", 100m, EntryType.Expense, investment.Id, null, "Monthly index fund buy");
        await _entries.AddEntryAsync(new EntryDraft
        {
            Date = new DateOnly(2026, 1, 1),
            Amount = 50_000m,
            Type = EntryType.Expense,
            CategoryId = investment.Id,
            Description = "Index fund opening balance",
            IsOpeningBalance = true,
        });

        var overview = await _analytics.GetOverviewAsync(2026, TimeGranularity.Month, search: TextQuery.Parse("index fund"));

        Assert.Equal(1, overview.EntryCount);
        Assert.Equal(-100m, overview.Pivot.GrandTotal);
        Assert.Equal(100m, Assert.Single(overview.CategoryTotals).Expense);
    }

    // ---- the Ledger's filter -----------------------------------------------------------------

    [Fact]
    public async Task The_filter_holds_a_text_and_counts_it_as_one_part()
    {
        var (food, groceries, _) = await FoodAsync();
        await AddAsync("2026-01-05", 60m, EntryType.Expense, food.Id, groceries.Id, "Albert Heijn");
        await AddAsync("2026-01-06", 25m, EntryType.Expense, food.Id, groceries.Id, "Jumbo");
        await AddAsync("2026-01-07", 5m, EntryType.Expense, food.Id, null, "Café Albert");

        var entries = await _entries.GetEntriesAsync(new DateOnly(2026, 1, 1), new DateOnly(2026, 1, 31));
        var filter = new EntryFilter { Text = " albert " };

        Assert.False(filter.IsEmpty);
        Assert.Equal(1, filter.ActiveCount);
        Assert.Equal("albert", filter.Text);
        Assert.Equal(["Albert Heijn", "Café Albert"], filter.Apply(entries).Select(e => e.Description).Order());

        // Together with the other parts, all must match.
        var withAmount = filter with { MinAmount = 10m };
        Assert.Equal(2, withAmount.ActiveCount);
        Assert.Equal(["Albert Heijn"], withAmount.Apply(entries).Select(e => e.Description));

        // A subcategory's name is searched too, as Analytics searches it.
        Assert.Equal(2, new EntryFilter { Text = "groceries" }.Apply(entries).Count());

        // Spaces alone are no text.
        Assert.True(new EntryFilter { Text = "  " }.IsEmpty);
    }

    private async Task<(Category Food, Subcategory Groceries, Subcategory Lunch)> FoodAsync()
    {
        var food = await _categories.CreateCategoryAsync("Food");
        var groceries = await _categories.CreateSubcategoryAsync(food.Id, "Groceries");
        var lunch = await _categories.CreateSubcategoryAsync(food.Id, "Lunch");
        return (food, groceries, lunch);
    }

    private Task AddAsync(string date, decimal amount, EntryType type, int categoryId, int? subcategoryId = null, string? description = null) =>
        _entries.AddEntryAsync(new EntryDraft
        {
            Date = DateOnly.Parse(date),
            Amount = amount,
            Type = type,
            CategoryId = categoryId,
            SubcategoryId = subcategoryId,
            Description = description,
        });
}
