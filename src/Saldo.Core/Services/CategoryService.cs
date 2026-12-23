using System.Globalization;
using Saldo.Core.Appearance;
using Saldo.Core.Data;
using Saldo.Core.Dtos;
using Saldo.Core.Entities;
using Saldo.Core.Enums;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Saldo.Core.Services;

public class CategoryService(IDbContextFactory<SaldoDbContext> dbContextFactory, IDateTimeProvider clock) : ICategoryService
{
    private const int SqliteConstraintUnique = 2067;

    private const string FixedCategoryMessage =
        "Investment, Pension and Debt are built in and can't be archived or deleted. Add subcategories to them instead.";

    /// <summary>
    /// How names are ordered and compared: alphabetically without regard to case, the same on
    /// every machine. Not the thread's culture — that follows the date format here, so sorting by
    /// it would change the order of the categories when the date format did.
    /// </summary>
    public static StringComparer NameOrder { get; } = StringComparer.Create(CultureInfo.InvariantCulture, ignoreCase: true);

    /// <summary>The roles that have a built-in category, with the English name and the identity each is created under.</summary>
    private static readonly (PortfolioCategory Role, string Name, Guid Uid)[] FixedCategories =
    [
        (PortfolioCategory.Investment, "Investment", Category.InvestmentUid),
        (PortfolioCategory.Pension, "Pension", Category.PensionUid),
        (PortfolioCategory.Debt, "Debt", Category.DebtUid),
    ];

    public async Task<IReadOnlyList<Category>> EnsureFixedCategoriesAsync(
        string? investmentName = null,
        string? pensionName = null,
        string? debtName = null,
        CancellationToken ct = default)
    {
        await Background.Hop();
        await using var context = await dbContextFactory.CreateDbContextAsync(ct);
        var all = await context.Categories.ToListAsync(ct);
        var result = new List<Category>();

        foreach (var (role, englishName, uid) in FixedCategories)
        {
            var wanted = role switch
            {
                PortfolioCategory.Investment => investmentName,
                PortfolioCategory.Pension => pensionName,
                _ => debtName,
            };
            var name = string.IsNullOrWhiteSpace(wanted) ? englishName : wanted.Trim();

            // The role is what identifies it. Several can only exist in a database from before
            // roles were fixed; the oldest is then the built-in one and the others are left alone.
            var category = all.Where(c => c.PortfolioCategory == role).OrderBy(c => c.Id).FirstOrDefault();

            // Missing: adopt a same-named ordinary category so its history comes along, rather than
            // tripping over the unique name. This one-time name match only seeds the role; nothing
            // reads the name afterwards.
            category ??= all.FirstOrDefault(c =>
                c.PortfolioCategory == PortfolioCategory.None &&
                (NameOrder.Equals(c.Name, name) || NameOrder.Equals(c.Name, englishName)));

            if (category is null)
            {
                category = new Category
                {
                    Name = name,
                    Color = CategoryColors.ForIndex(all.Count),
                    CreatedUtc = clock.UtcNow,
                };
                context.Categories.Add(category);
                all.Add(category);
            }

            category.PortfolioCategory = role;
            category.IsArchived = false;

            // The same identity in every database, so two copies agree on which one is "Investment".
            if (category.Uid != uid && all.All(c => c.Uid != uid))
            {
                category.Uid = uid;
            }

            result.Add(category);
        }

        await context.SaveChangesAsync(ct);
        return result;
    }

    public async Task<Category> CreateCategoryAsync(string name, string? color = null, CancellationToken ct = default)
    {
        await Background.Hop();
        name = CleanName(name);
        if (color is not null && !CategoryColors.IsValid(color))
        {
            throw new UserErrorException("Colour must look like '#rrggbb'.");
        }

        await using var context = await dbContextFactory.CreateDbContextAsync(ct);
        var existing = await context.Categories.AsNoTracking().Select(c => new NameRow(c.Id, c.Name, c.IsArchived)).ToListAsync(ct);
        ThrowIfCategoryNameTaken(existing, name, exceptId: null);

        var category = new Category
        {
            Name = name,
            PortfolioCategory = PortfolioCategory.None,

            // Colour follows how many categories exist, so each new one differs from the last.
            Color = color?.ToUpperInvariant() ?? CategoryColors.ForIndex(existing.Count),
            CreatedUtc = clock.UtcNow,
        };
        context.Categories.Add(category);
        await SaveOrThrowDuplicateAsync(context, "A category named “{0}” already exists.", [category.Name], ct);
        return category;
    }

