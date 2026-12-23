using Saldo.Core.Data;
using Saldo.Core.Dtos;
using Saldo.Core.Entities;
using Saldo.Core.Enums;
using Microsoft.EntityFrameworkCore;

namespace Saldo.Core.Services;

public class EntryService(IDbContextFactory<SaldoDbContext> dbContextFactory, IDateTimeProvider clock) : IEntryService
{
    /// <summary>Dates outside these years are slips of the keyboard, and some of them break week arithmetic.</summary>
    public const int EarliestYear = 1900;

    public const int LatestYear = 2200;

    public async Task<Entry> AddEntryAsync(EntryDraft draft, CancellationToken ct = default)
    {
        await Background.Hop();
        await using var context = await dbContextFactory.CreateDbContextAsync(ct);

        var now = clock.UtcNow;
        var entry = new Entry { CreatedUtc = now, ModifiedUtc = now };
        await ApplyAsync(context, entry, draft, isNew: true, ct);
        context.Entries.Add(entry);
        await context.SaveChangesAsync(ct);
        return entry;
    }

    public async Task UpdateEntryAsync(int entryId, EntryDraft draft, CancellationToken ct = default)
    {
        await Background.Hop();
        await using var context = await dbContextFactory.CreateDbContextAsync(ct);
        var entry = await context.Entries.FirstOrDefaultAsync(e => e.Id == entryId, ct)
            ?? throw new UserErrorException("That entry no longer exists.");

        await ApplyAsync(context, entry, draft, isNew: false, ct);
        entry.ModifiedUtc = clock.UtcNow;
        await context.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyDictionary<int, DateOnly>> SetDatesAsync(IReadOnlyDictionary<int, DateOnly> dates, CancellationToken ct = default)
    {
        await Background.Hop();
        if (dates.Values.Any(d => d.Year is < EarliestYear or > LatestYear))
        {
            throw new UserErrorException("Choose a date between {0} and {1}.", EarliestYear, LatestYear);
        }

        await using var context = await dbContextFactory.CreateDbContextAsync(ct);
        var ids = dates.Keys.ToList();
        var entries = await context.Entries.Where(e => ids.Contains(e.Id)).ToListAsync(ct);
        if (entries.Count != ids.Count)
        {
            throw new UserErrorException("That entry no longer exists.");
        }

        // Only the date: everything else the entry is (its category, even an archived one) stays.
        var now = clock.UtcNow;
        var before = new Dictionary<int, DateOnly>();
        foreach (var entry in entries)
        {
            var date = dates[entry.Id];
            if (entry.Date == date)
            {
                continue;
            }

            before[entry.Id] = entry.Date;
            entry.Date = date;
            entry.ModifiedUtc = now;
        }

        // One SaveChanges is one transaction: every entry moves, or none does.
        await context.SaveChangesAsync(ct);
        return before;
    }

    /// <summary>
    /// Checks the draft and copies it onto the entry. Everything a draft could get wrong is
    /// caught here rather than trusted to the screen that built it.
    /// </summary>
    private static async Task ApplyAsync(SaldoDbContext context, Entry entry, EntryDraft draft, bool isNew, CancellationToken ct)
    {
        var amount = Money.Checked(draft.Amount);

        if (draft.Date.Year is < EarliestYear or > LatestYear)
        {
            throw new UserErrorException("Choose a date between {0} and {1}.", EarliestYear, LatestYear);
        }

        var category = await context.Categories.FirstOrDefaultAsync(c => c.Id == draft.CategoryId, ct)
            ?? throw new UserErrorException("Choose a category.");

        // An archived category takes no new entries, but an entry that already has it may keep it.
        if (category.IsArchived && (isNew || entry.CategoryId != category.Id))
        {
            throw new UserErrorException("“{0}” is archived. Choose another category, or restore it in Settings.", category.Name);
        }

        // A payment on Debt is a payment on one debt: without it, Saldo cannot take it off what is owed.
        if (category.PortfolioCategory == PortfolioCategory.Debt && draft.SubcategoryId is null)
        {
            throw new UserErrorException("Choose which debt this is for. Saldo takes a payment off the debt it is made on.");
        }

        if (draft.SubcategoryId is { } subcategoryId)
        {
            var subcategory = await context.Subcategories.FirstOrDefaultAsync(s => s.Id == subcategoryId, ct);
            if (subcategory is null || subcategory.CategoryId != category.Id)
            {
                throw new UserErrorException("That subcategory does not belong to the chosen category.");
            }

            if (subcategory.IsArchived && (isNew || entry.SubcategoryId != subcategory.Id))
            {
                throw new UserErrorException("“{0}” is archived. Choose another subcategory, or restore it in Settings.", subcategory.Name);
            }
        }

        var description = string.IsNullOrWhiteSpace(draft.Description) ? null : draft.Description.Trim();
        if (description is { Length: > Entry.MaxDescriptionLength })
        {
            throw new UserErrorException("Keep the description to {0} characters or fewer.", Entry.MaxDescriptionLength);
        }

        // An opening balance is money already in a portfolio: only there, and always "paid in". A
        // debt has none: it starts with a balance update saying what was owed.
        var isOpeningBalance = draft.IsOpeningBalance && category.PortfolioCategory.IsPortfolio();
        var type = isOpeningBalance ? EntryType.Expense : draft.Type;

        entry.Date = draft.Date;
        entry.Amount = amount;
        entry.SetOriginal(draft.OriginalAmount, draft.OriginalCurrency);
        entry.Type = type;
        entry.CategoryId = category.Id;
        entry.SubcategoryId = draft.SubcategoryId;
        entry.Description = description;
        entry.IsOpeningBalance = isOpeningBalance;
        entry.IsOneTimeBigExpense = draft.IsOneTimeBigExpense && type == EntryType.Expense && !isOpeningBalance;
    }

    public async Task DeleteEntryAsync(int entryId, CancellationToken ct = default)
    {
        await Background.Hop();
        await using var context = await dbContextFactory.CreateDbContextAsync(ct);
        var entry = await context.Entries.FirstOrDefaultAsync(e => e.Id == entryId, ct);
        if (entry is null)
        {
            // Already gone: deleting twice is not an error.
            return;
        }

        var now = clock.UtcNow;
        entry.IsDeleted = true;
        entry.DeletedUtc = now;
        entry.ModifiedUtc = now;
        await context.SaveChangesAsync(ct);
    }

    public async Task RestoreEntryAsync(int entryId, CancellationToken ct = default)
    {
        await Background.Hop();
        await using var context = await dbContextFactory.CreateDbContextAsync(ct);
        var entry = await context.Entries.IgnoreQueryFilters().FirstOrDefaultAsync(e => e.Id == entryId, ct)
            ?? throw new UserErrorException("That entry can no longer be brought back.");

        if (!entry.IsDeleted)
        {
            return;
        }

        entry.IsDeleted = false;
        entry.DeletedUtc = null;
        entry.ModifiedUtc = clock.UtcNow;
        await context.SaveChangesAsync(ct);
    }

    public async Task<int> PurgeDeletedAsync(TimeSpan olderThan, CancellationToken ct = default)
    {
        await Background.Hop();
        await using var context = await dbContextFactory.CreateDbContextAsync(ct);
        var cutoff = clock.UtcNow - olderThan;
        var stale = await context.Entries.IgnoreQueryFilters()
            .Where(e => e.IsDeleted && (e.DeletedUtc == null || e.DeletedUtc < cutoff))
            .ToListAsync(ct);

        if (stale.Count == 0)
        {
            return 0;
        }

        // Removed through the context, so each leaves a DeletedRecord behind.
        context.Entries.RemoveRange(stale);
        await context.SaveChangesAsync(ct);
        return stale.Count;
    }

    public async Task<int> TidyStoredAmountsAsync(CancellationToken ct = default)
    {
        await Background.Hop();
        await using var context = await dbContextFactory.CreateDbContextAsync(ct);
        var now = clock.UtcNow;
        var changed = 0;

        // Amounts are text in the database, so "not whole cents" cannot be asked of it: every
        // amount is read once, and only the few that are off are written back.
        var entries = await context.Entries.IgnoreQueryFilters().AsNoTracking()
            .Select(e => new { e.Id, e.Amount })
            .ToListAsync(ct);
        foreach (var row in entries)
        {
            var tidy = Tidy(row.Amount);
            if (tidy != row.Amount)
            {
                await context.Entries.IgnoreQueryFilters()
                    .Where(e => e.Id == row.Id)
                    .ExecuteUpdateAsync(set => set.SetProperty(e => e.Amount, tidy).SetProperty(e => e.ModifiedUtc, now), ct);
                changed++;
            }
        }

        var valuations = await context.PortfolioValuations.AsNoTracking()
            .Select(v => new { v.Id, v.Value })
            .ToListAsync(ct);
        foreach (var row in valuations)
        {
            var tidy = Tidy(row.Value);
            if (tidy != row.Value)
            {
                await context.PortfolioValuations
                    .Where(v => v.Id == row.Id)
                    .ExecuteUpdateAsync(set => set.SetProperty(v => v.Value, tidy).SetProperty(v => v.ModifiedUtc, now), ct);
                changed++;
            }
        }

        return changed;

        static decimal Tidy(decimal amount) => Math.Min(Money.Round(Math.Abs(amount)), Money.Largest);
    }

    public async Task<List<Entry>> GetEntriesAsync(
        DateOnly from,
        DateOnly to,
        IReadOnlyCollection<int>? categoryIds = null,
        EntryType? type = null,
        IReadOnlyCollection<int>? subcategoryIds = null,
        CancellationToken ct = default)
    {
        await Background.Hop();
        await using var context = await dbContextFactory.CreateDbContextAsync(ct);

        // Read-only, so untracked — but with identity resolution, so every entry of a category
        // shares one Category object and grouping by it still works.
        var query = context.Entries
            .AsNoTrackingWithIdentityResolution()
            .Include(e => e.Category)
            .Include(e => e.Subcategory)
            .Where(e => e.Date >= from && e.Date <= to);

        if (categoryIds is { Count: > 0 })
        {
            query = query.Where(e => categoryIds.Contains(e.CategoryId));
        }

        if (subcategoryIds is { Count: > 0 })
        {
            query = query.Where(e => e.SubcategoryId != null && subcategoryIds.Contains(e.SubcategoryId.Value));
        }

        if (type is not null)
        {
            query = query.Where(e => e.Type == type);
        }

        return await query
            .OrderByDescending(e => e.Date)
            .ThenByDescending(e => e.Id)
            .ToListAsync(ct);
    }

    public async Task<(DateOnly First, DateOnly Last)?> GetDateBoundsAsync(CancellationToken ct = default)
    {
        await Background.Hop();
        await using var context = await dbContextFactory.CreateDbContextAsync(ct);

        // One query; dates are stored as ISO text, which sorts as dates do.
        var bounds = await context.Entries
            .GroupBy(_ => 1)
            .Select(g => new { First = g.Min(e => e.Date), Last = g.Max(e => e.Date) })
            .FirstOrDefaultAsync(ct);

        return bounds is null ? null : (bounds.First, bounds.Last);
    }
}
