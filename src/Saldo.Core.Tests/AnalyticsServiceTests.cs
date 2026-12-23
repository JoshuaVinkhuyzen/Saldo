using Saldo.Core.Analytics;
using Saldo.Core.Dtos;
using Saldo.Core.Enums;
using Saldo.Core.Services;
using Saldo.Core.Tests.TestSupport;

namespace Saldo.Core.Tests;

public class AnalyticsServiceTests : IDisposable
{
    private readonly SqliteTestDatabase _db = new();
    private readonly AnalyticsService _sut;
    private readonly EntryService _entries;
    private readonly CategoryService _categories;

    public AnalyticsServiceTests()
    {
        _sut = _db.Analytics;
        _entries = _db.Entries;
        _categories = _db.Categories;
    }

    public void Dispose()
    {
        _db.Dispose();
        GC.SuppressFinalize(this);
    }

    private async Task AddAsync(string date, decimal amount, EntryType type, int categoryId, int? subcategoryId = null)
    {
        await _entries.AddEntryAsync(new EntryDraft
        {
            Date = DateOnly.Parse(date),
            Amount = amount,
            Type = type,
            CategoryId = categoryId,
            SubcategoryId = subcategoryId,
        });
    }

    [Fact]
    public async Task GetPivotAsync_with_no_entries_is_empty()
    {
        var pivot = await _sut.GetPivotAsync(2026, TimeGranularity.Month);

        Assert.Empty(pivot.Columns);
        Assert.Empty(pivot.Rows);
        Assert.Equal(0m, pivot.GrandTotal);
    }

    [Fact]
    public async Task GetPivotAsync_signs_income_positive_and_expense_negative()
    {
        var food = await _categories.CreateCategoryAsync("Food");
        await AddAsync("2026-01-10", 100m, EntryType.Expense, food.Id);
        await AddAsync("2026-01-20", 30m, EntryType.Income, food.Id);

        var pivot = await _sut.GetPivotAsync(2026, TimeGranularity.Month);

        var row = Assert.Single(pivot.Rows);
        Assert.Equal(-70m, row.Total);
        Assert.Equal(-70m, pivot.GrandTotal);
    }

    [Fact]
    public async Task GetPivotAsync_puts_each_month_in_its_own_column()
    {
        var food = await _categories.CreateCategoryAsync("Food");
        await AddAsync("2026-01-10", 10m, EntryType.Expense, food.Id);
        await AddAsync("2026-03-10", 25m, EntryType.Expense, food.Id);

        var pivot = await _sut.GetPivotAsync(2026, TimeGranularity.Month);

        Assert.Equal(["Jan", "Mar"], pivot.Columns.Select(c => c.Label));
        Assert.Equal([-10m, -25m], pivot.Rows[0].Values);
    }

    [Fact]
    public async Task GetPivotAsync_columns_carry_the_span_a_drill_down_needs()
    {
        var food = await _categories.CreateCategoryAsync("Food");
        await AddAsync("2026-05-10", 10m, EntryType.Expense, food.Id);

        var pivot = await _sut.GetPivotAsync(2026, TimeGranularity.Month);

        var column = Assert.Single(pivot.Columns);
        Assert.Equal(new DateOnly(2026, 5, 1), column.From);
        Assert.Equal(new DateOnly(2026, 5, 31), column.To);
    }

    [Fact]
    public async Task GetPivotAsync_breaks_a_category_into_its_subcategories()
    {
        var food = await _categories.CreateCategoryAsync("Food");
        var groceries = await _categories.CreateSubcategoryAsync(food.Id, "Groceries");
        var lunch = await _categories.CreateSubcategoryAsync(food.Id, "Lunch");

        await AddAsync("2026-01-05", 60m, EntryType.Expense, food.Id, groceries.Id);
        await AddAsync("2026-01-06", 15m, EntryType.Expense, food.Id, lunch.Id);

        var pivot = await _sut.GetPivotAsync(2026, TimeGranularity.Month);

        var row = Assert.Single(pivot.Rows);
        Assert.Equal(-75m, row.Total);
        Assert.Equal(["Groceries", "Lunch"], row.Children.Select(c => c.Name));
        Assert.Equal(-60m, row.Children[0].Total);
    }

