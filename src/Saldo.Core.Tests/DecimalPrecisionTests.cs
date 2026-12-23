using Saldo.Core.Dtos;
using Saldo.Core.Enums;
using Saldo.Core.Tests.TestSupport;

namespace Saldo.Core.Tests;

/// <summary>
/// Guards against SQLite/EF Core provider regressions in decimal storage: binary floating point
/// can't exactly represent most decimal fractions, so money must round-trip exactly through TEXT.
/// </summary>
public class DecimalPrecisionTests : IDisposable
{
    private static readonly DateOnly Date = SqliteTestDatabase.DefaultToday;

    private readonly SqliteTestDatabase _db = new();

    public void Dispose()
    {
        _db.Dispose();
        GC.SuppressFinalize(this);
    }

    [Theory]
    [InlineData(19.99)]
    [InlineData(0.1)]
    [InlineData(0.2)]
    [InlineData(1234567.89)]
    [InlineData(0.01)]
    public async Task Amount_RoundTripsExactly(decimal amount)
    {
        var category = await _db.Categories.CreateCategoryAsync("Test");

        var entry = await _db.Entries.AddEntryAsync(new EntryDraft
        {
            Date = Date,
            Amount = amount,
            Type = EntryType.Expense,
            CategoryId = category.Id,
        });

        var reloaded = (await _db.Entries.GetEntriesAsync(DateOnly.MinValue, DateOnly.MaxValue))
            .Single(e => e.Id == entry.Id);

        Assert.Equal(amount, reloaded.Amount);
    }

    [Fact]
    public async Task SumOfFractionalAmounts_MatchesExpectedTotalExactly()
    {
        var category = await _db.Categories.CreateCategoryAsync("Test");

        // 0.1 + 0.2 famously != 0.3 in binary floating point; decimal must get this exactly right.
        await _db.Entries.AddEntryAsync(new EntryDraft { Date = Date, Amount = 0.1m, Type = EntryType.Expense, CategoryId = category.Id });
        await _db.Entries.AddEntryAsync(new EntryDraft { Date = Date, Amount = 0.2m, Type = EntryType.Expense, CategoryId = category.Id });

        var summary = LedgerSummary.Of(await _db.Entries.GetEntriesAsync(Date, Date));

        Assert.Equal(0.3m, summary.TotalExpense);
    }

    [Fact]
    public async Task TheLargestAmount_AddsUpManyTimesOver_WithoutOverflowing()
    {
        var category = await _db.Categories.CreateCategoryAsync("Test");
        for (var i = 0; i < 3; i++)
        {
            await _db.Entries.AddEntryAsync(new EntryDraft { Date = Date, Amount = Money.Largest, Type = EntryType.Expense, CategoryId = category.Id });
        }

        var summary = LedgerSummary.Of(await _db.Entries.GetEntriesAsync(Date, Date));
        var series = await _db.Analytics.GetCumulativeAsync();

        Assert.Equal(Money.Largest * 3, summary.TotalExpense);
        Assert.Equal(-Money.Largest * 3, series.Closing);
    }
}
