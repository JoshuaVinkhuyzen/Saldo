using Saldo.Core.Dtos;
using Saldo.Core.Entities;
using Saldo.Core.Enums;

namespace Saldo.Core.Services;

public interface IEntryService
{
    /// <summary>
    /// Adds an entry. Throws <see cref="UserErrorException"/> when the draft cannot be saved: an
    /// amount of zero or too large, a date out of range, a category that is missing or archived,
    /// a subcategory that belongs elsewhere, a description that is too long.
    /// </summary>
    Task<Entry> AddEntryAsync(EntryDraft draft, CancellationToken ct = default);

    /// <summary>
    /// Changes an entry, under the same rules as <see cref="AddEntryAsync"/> — except that an
    /// archived category or subcategory the entry already has may stay.
    /// </summary>
    Task UpdateEntryAsync(int entryId, EntryDraft draft, CancellationToken ct = default);

    /// <summary>
    /// Gives several entries new dates in one go, in one transaction: all of them change, or
    /// none (a date out of range, an entry no longer there). Only the date changes; each entry
    /// moved gets a new change time, so sync carries it. Returns the date each moved entry had
    /// before, for Undo: passing that back puts them where they were. An entry already on its
    /// new date is left alone and not in the result.
    /// </summary>
    Task<IReadOnlyDictionary<int, DateOnly>> SetDatesAsync(IReadOnlyDictionary<int, DateOnly> dates, CancellationToken ct = default);

    /// <summary>Soft-deletes the entry (sets IsDeleted/DeletedUtc); the row is retained, so it can be restored.</summary>
    Task DeleteEntryAsync(int entryId, CancellationToken ct = default);

    /// <summary>Undoes <see cref="DeleteEntryAsync"/>: the soft-deleted entry is visible again.</summary>
    Task RestoreEntryAsync(int entryId, CancellationToken ct = default);

    /// <summary>
    /// Removes for good the entries deleted more than <paramref name="olderThan"/> ago. A deleted
    /// entry is only kept so the delete can be undone; after that it would sit in the database
    /// and in every backup for ever. Returns how many were removed.
    /// </summary>
    Task<int> PurgeDeletedAsync(TimeSpan olderThan, CancellationToken ct = default);

    /// <summary>
    /// Brings amounts stored by version 0.1 in line with what every amount obeys since: whole
    /// cents, and no more than <see cref="Money.Largest"/>. 0.1 kept whatever was typed — "1,239"
    /// stayed 1.239, so totals drifted from the rows shown, and a number too large to add up
    /// stopped three pages from opening at all. Entries (deleted ones too) and valuations both.
    /// Returns how many were changed; needed once per database.
    /// </summary>
    Task<int> TidyStoredAmountsAsync(CancellationToken ct = default);

    /// <summary>Entries in a date range, newest first, each with its category and subcategory. Opening balances included.</summary>
    Task<List<Entry>> GetEntriesAsync(
        DateOnly from,
        DateOnly to,
        IReadOnlyCollection<int>? categoryIds = null,
        EntryType? type = null,
        IReadOnlyCollection<int>? subcategoryIds = null,
        CancellationToken ct = default);

    /// <summary>
    /// The dates of the earliest and latest entries, or null when there are none. This is what
    /// "Lifetime" actually spans, rather than the open-ended range used to query it.
    /// </summary>
    Task<(DateOnly First, DateOnly Last)?> GetDateBoundsAsync(CancellationToken ct = default);
}