    [Fact]
    public async Task GetPivotAsync_gives_entries_without_a_subcategory_their_own_line()
    {
        var food = await _categories.CreateCategoryAsync("Food");
        var groceries = await _categories.CreateSubcategoryAsync(food.Id, "Groceries");

        await AddAsync("2026-01-05", 60m, EntryType.Expense, food.Id, groceries.Id);
        await AddAsync("2026-01-06", 40m, EntryType.Expense, food.Id);

        var row = Assert.Single((await _sut.GetPivotAsync(2026, TimeGranularity.Month)).Rows);

        // The line for "no subcategory" carries no name: the screen words it in its own language.
        Assert.Equal(["Groceries", ""], row.Children.Select(c => c.Name));
        Assert.Null(row.Children[1].SubcategoryId);
        Assert.Equal(-40m, row.Children[1].Total);
        // The children must still add up to the parent, or the grid lies.
        Assert.Equal(row.Total, row.Children.Sum(c => c.Total));
    }

    [Fact]
    public async Task GetPivotAsync_adds_no_children_when_nothing_uses_a_subcategory()
    {
        var food = await _categories.CreateCategoryAsync("Food");
        await AddAsync("2026-01-05", 60m, EntryType.Expense, food.Id);

        var row = Assert.Single((await _sut.GetPivotAsync(2026, TimeGranularity.Month)).Rows);

        Assert.Empty(row.Children);
    }

    [Fact]
    public async Task GetPivotAsync_filters_to_the_requested_year()
    {
        var food = await _categories.CreateCategoryAsync("Food");
        await AddAsync("2025-06-01", 500m, EntryType.Expense, food.Id);
        await AddAsync("2026-06-01", 10m, EntryType.Expense, food.Id);

        var pivot = await _sut.GetPivotAsync(2026, TimeGranularity.Month);

        Assert.Equal(-10m, pivot.GrandTotal);
    }

    [Fact]
    public async Task GetPivotAsync_ignores_the_year_filter_when_the_columns_are_years()
    {
        var food = await _categories.CreateCategoryAsync("Food");
        await AddAsync("2025-06-01", 500m, EntryType.Expense, food.Id);
        await AddAsync("2026-06-01", 10m, EntryType.Expense, food.Id);

        var pivot = await _sut.GetPivotAsync(2026, TimeGranularity.Year);

        Assert.Equal(["2025", "2026"], pivot.Columns.Select(c => c.Label));
        Assert.Equal(-510m, pivot.GrandTotal);
    }

    [Fact]
    public async Task GetPivotAsync_labels_months_with_the_year_when_the_data_spans_years()
    {
        var food = await _categories.CreateCategoryAsync("Food");
        await AddAsync("2025-12-01", 5m, EntryType.Expense, food.Id);
        await AddAsync("2026-01-01", 5m, EntryType.Expense, food.Id);

        var pivot = await _sut.GetPivotAsync(null, TimeGranularity.Month);

        Assert.Equal(["Dec 2025", "Jan 2026"], pivot.Columns.Select(c => c.Label));
    }

    [Theory]
    [InlineData(TimeGranularity.Quarter, "Q2")]
    [InlineData(TimeGranularity.Month, "May")]
    public async Task GetPivotAsync_labels_a_single_year_without_repeating_it(TimeGranularity granularity, string expected)
    {
        var food = await _categories.CreateCategoryAsync("Food");
        await AddAsync("2026-05-10", 10m, EntryType.Expense, food.Id);

        var pivot = await _sut.GetPivotAsync(2026, granularity);

        Assert.Equal(expected, pivot.Columns[0].Label);
    }

