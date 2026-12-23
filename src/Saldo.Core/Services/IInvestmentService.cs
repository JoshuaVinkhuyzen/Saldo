using Saldo.Core.Dtos;
using Saldo.Core.Entities;

namespace Saldo.Core.Services;

public interface IInvestmentService
{
    /// <summary>
    /// Adds a snapshot of one holding — the category's loose money when <paramref name="subcategoryId"/>
    /// is null, else that broker, fund or scheme — or updates the one already on that date.
    /// With <paramref name="bookOpeningBalance"/>, and only while the holding has no entries at
    /// all, the value is also booked as an opening-balance entry on that date, so money held
    /// before the ledger began counts as paid in rather than as profit.
    /// </summary>
    Task<ValuationSaved> AddValuationAsync(int categoryId, int? subcategoryId, DateOnly date, decimal value, string? notes = null, bool bookOpeningBalance = false, decimal? originalValue = null, string? originalCurrency = null, CancellationToken ct = default);

    /// <summary>Reverts <see cref="AddValuationAsync"/>: restores what it replaced, or removes it, and removes its opening balance.</summary>
    Task UndoValuationSaveAsync(ValuationSaved saved, CancellationToken ct = default);

    /// <summary>Removes a valuation for good and returns what it was, so it can be put back.</summary>
    Task<PortfolioValuation> DeleteValuationAsync(int valuationId, CancellationToken ct = default);

    /// <summary>Whether any entry (paid in or taken out) is booked against this holding.</summary>
    Task<bool> HoldingHasEntriesAsync(int categoryId, int? subcategoryId, CancellationToken ct = default);

    /// <summary>
    /// Changes an existing valuation — its holding, date, value or note. Refuses to land on a
    /// date where that holding already has another valuation.
    /// </summary>
    Task UpdateValuationAsync(int valuationId, int categoryId, int? subcategoryId, DateOnly date, decimal value, string? notes = null, decimal? originalValue = null, string? originalCurrency = null, CancellationToken ct = default);

    /// <summary>Every valuation of one portfolio, or of all of them when <paramref name="categoryId"/> is null, oldest first.</summary>
    Task<List<PortfolioValuation>> GetAllValuationsAsync(int? categoryId, CancellationToken ct = default);

    /// <summary>
    /// Holdings, history and past growth rate of one portfolio, or of all of them together when
    /// <paramref name="categoryId"/> is null, as of today.
    /// </summary>
    Task<PortfolioOverview> GetPortfolioOverviewAsync(int? categoryId, CancellationToken ct = default);
}
