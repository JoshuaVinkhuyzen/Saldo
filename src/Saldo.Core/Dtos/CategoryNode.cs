using Saldo.Core.Entities;

namespace Saldo.Core.Dtos;

/// <summary>
/// A category with its subcategories and how much each is used — everything the Categories
/// screen and the Ledger's filter need, from one read. "In use" counts entries that still exist
/// (not deleted ones) and valuations; a category or subcategory in use can be archived but not
/// deleted.
/// </summary>
public sealed record CategoryNode(
    Category Category,
    IReadOnlyList<SubcategoryNode> Subcategories,
    int EntryCount,
    int ValuationCount)
{
    public bool IsInUse => EntryCount > 0 || ValuationCount > 0;
}

public sealed record SubcategoryNode(Subcategory Subcategory, int EntryCount, int ValuationCount)
{
    public bool IsInUse => EntryCount > 0 || ValuationCount > 0;
}

/// <summary>A category offered to a new user, with the subcategories it starts with.</summary>
public sealed record StarterCategory(string Name, IReadOnlyList<string> Subcategories);