    [Fact]
    public async Task GetPivotAsync_column_totals_match_the_rows_above_them()
    {
        var food = await _categories.CreateCategoryAsync("Food");
        var car = await _categories.CreateCategoryAsync("Car");
        await AddAsync("2026-01-10", 10m, EntryType.Expense, food.Id);
        await AddAsync("2026-01-11", 20m, EntryType.Expense, car.Id);
        await AddAsync("2026-02-10", 5m, EntryType.Income, food.Id);

        var pivot = await _sut.GetPivotAsync(2026, TimeGranularity.Month);

        Assert.Equal([-30m, 5m], pivot.ColumnTotals);
        Assert.Equal(-25m, pivot.GrandTotal);
        Assert.Equal(pivot.GrandTotal, pivot.Rows.Sum(r => r.Total));
    }

    [Fact]
    public async Task A_week_cut_by_the_new_year_spans_only_what_it_counted()
    {
        var food = await _categories.CreateCategoryAsync("Food");

        // ISO week 1 of 2026 runs from Monday 29 December 2025 to Sunday 4 January 2026.
        await AddAsync("2025-12-30", 500m, EntryType.Expense, food.Id);
        await AddAsync("2026-01-02", 10m, EntryType.Expense, food.Id);
        await AddAsync("2026-01-07", 20m, EntryType.Expense, food.Id);

        var pivot = await _sut.GetPivotAsync(2026, TimeGranularity.Week);

        // The cell counts 1-4 January, so that is what a double-click on it must show: the span
        // used to say 29 December, and the drill-down then listed the 500 the cell left out.
        Assert.Equal(["W01", "W02"], pivot.Columns.Select(c => c.Label));
        Assert.Equal([-10m, -20m], pivot.ColumnTotals);
        Assert.Equal((new DateOnly(2026, 1, 1), new DateOnly(2026, 1, 4)), (pivot.Columns[0].From, pivot.Columns[0].To));
        Assert.Equal((new DateOnly(2026, 1, 5), new DateOnly(2026, 1, 11)), (pivot.Columns[1].From, pivot.Columns[1].To));
    }

    [Fact]
    public async Task The_last_days_of_a_year_keep_the_short_labels_and_name_the_odd_week_out()
    {
        var food = await _categories.CreateCategoryAsync("Food");
        await AddAsync("2025-03-05", 10m, EntryType.Expense, food.Id);

        // 29-31 December 2025 already belong to ISO week 1 of 2026.
        await AddAsync("2025-12-30", 500m, EntryType.Expense, food.Id);

        var pivot = await _sut.GetPivotAsync(2025, TimeGranularity.Week);

        // One trailing column used to flip every label to the "2025 W10" form.
        Assert.Equal(["W10", "2026 W01"], pivot.Columns.Select(c => c.Label));
        Assert.Equal((new DateOnly(2025, 12, 29), new DateOnly(2025, 12, 31)), (pivot.Columns[1].From, pivot.Columns[1].To));
        Assert.Equal(-510m, pivot.GrandTotal);
    }

    [Fact]
    public async Task GetOverviewAsync_gives_the_years_the_pivot_and_the_totals_in_one_go()
    {
        var food = await _categories.CreateCategoryAsync("Food");
        var work = await _categories.CreateCategoryAsync("Work");
        await AddAsync("2025-06-01", 500m, EntryType.Expense, food.Id);
        await AddAsync("2026-01-10", 40m, EntryType.Expense, food.Id);
        await AddAsync("2026-02-01", 1000m, EntryType.Income, work.Id);

        var year = await _sut.GetOverviewAsync(2026, TimeGranularity.Month);
        var all = await _sut.GetOverviewAsync(null, TimeGranularity.Year);

        Assert.Equal([2026, 2025], year.Years);
        Assert.Equal(["Jan", "Feb"], year.Pivot.Columns.Select(c => c.Label));
        Assert.Equal(960m, year.Pivot.GrandTotal);
        Assert.Equal(40m, year.CategoryTotals.Single(t => t.CategoryId == food.Id).Expense);

        Assert.Equal(["2025", "2026"], all.Pivot.Columns.Select(c => c.Label));
        Assert.Equal(540m, all.CategoryTotals.Single(t => t.CategoryId == food.Id).Expense);

        // The same figures as the separate calls give.
        Assert.Equal((await _sut.GetPivotAsync(2026, TimeGranularity.Month)).ColumnTotals, year.Pivot.ColumnTotals);
        Assert.Equal(await _sut.GetCategoryTotalsAsync(2026), year.CategoryTotals);
    }

