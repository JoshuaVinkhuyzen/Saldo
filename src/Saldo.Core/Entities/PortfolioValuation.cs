namespace Saldo.Core.Entities;

/// <summary>
/// A manually-entered snapshot of what one holding was worth on a date. A holding is a
/// portfolio-tracked category (Investment, Pension) and optionally one of its subcategories — a
/// broker, fund or pension scheme. With <see cref="SubcategoryId"/> null the snapshot is for the
/// category's money that sits in no subcategory. A portfolio is worth the sum of its holdings'
/// latest snapshots plus what was paid in since; profit/loss is that minus what was paid in.
/// </summary>
public class PortfolioValuation : ISyncable, IConvertedAmount
{
    public int Id { get; set; }

    public Guid Uid { get; set; }

    public int CategoryId { get; set; }

    public Category? Category { get; set; }

    /// <summary>The broker, fund or scheme valued, or null for the category's loose money.</summary>
    public int? SubcategoryId { get; set; }

    public Subcategory? Subcategory { get; set; }

    public DateOnly Date { get; set; }

    public decimal Value { get; set; }

    /// <inheritdoc cref="IConvertedAmount.OriginalAmount"/>
    public decimal? OriginalAmount { get; set; }

    /// <inheritdoc cref="IConvertedAmount.OriginalCurrency"/>
    public string? OriginalCurrency { get; set; }

    decimal IConvertedAmount.MainAmount
    {
        get => Value;
        set => Value = value;
    }

    public string? Notes { get; set; }

    public DateTime CreatedUtc { get; set; }

    public DateTime ModifiedUtc { get; set; }
}
