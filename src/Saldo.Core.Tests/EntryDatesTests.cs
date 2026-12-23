using Microsoft.EntityFrameworkCore;
using Saldo.Core.Dtos;
using Saldo.Core.Entities;
using Saldo.Core.Enums;
using Saldo.Core.Tests.TestSupport;

namespace Saldo.Core.Tests;

/// <summary>
/// Several entries moved to another date at once: only the date changes, all of them or
/// none, each stamped so sync carries it, and what they had before comes back for Undo.
/// </summary>
public class EntryDatesTests : IDisposable
{
    private static readonly DateOnly Today = SqliteTestDatabase.DefaultToday;

    private readonly SqliteTestDatabase _db = new();

    public void Dispose()
    {
        _db.Dispose();
        GC.SuppressFinalize(this);
    }

    private async Task<Entry> EntryAsync(int categoryId, DateOnly date, decimal amount = 10m, string? description = null) =>
        await _db.Entries.AddEntryAsync(new EntryDraft
        {
            Date = date,
            Amount = amount,
            Type = EntryType.Expense,
            CategoryId = categoryId,
            Description = description,
        });

    private async Task<Entry> StoredAsync(int id)
    {
        await using var context = await _db.ContextFactory.CreateDbContextAsync();
        return await context.Entries.IgnoreQueryFilters().AsNoTracking().SingleAsync(e => e.Id == id);
    }

    [Fact]
    public async Task SetDates_MovesOnlyTheDate_AndStampsEachEntry()
    {
        var food = await _db.Categories.CreateCategoryAsync("Food");
        var wrong = Today.AddDays(-1);
        var a = await EntryAsync(food.Id, wrong, 12.50m, "Lunch");
        var b = await EntryAsync(food.Id, wrong, 3m);
        var untouched = await EntryAsync(food.Id, wrong, 7m);
        var before = await StoredAsync(a.Id);
        _db.Clock.UtcNow = before.ModifiedUtc.AddMinutes(5);

        var previous = await _db.Entries.SetDatesAsync(new Dictionary<int, DateOnly> { [a.Id] = Today.AddDays(-3), [b.Id] = Today.AddDays(-3) });

        Assert.Equal(new Dictionary<int, DateOnly> { [a.Id] = wrong, [b.Id] = wrong }, previous);
        var moved = await StoredAsync(a.Id);
        Assert.Equal(Today.AddDays(-3), moved.Date);
        Assert.Equal(_db.Clock.UtcNow, moved.ModifiedUtc);
        Assert.Equal(before.Uid, moved.Uid);
        Assert.Equal(before.CreatedUtc, moved.CreatedUtc);
        Assert.Equal(12.50m, moved.Amount);
        Assert.Equal("Lunch", moved.Description);
        Assert.Equal(food.Id, moved.CategoryId);
        Assert.Equal(Today.AddDays(-3), (await StoredAsync(b.Id)).Date);
        Assert.Equal(wrong, (await StoredAsync(untouched.Id)).Date);
    }

    [Fact]
    public async Task SetDates_WithThePreviousDates_PutsThemBack()
    {
        var food = await _db.Categories.CreateCategoryAsync("Food");
        var a = await EntryAsync(food.Id, Today.AddDays(-1));
        var b = await EntryAsync(food.Id, Today.AddDays(-2));

        var previous = await _db.Entries.SetDatesAsync(new Dictionary<int, DateOnly> { [a.Id] = Today.AddDays(-10), [b.Id] = Today.AddDays(-10) });
        await _db.Entries.SetDatesAsync(previous);

        Assert.Equal(Today.AddDays(-1), (await StoredAsync(a.Id)).Date);
        Assert.Equal(Today.AddDays(-2), (await StoredAsync(b.Id)).Date);
    }

    [Fact]
    public async Task SetDates_LeavesAnEntryAlreadyOnTheDate_OutOfTheUndo()
    {
        var food = await _db.Categories.CreateCategoryAsync("Food");
        var a = await EntryAsync(food.Id, Today);
        var stamp = (await StoredAsync(a.Id)).ModifiedUtc;
        _db.Clock.UtcNow = stamp.AddMinutes(5);

        var previous = await _db.Entries.SetDatesAsync(new Dictionary<int, DateOnly> { [a.Id] = Today });

        Assert.Empty(previous);
        Assert.Equal(stamp, (await StoredAsync(a.Id)).ModifiedUtc);
    }

    [Fact]
    public async Task SetDates_ADateOutOfRange_ChangesNothing()
    {
        var food = await _db.Categories.CreateCategoryAsync("Food");
        var a = await EntryAsync(food.Id, Today);

        await Assert.ThrowsAsync<UserErrorException>(() =>
            _db.Entries.SetDatesAsync(new Dictionary<int, DateOnly> { [a.Id] = new DateOnly(1899, 12, 31) }));

        Assert.Equal(Today, (await StoredAsync(a.Id)).Date);
    }

    [Fact]
    public async Task SetDates_AnEntryNoLongerThere_ChangesNoneOfThem()
    {
        var food = await _db.Categories.CreateCategoryAsync("Food");
        var a = await EntryAsync(food.Id, Today);
        var gone = await EntryAsync(food.Id, Today);
        await _db.Entries.DeleteEntryAsync(gone.Id);

        await Assert.ThrowsAsync<UserErrorException>(() =>
            _db.Entries.SetDatesAsync(new Dictionary<int, DateOnly> { [a.Id] = Today.AddDays(-5), [gone.Id] = Today.AddDays(-5) }));

        Assert.Equal(Today, (await StoredAsync(a.Id)).Date);
        Assert.Equal(Today, (await StoredAsync(gone.Id)).Date);
    }

    [Fact]
    public async Task SetDates_KeepsAnArchivedCategory()
    {
        var old = await _db.Categories.CreateCategoryAsync("Old");
        var a = await EntryAsync(old.Id, Today);
        await _db.Categories.ArchiveCategoryAsync(old.Id);

        await _db.Entries.SetDatesAsync(new Dictionary<int, DateOnly> { [a.Id] = Today.AddDays(-1) });

        var moved = await StoredAsync(a.Id);
        Assert.Equal(Today.AddDays(-1), moved.Date);
        Assert.Equal(old.Id, moved.CategoryId);
    }
}
