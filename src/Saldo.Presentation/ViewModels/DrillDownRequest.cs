namespace Saldo.Presentation.ViewModels;

/// <summary>
/// What a double-clicked pivot cell means: show me the entries behind this number.
/// <see cref="SubcategoryId"/> is set only when a subcategory row was clicked, and
/// <see cref="Label"/> is what the Ledger's heading then says: "Food · March 2026".
/// <see cref="CategoryId"/> is null for every category: Analytics' "Show them in the Ledger",
/// the entries a search matched.
/// </summary>
public sealed record DrillDownRequest(
    int? CategoryId,
    int? SubcategoryId,
    string Label,
    DateOnly From,
    DateOnly To)
{
    /// <summary>
    /// The pivot's "(none)" line was clicked: only the category's entries that carry no
    /// subcategory, which is what that line's figure counts.
    /// </summary>
    public bool WithoutSubcategory { get; init; }

    /// <summary>
    /// Analytics' search, when one was on: the figure counted only the entries it matched, so the
    /// Ledger's filter takes it over (<see cref="Saldo.Core.Dtos.EntryFilter.Text"/>). Empty: none.
    /// </summary>
    public string Search { get; init; } = string.Empty;
}
