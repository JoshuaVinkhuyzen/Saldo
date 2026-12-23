using Saldo.Core.Dtos;
using Saldo.Core.Entities;
using Saldo.Core.Enums;

namespace Saldo.Core.Services;

/// <summary>
/// Categories and their subcategories. Names are unique without regard to case — categories among
/// themselves, subcategories within their parent — and an archived name still counts, with a
/// message that says it can be restored. Everything a user can get wrong is reported as a
/// <see cref="UserErrorException"/>.
/// </summary>
public interface ICategoryService
{
    /// <summary>
    /// Creates an ordinary category, with <paramref name="color"/> or the next generated colour.
    /// There is no role parameter on purpose: the Investment, Pension and Debt roles belong to the
    /// three built-in categories only.
    /// </summary>
    Task<Category> CreateCategoryAsync(string name, string? color = null, CancellationToken ct = default);

    /// <summary>Renames a category and, when given, recolours it, in one write. Built-in categories may be renamed; their role is what counts.</summary>
    Task UpdateCategoryAsync(int categoryId, string name, string? color = null, CancellationToken ct = default);

    /// <summary>
    /// Makes sure one active category carries each role (Investment, Pension, Debt), creating any
    /// that is missing under the name given — the caller's language — or the English one. Run at
    /// startup. Returns them in role order.
    /// </summary>
    Task<IReadOnlyList<Category>> EnsureFixedCategoriesAsync(string? investmentName = null, string? pensionName = null, string? debtName = null, CancellationToken ct = default);

    /// <summary>Creates those of <paramref name="starters"/> that do not exist yet; returns how many categories were added.</summary>
    Task<int> CreateStarterCategoriesAsync(IReadOnlyList<StarterCategory> starters, CancellationToken ct = default);

    /// <summary>Marks the category inactive without deleting it. Throws for a built-in category.</summary>
    Task ArchiveCategoryAsync(int categoryId, CancellationToken ct = default);

    /// <summary>Makes an archived category active again.</summary>
    Task RestoreCategoryAsync(int categoryId, CancellationToken ct = default);

    /// <summary>
    /// Permanently removes a category and its subcategories. Throws for a built-in category, or
    /// when an entry or valuation still uses it. Entries that were deleted do not count: they are
    /// removed along with it.
    /// </summary>
    Task DeleteCategoryAsync(int categoryId, CancellationToken ct = default);

    /// <summary>Active categories, by name.</summary>
    Task<List<Category>> GetActiveCategoriesAsync(CancellationToken ct = default);

    /// <summary>
    /// The built-in category of one role, or with no role given the portfolios — Investment and
    /// Pension, not Debt — in role order. Archived ones included.
    /// </summary>
    Task<List<Category>> GetPortfolioCategoriesAsync(PortfolioCategory? portfolioCategory = null, CancellationToken ct = default);

    /// <summary>
    /// Every category with its subcategories and how much each is used, by name. Archived ones are
    /// left out unless <paramref name="includeArchived"/>.
    /// </summary>
    Task<IReadOnlyList<CategoryNode>> GetCategoryTreeAsync(bool includeArchived = false, CancellationToken ct = default);

    /// <summary>Sets the category's display colour. Expects '#rrggbb'.</summary>
    Task SetCategoryColorAsync(int categoryId, string color, CancellationToken ct = default);

    Task<Subcategory> CreateSubcategoryAsync(int categoryId, string name, CancellationToken ct = default);

    Task RenameSubcategoryAsync(int subcategoryId, string name, CancellationToken ct = default);

    /// <summary>Marks a subcategory inactive; used when entries already reference it.</summary>
    Task ArchiveSubcategoryAsync(int subcategoryId, CancellationToken ct = default);

    /// <summary>Makes an archived subcategory active again.</summary>
    Task RestoreSubcategoryAsync(int subcategoryId, CancellationToken ct = default);

    /// <summary>Permanently removes a subcategory. Throws when an entry or valuation still uses it.</summary>
    Task DeleteSubcategoryAsync(int subcategoryId, CancellationToken ct = default);

    /// <summary>Active subcategories of one category, by name. Empty when it has none.</summary>
    Task<List<Subcategory>> GetSubcategoriesAsync(int categoryId, CancellationToken ct = default);
}