    public async Task<int> CreateStarterCategoriesAsync(IReadOnlyList<StarterCategory> starters, CancellationToken ct = default)
    {
        await Background.Hop();
        await using var context = await dbContextFactory.CreateDbContextAsync(ct);
        var names = await context.Categories.AsNoTracking().Select(c => c.Name).ToListAsync(ct);
        var taken = new HashSet<string>(names, NameOrder);
        var added = 0;

        foreach (var starter in starters)
        {
            var name = starter.Name.Trim();
            if (name.Length is 0 or > Category.MaxNameLength || !taken.Add(name))
            {
                continue;
            }

            var category = new Category
            {
                Name = name,
                Color = CategoryColors.ForIndex(names.Count + added),
                CreatedUtc = clock.UtcNow,
            };

            var subNames = new HashSet<string>(NameOrder);
            foreach (var sub in starter.Subcategories.Select(s => s.Trim()))
            {
                if (sub.Length is > 0 and <= Category.MaxNameLength && subNames.Add(sub))
                {
                    category.Subcategories.Add(new Subcategory { Name = sub, CreatedUtc = clock.UtcNow });
                }
            }

            context.Categories.Add(category);
            added++;
        }

        await context.SaveChangesAsync(ct);
        return added;
    }

    public async Task SetCategoryColorAsync(int categoryId, string color, CancellationToken ct = default)
    {
        await Background.Hop();
        if (!CategoryColors.IsValid(color))
        {
            throw new UserErrorException("Colour must look like '#rrggbb'.");
        }

        await using var context = await dbContextFactory.CreateDbContextAsync(ct);
        var category = await FindCategoryAsync(context, categoryId, ct);
        category.Color = color.ToUpperInvariant();
        await context.SaveChangesAsync(ct);
    }

    public async Task UpdateCategoryAsync(int categoryId, string name, string? color = null, CancellationToken ct = default)
    {
        await Background.Hop();
        name = CleanName(name);
        if (color is not null && !CategoryColors.IsValid(color))
        {
            throw new UserErrorException("Colour must look like '#rrggbb'.");
        }

        await using var context = await dbContextFactory.CreateDbContextAsync(ct);
        var category = await FindCategoryAsync(context, categoryId, ct);
        var existing = await context.Categories.AsNoTracking().Select(c => new NameRow(c.Id, c.Name, c.IsArchived)).ToListAsync(ct);
        ThrowIfCategoryNameTaken(existing, name, exceptId: categoryId);

        category.Name = name;
        if (color is not null)
        {
            category.Color = color.ToUpperInvariant();
        }

        await SaveOrThrowDuplicateAsync(context, "A category named “{0}” already exists.", [name], ct);
    }

    public async Task ArchiveCategoryAsync(int categoryId, CancellationToken ct = default)
    {
        await Background.Hop();
        await using var context = await dbContextFactory.CreateDbContextAsync(ct);
        var category = await FindCategoryAsync(context, categoryId, ct);

        if (category.PortfolioCategory != PortfolioCategory.None)
        {
            throw new UserErrorException(FixedCategoryMessage);
        }

        category.IsArchived = true;
        await context.SaveChangesAsync(ct);
    }

    public async Task RestoreCategoryAsync(int categoryId, CancellationToken ct = default)
    {
        await Background.Hop();
        await using var context = await dbContextFactory.CreateDbContextAsync(ct);
        var category = await FindCategoryAsync(context, categoryId, ct);
        category.IsArchived = false;
        await context.SaveChangesAsync(ct);
    }

    public async Task DeleteCategoryAsync(int categoryId, CancellationToken ct = default)
    {
        await Background.Hop();
        await using var context = await dbContextFactory.CreateDbContextAsync(ct);
        var category = await FindCategoryAsync(context, categoryId, ct);

        if (category.PortfolioCategory != PortfolioCategory.None)
        {
            throw new UserErrorException(FixedCategoryMessage);
        }

        // Entries that still exist; the query filter leaves deleted ones out.
        var inUse = await context.Entries.AnyAsync(e => e.CategoryId == categoryId, ct)
            || await context.PortfolioValuations.AnyAsync(v => v.CategoryId == categoryId, ct);
        if (inUse)
        {
            throw new UserErrorException("“{0}” is used by entries, so it can't be deleted. Archive it instead.", category.Name);
        }

        // What is left are entries the user already deleted. They only existed for Undo, and
        // must not keep the category alive for ever: they go with it. Subcategories are removed
        // through the context too, so each leaves its DeletedRecord.
        var deletedEntries = await context.Entries.IgnoreQueryFilters().Where(e => e.CategoryId == categoryId).ToListAsync(ct);
        var subcategories = await context.Subcategories.Where(s => s.CategoryId == categoryId).ToListAsync(ct);
        context.Entries.RemoveRange(deletedEntries);
        context.Subcategories.RemoveRange(subcategories);
        context.Categories.Remove(category);
        await context.SaveChangesAsync(ct);
    }