    [Fact]
    public async Task An_opening_balance_is_not_cash_flow()
    {
        var food = await _categories.CreateCategoryAsync("Food");
        var investment = (await _categories.EnsureFixedCategoriesAsync())[0];
        await AddAsync("2026-01-10", 100m, EntryType.Expense, food.Id);
        await _entries.AddEntryAsync(new EntryDraft
        {
            Date = new DateOnly(2019, 1, 1),
            Amount = 50_000m,
            Type = EntryType.Expense,
            CategoryId = investment.Id,
            IsOpeningBalance = true,
        });

        // Booking what was already invested used to appear as 50.000 spent that month, in every figure.
        Assert.Equal(-100m, (await _sut.GetPivotAsync(null, TimeGranularity.Year)).GrandTotal);
        Assert.Equal([2026], await _sut.GetYearsWithDataAsync());
        Assert.Equal(-100m, (await _sut.GetCumulativeAsync()).Closing);
        Assert.DoesNotContain(await _sut.GetCategoryTotalsAsync(null), t => t.CategoryId == investment.Id);
    }

    [Fact]
    public async Task GetCategoryTotalsAsync_keeps_income_and_expense_apart()
    {
        var food = await _categories.CreateCategoryAsync("Food");
        var work = await _categories.CreateCategoryAsync("Work");
        await AddAsync("2026-01-10", 40m, EntryType.Expense, food.Id);
        await AddAsync("2026-01-12", 15m, EntryType.Income, food.Id);
        await AddAsync("2026-02-01", 1000m, EntryType.Income, work.Id);
        await AddAsync("2025-02-01", 999m, EntryType.Expense, work.Id);

        var totals = await _sut.GetCategoryTotalsAsync(2026);

        var foodTotal = Assert.Single(totals, t => t.CategoryId == food.Id);
        Assert.Equal(15m, foodTotal.Income);
        Assert.Equal(40m, foodTotal.Expense);
        var workTotal = Assert.Single(totals, t => t.CategoryId == work.Id);
        Assert.Equal(1000m, workTotal.Income);
        Assert.Equal(0m, workTotal.Expense);

        Assert.Equal(2054m, (await _sut.GetCategoryTotalsAsync(null)).Sum(t => t.Income + t.Expense));
    }

    [Fact]
    public async Task GetCumulativeAsync_runs_the_total_forward()
    {
        var food = await _categories.CreateCategoryAsync("Food");
        await AddAsync("2026-01-01", 100m, EntryType.Income, food.Id);
        await AddAsync("2026-01-02", 30m, EntryType.Expense, food.Id);
        await AddAsync("2026-01-03", 20m, EntryType.Expense, food.Id);

        var series = await _sut.GetCumulativeAsync();

        Assert.Equal(0m, series.Opening);
        Assert.Equal([100m, 70m, 50m], series.Points.Select(p => p.Running));
    }

    [Fact]
    public async Task GetCumulativeAsync_collapses_a_day_to_its_closing_total()
    {
        var food = await _categories.CreateCategoryAsync("Food");
        await AddAsync("2026-01-01", 100m, EntryType.Income, food.Id);
        await AddAsync("2026-01-01", 40m, EntryType.Expense, food.Id);

        var series = await _sut.GetCumulativeAsync();

        var point = Assert.Single(series.Points);
        Assert.Equal(60m, point.Running);
    }

