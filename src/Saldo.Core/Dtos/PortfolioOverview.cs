namespace Saldo.Core.Dtos;

/// <summary>Whether a past growth rate could be measured, and if not, why.</summary>
public enum GrowthRateStatus
{
    /// <summary>A rate was found.</summary>
    Estimated,

    /// <summary>Fewer than two valuation dates, so there is no history at all to measure.</summary>
    NoValuations,

    /// <summary>The valuations span less than two years — too little to take a yearly rate from.</summary>
    TooShort,

    /// <summary>The valuations and contributions admit no sensible growth rate (e.g. value went to zero).</summary>
    NoRate,
}

/// <summary>
/// One holding: a portfolio category (Investment, Pension) and optionally one of its
/// subcategories — a broker, fund or pension scheme. <see cref="SubcategoryId"/> null is the
/// category's money that sits in no subcategory.
/// </summary>
/// <param name="PaidIn">Paid in less taken out, up to today. Opening balances count as paid in.</param>
/// <param name="TakenOut">What was taken out (income entries), already subtracted in <paramref name="PaidIn"/>.</param>
/// <param name="LatestValue">The latest valuation up to today, or null when never valued.</param>
/// <param name="PaidInSinceValuation">Paid in less taken out after that valuation's date.</param>
public sealed record HoldingSummary(
    int CategoryId,
    string CategoryName,
    int? SubcategoryId,
    string? SubcategoryName,
    decimal PaidIn,
    decimal TakenOut,
    decimal? LatestValue,
    DateOnly? LatestValueDate,
    decimal PaidInSinceValuation)
{
    /// <summary>"Investment › Index fund", or just "Investment" for the category's loose money.</summary>
    public string DisplayName => SubcategoryName is null ? CategoryName : $"{CategoryName} › {SubcategoryName}";

    public bool IsValued => LatestValue is not null;

    /// <summary>
    /// What the holding is taken to be worth today: its latest valuation plus what was paid in
    /// since, which is counted at what was paid until the next valuation says otherwise. A holding
    /// never valued is worth what was paid in — unknown growth is no growth, not a total loss.
    /// </summary>
    public decimal Worth => Math.Max(LatestValue is { } value ? value + PaidInSinceValuation : PaidIn, 0m);

    /// <summary>Null until the holding has a valuation: without one there is nothing to compare.</summary>
    public decimal? Gain => IsValued ? Worth - PaidIn : null;

    public decimal? GainPercent => Gain is null || PaidIn <= 0m ? null : Gain / PaidIn * 100m;
}

/// <summary>
/// What saving a valuation did, so it can be undone: the row written, the value and note it
/// replaced when that holding already had a valuation on that date, and the opening-balance
/// entry booked with it, if any.
/// </summary>
public sealed record ValuationSaved(
    int ValuationId,
    bool ReplacedExisting,
    decimal? PreviousValue,
    string? PreviousNotes,
    int? OpeningEntryId,
    decimal? PreviousOriginalAmount = null,
    string? PreviousOriginalCurrency = null);

/// <summary>Paid in and worth on one date, for the history chart.</summary>
public sealed record PortfolioPoint(DateOnly Date, decimal PaidIn, decimal Value);

/// <summary>
/// Everything the Investments page shows about one portfolio, or about all of them together:
/// its holdings, its history, and the money-weighted growth rate the past gives. All of it as of
/// <see cref="AsOf"/> — entries and valuations dated later are not part of "now".
/// </summary>
/// <param name="PaidIn">Paid in less taken out, over every holding.</param>
/// <param name="CurrentValue">The holdings' worth added up; null while nothing has been valued.</param>
/// <param name="AtCost">
/// The part of <paramref name="CurrentValue"/> that no valuation has seen yet: money paid in
/// since each holding's latest valuation, and holdings never valued. Counted at what was paid.
/// </param>
/// <param name="AverageMonthlyContribution">Paid in per month lately, net of withdrawals, opening balances left out.</param>
/// <param name="ContributionMonths">How many months that average covers: twelve, or fewer when the entries do not go back a year.</param>
public sealed record PortfolioOverview(
    DateOnly AsOf,
    IReadOnlyList<HoldingSummary> Holdings,
    IReadOnlyList<PortfolioPoint> History,
    decimal PaidIn,
    decimal TakenOut,
    decimal? CurrentValue,
    decimal AtCost,
    DateOnly? LatestValuationDate,
    DateOnly? FirstValuationDate,
    GrowthRateStatus RateStatus,
    double? AnnualGrowthRate,
    decimal AverageMonthlyContribution,
    decimal ContributionMonths)
{
    public decimal? Gain => CurrentValue - PaidIn;

    public decimal? GainPercent => CurrentValue is null || PaidIn <= 0m ? null : Gain / PaidIn * 100m;

    /// <summary>
    /// How much a year's return typically swung (one standard deviation, as a fraction), measured
    /// from the period-to-period changes in worth with what was paid in taken out. Null with too
    /// few valuations to say.
    /// </summary>
    public double? YearlyVolatility { get; init; }
}