    public async Task<Subcategory> CreateSubcategoryAsync(int categoryId, string name, CancellationToken ct = default)
    {
        await Background.Hop();
        name = CleanName(name);

        await using var context = await dbContextFactory.CreateDbContextAsync(ct);
        var parent = await FindCategoryAsync(context, categoryId, ct);
        await ThrowIfSubcategoryNameTakenAsync(context, parent, name, exceptId: null, ct);

        var subcategory = new Subcategory
        {
            CategoryId = categoryId,
            Name = name,
            CreatedUtc = clock.UtcNow,
        };
        context.Subcategories.Add(subcategory);
        await SaveOrThrowDuplicateAsync(context, "A subcategory named “{0}” already exists under {1}.", [name, parent.Name], ct);
        return subcategory;
    }

    public async Task RenameSubcategoryAsync(int subcategoryId, string name, CancellationToken ct = default)
    {
        await Background.Hop();
        name = CleanName(name);

        await using var context = await dbContextFactory.CreateDbContextAsync(ct);
        var subcategory = await FindSubcategoryAsync(context, subcategoryId, ct);
        var parent = await FindCategoryAsync(context, subcategory.CategoryId, ct);
        await ThrowIfSubcategoryNameTakenAsync(context, parent, name, exceptId: subcategoryId, ct);

        subcategory.Name = name;
        await SaveOrThrowDuplicateAsync(context, "A subcategory named “{0}” already exists under {1}.", [name, parent.Name], ct);
    }

    public async Task ArchiveSubcategoryAsync(int subcategoryId, CancellationToken ct = default)
    {
        await Background.Hop();
        await using var context = await dbContextFactory.CreateDbContextAsync(ct);
        var subcategory = await FindSubcategoryAsync(context, subcategoryId, ct);
        subcategory.IsArchived = true;
        await context.SaveChangesAsync(ct);
    }

    public async Task RestoreSubcategoryAsync(int subcategoryId, CancellationToken ct = default)
    {
        await Background.Hop();
        await using var context = await dbContextFactory.CreateDbContextAsync(ct);
        var subcategory = await FindSubcategoryAsync(context, subcategoryId, ct);
        subcategory.IsArchived = false;
        await context.SaveChangesAsync(ct);
    }

    public async Task DeleteSubcategoryAsync(int subcategoryId, CancellationToken ct = default)
    {
        await Background.Hop();
        await using var context = await dbContextFactory.CreateDbContextAsync(ct);
        var subcategory = await FindSubcategoryAsync(context, subcategoryId, ct);

        var inUse = await context.Entries.AnyAsync(e => e.SubcategoryId == subcategoryId, ct)
            || await context.PortfolioValuations.AnyAsync(v => v.SubcategoryId == subcategoryId, ct);
        if (inUse)
        {
            throw new UserErrorException("“{0}” is used by entries, so it can't be deleted. Archive it instead.", subcategory.Name);
        }

        var deletedEntries = await context.Entries.IgnoreQueryFilters().Where(e => e.SubcategoryId == subcategoryId).ToListAsync(ct);
        context.Entries.RemoveRange(deletedEntries);
        context.Subcategories.Remove(subcategory);
        await context.SaveChangesAsync(ct);
    }

    public async Task<List<Subcategory>> GetSubcategoriesAsync(int categoryId, CancellationToken ct = default)
    {
        await Background.Hop();
        await using var context = await dbContextFactory.CreateDbContextAsync(ct);
        var subcategories = await context.Subcategories.AsNoTracking()
            .Where(s => s.CategoryId == categoryId && !s.IsArchived)
            .ToListAsync(ct);
        return subcategories.OrderBy(s => s.Name, NameOrder).ToList();
    }

    public async Task<List<Category>> GetActiveCategoriesAsync(CancellationToken ct = default)
    {
        await Background.Hop();
        await using var context = await dbContextFactory.CreateDbContextAsync(ct);
        var categories = await context.Categories.AsNoTracking().Where(t => !t.IsArchived).ToListAsync(ct);
        return categories.OrderBy(c => c.Name, NameOrder).ToList();
    }

    public async Task<List<Category>> GetPortfolioCategoriesAsync(PortfolioCategory? portfolioCategory = null, CancellationToken ct = default)
    {
        await Background.Hop();
        await using var context = await dbContextFactory.CreateDbContextAsync(ct);
        // Without a role asked for: the portfolios, Investment and Pension. Debt is not one; it is
        // asked for by name of role.
        var query = portfolioCategory is { } role
            ? context.Categories.AsNoTracking().Where(t => t.PortfolioCategory == role && role != PortfolioCategory.None)
            : context.Categories.AsNoTracking().Where(t => t.PortfolioCategory == PortfolioCategory.Investment || t.PortfolioCategory == PortfolioCategory.Pension);

        // Role order: Investment, then Pension — the order of the Investments page's pills.
        return await query.OrderBy(t => t.PortfolioCategory).ThenBy(t => t.Id).ToListAsync(ct);
    }