    [Fact]
    public async Task GetCumulativeAsync_carries_history_into_a_cropped_window()
    {
        var food = await _categories.CreateCategoryAsync("Food");
        await AddAsync("2026-01-01", 1000m, EntryType.Income, food.Id);
        await AddAsync("2026-02-01", 100m, EntryType.Expense, food.Id);
        await AddAsync("2026-02-02", 50m, EntryType.Expense, food.Id);

        var series = await _sut.GetCumulativeAsync(new DateOnly(2026, 2, 1), new DateOnly(2026, 2, 28));

        // The window starts at the balance carried in, not at zero.
        Assert.Equal(1000m, series.Opening);
        Assert.Equal([900m, 850m], series.Points.Select(p => p.Running));
    }

    [Fact]
    public async Task GetCumulativeAsync_stops_at_the_end_of_the_window()
    {
        var food = await _categories.CreateCategoryAsync("Food");
        await AddAsync("2026-01-01", 10m, EntryType.Expense, food.Id);
        await AddAsync("2026-06-01", 999m, EntryType.Expense, food.Id);

        var series = await _sut.GetCumulativeAsync(null, new DateOnly(2026, 3, 1));

        Assert.Equal([-10m], series.Points.Select(p => p.Running));
    }

    [Fact]
    public async Task Cropping_the_whole_series_gives_what_asking_for_the_window_gives()
    {
        var food = await _categories.CreateCategoryAsync("Food");
        await AddAsync("2026-01-01", 1000m, EntryType.Income, food.Id);
        await AddAsync("2026-02-01", 100m, EntryType.Expense, food.Id);
        await AddAsync("2026-02-02", 50m, EntryType.Expense, food.Id);
        await AddAsync("2026-04-01", 5m, EntryType.Expense, food.Id);
        var (from, to) = (new DateOnly(2026, 2, 1), new DateOnly(2026, 2, 28));

        var whole = await _sut.GetCumulativeAsync();
        var cropped = whole.Crop(from, to);
        var asked = await _sut.GetCumulativeAsync(from, to);

        Assert.Equal(asked.Opening, cropped.Opening);
        Assert.Equal(asked.Points, cropped.Points);
        Assert.Equal(850m, cropped.Closing);

        // A window with nothing in it still knows the balance it sits at.
        var quiet = whole.Crop(new DateOnly(2026, 3, 1), new DateOnly(2026, 3, 31));
        Assert.Empty(quiet.Points);
        Assert.Equal(850m, quiet.Closing);
    }

    [Fact]
    public async Task GetCumulativeAsync_with_no_entries_is_empty()
    {
        var series = await _sut.GetCumulativeAsync();

        Assert.Empty(series.Points);
        Assert.Equal(0m, series.Opening);
    }

    [Fact]
    public async Task GetYearsWithDataAsync_lists_each_year_once_newest_first()
    {
        var food = await _categories.CreateCategoryAsync("Food");
        await AddAsync("2024-01-01", 1m, EntryType.Expense, food.Id);
        await AddAsync("2026-01-01", 1m, EntryType.Expense, food.Id);
        await AddAsync("2026-07-01", 1m, EntryType.Expense, food.Id);

        Assert.Equal([2026, 2024], await _sut.GetYearsWithDataAsync());
    }

    [Fact]
    public async Task Deleted_entries_stay_out_of_every_figure()
    {
        var food = await _categories.CreateCategoryAsync("Food");
        await AddAsync("2026-01-10", 10m, EntryType.Expense, food.Id);
        var doomed = await _entries.AddEntryAsync(new EntryDraft
        {
            Date = new DateOnly(2026, 1, 11),
            Amount = 500m,
            Type = EntryType.Expense,
            CategoryId = food.Id,
        });
        await _entries.DeleteEntryAsync(doomed.Id);

        Assert.Equal(-10m, (await _sut.GetPivotAsync(2026, TimeGranularity.Month)).GrandTotal);
        Assert.Equal(-10m, (await _sut.GetCategoryTotalsAsync(null)).Sum(t => t.Income - t.Expense));
        Assert.Equal(-10m, (await _sut.GetCumulativeAsync()).Points.Last().Running);
    }
}
