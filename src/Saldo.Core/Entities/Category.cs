using Saldo.Core.Enums;

namespace Saldo.Core.Entities;

public class Category : ISyncable
{
    /// <summary>The identity of the built-in Investment category in every database.</summary>
    public static readonly Guid InvestmentUid = new("5a1d0000-0000-4000-8000-000000000001");

    /// <summary>The identity of the built-in Pension category in every database.</summary>
    public static readonly Guid PensionUid = new("5a1d0000-0000-4000-8000-000000000002");

    /// <summary>The identity of the built-in Debt category in every database.</summary>
    public static readonly Guid DebtUid = new("5a1d0000-0000-4000-8000-000000000003");

    /// <summary>Longest name a category or subcategory may have.</summary>
    public const int MaxNameLength = 60;

    public int Id { get; set; }

    public Guid Uid { get; set; }

    public required string Name { get; set; }

    public PortfolioCategory PortfolioCategory { get; set; } = PortfolioCategory.None;

    /// <summary>
    /// '#rrggbb'. Generated when the category is created and changeable by the user afterwards.
    /// Decoration and recall only — the category name is always shown beside it, because no palette
    /// keeps an unbounded, user-created set of colours distinguishable. See
    /// <see cref="Appearance.CategoryColors"/>.
    /// </summary>
    public string Color { get; set; } = Appearance.CategoryColors.Default;

    public bool IsArchived { get; set; }

    public DateTime CreatedUtc { get; set; }

    public DateTime ModifiedUtc { get; set; }

    public List<Entry> Entries { get; set; } = [];

    public List<Subcategory> Subcategories { get; set; } = [];

    public List<PortfolioValuation> Valuations { get; set; } = [];
}