    public async Task<IReadOnlyList<CategoryNode>> GetCategoryTreeAsync(bool includeArchived = false, CancellationToken ct = default)
    {
        await Background.Hop();
        await using var context = await dbContextFactory.CreateDbContextAsync(ct);

        var categories = await context.Categories.AsNoTracking()
            .Where(c => includeArchived || !c.IsArchived)
            .ToListAsync(ct);
        var subcategories = await context.Subcategories.AsNoTracking()
            .Where(s => includeArchived || !s.IsArchived)
            .ToListAsync(ct);

        // Four small counts instead of a query per category.
        var entriesByCategory = await context.Entries.GroupBy(e => e.CategoryId)
            .Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count, ct);
        var entriesBySubcategory = await context.Entries.Where(e => e.SubcategoryId != null).GroupBy(e => e.SubcategoryId!.Value)
            .Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count, ct);
        var valuationsByCategory = await context.PortfolioValuations.GroupBy(v => v.CategoryId)
            .Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count, ct);
        var valuationsBySubcategory = await context.PortfolioValuations.Where(v => v.SubcategoryId != null).GroupBy(v => v.SubcategoryId!.Value)
            .Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count, ct);

        var subsByCategory = subcategories.ToLookup(s => s.CategoryId);

        return categories
            .OrderBy(c => c.Name, NameOrder)
            .Select(c => new CategoryNode(
                c,
                subsByCategory[c.Id]
                    .OrderBy(s => s.Name, NameOrder)
                    .Select(s => new SubcategoryNode(
                        s,
                        entriesBySubcategory.GetValueOrDefault(s.Id),
                        valuationsBySubcategory.GetValueOrDefault(s.Id)))
                    .ToList(),
                entriesByCategory.GetValueOrDefault(c.Id),
                valuationsByCategory.GetValueOrDefault(c.Id)))
            .ToList();
    }

    private sealed record NameRow(int Id, string Name, bool IsArchived);

    private static string CleanName(string? name)
    {
        var trimmed = name?.Trim() ?? string.Empty;
        if (trimmed.Length == 0)
        {
            throw new UserErrorException("Enter a name.");
        }

        if (trimmed.Length > Category.MaxNameLength)
        {
            throw new UserErrorException("Keep the name to {0} characters or fewer.", Category.MaxNameLength);
        }

        return trimmed;
    }

    private static void ThrowIfCategoryNameTaken(IEnumerable<NameRow> existing, string name, int? exceptId)
    {
        var clash = existing.FirstOrDefault(c => c.Id != exceptId && NameOrder.Equals(c.Name, name));
        if (clash is null)
        {
            return;
        }

        // An archived category is invisible, so "already exists" alone would be a riddle.
        throw clash.IsArchived
            ? new UserErrorException("A category named “{0}” exists but is archived. Restore it in Settings, under Categories.", clash.Name)
            : new UserErrorException("A category named “{0}” already exists.", clash.Name);
    }

    private static async Task ThrowIfSubcategoryNameTakenAsync(SaldoDbContext context, Category parent, string name, int? exceptId, CancellationToken ct)
    {
        var siblings = await context.Subcategories.AsNoTracking()
            .Where(s => s.CategoryId == parent.Id)
            .Select(s => new NameRow(s.Id, s.Name, s.IsArchived))
            .ToListAsync(ct);

        var clash = siblings.FirstOrDefault(s => s.Id != exceptId && NameOrder.Equals(s.Name, name));
        if (clash is null)
        {
            return;
        }

        throw clash.IsArchived
            ? new UserErrorException("A subcategory named “{0}” exists under {1} but is archived. Restore it in Settings, under Categories.", clash.Name, parent.Name)
            : new UserErrorException("A subcategory named “{0}” already exists under {1}.", clash.Name, parent.Name);
    }

    private static async Task<Category> FindCategoryAsync(SaldoDbContext context, int categoryId, CancellationToken ct) =>
        await context.Categories.FirstOrDefaultAsync(c => c.Id == categoryId, ct)
        ?? throw new UserErrorException("That category no longer exists.");

    private static async Task<Subcategory> FindSubcategoryAsync(SaldoDbContext context, int subcategoryId, CancellationToken ct) =>
        await context.Subcategories.FirstOrDefaultAsync(s => s.Id == subcategoryId, ct)
        ?? throw new UserErrorException("That subcategory no longer exists.");

    /// <summary>The checks above catch a clash first; this is for one that slips between the check and the write.</summary>
    private static async Task SaveOrThrowDuplicateAsync(SaldoDbContext context, string message, object?[] args, CancellationToken ct)
    {
        try
        {
            await context.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqliteException { SqliteExtendedErrorCode: SqliteConstraintUnique })
        {
            throw new UserErrorException(message, args);
        }
    }
}
