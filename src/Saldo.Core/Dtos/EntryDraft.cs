using Saldo.Core.Enums;

namespace Saldo.Core.Dtos;

/// <summary>Input for creating or updating an Entry, decoupled from the EF entity.</summary>
public class EntryDraft
{
    public required DateOnly Date { get; init; }

    /// <summary>In the main currency. Above zero; stored rounded to cents.</summary>
    public required decimal Amount { get; init; }

    /// <summary>What was paid, when it was in another currency; null otherwise. Goes with <see cref="OriginalCurrency"/>.</summary>
    public decimal? OriginalAmount { get; init; }

    /// <summary>That currency's code ("GBP").</summary>
    public string? OriginalCurrency { get; init; }

    public required EntryType Type { get; init; }

    public required int CategoryId { get; init; }

    /// <summary>Optional. When set it must belong to <see cref="CategoryId"/>.</summary>
    public int? SubcategoryId { get; init; }

    public string? Description { get; init; }

    public bool IsOneTimeBigExpense { get; init; }

    /// <summary>
    /// Money a holding already held before the ledger began. Only honoured on an Investment or
    /// Pension entry, where it also makes the entry an expense; ignored anywhere else.
    /// </summary>
    public bool IsOpeningBalance { get; init; }
}
