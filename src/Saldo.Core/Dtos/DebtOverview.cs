namespace Saldo.Core.Dtos;

/// <summary>What was owed on one date, for the chart.</summary>
public sealed record OwedPoint(DateOnly Date, decimal Owed);

/// <summary>
/// One debt — a subcategory of the built-in Debt category — as of today.
/// <para>
/// A <b>balance update</b> says what the lender says is owed on a date (a
/// <see cref="Entities.PortfolioValuation"/> of the debt). A <b>repayment</b> is an expense on the
/// debt in the Ledger; <b>borrowing</b> (a loan paid out, a card used) is income on it. Both count
/// from the day after a balance update: an update already includes its own day.
/// </para>
/// </summary>
/// <param name="FirstBalance">The first balance update: what was owed when Saldo began following the debt.</param>
/// <param name="LatestBalance">The latest balance update up to today.</param>
/// <param name="Repaid">Repayments since the first balance update, up to today.</param>
/// <param name="Borrowed">Borrowing since the first balance update, up to today.</param>
/// <param name="ChangeSinceLatest">Borrowed less repaid after the latest balance update.</param>
/// <param name="AverageMonthlyRepayment">What was repaid per month lately (the last 12 months, or the months since the first repayment).</param>
public sealed record DebtSummary(
    int Id,
    string Name,
    bool IsArchived,
    decimal? YearlyRate,
    DateOnly? FirstBalanceDate,
    decimal? FirstBalance,
    DateOnly? LatestBalanceDate,
    decimal? LatestBalance,
    decimal Repaid,
    decimal Borrowed,
    decimal ChangeSinceLatest,
    decimal AverageMonthlyRepayment,
    decimal RepaymentMonths)
{
    public bool HasBalance => LatestBalance is not null;

    /// <summary>The latest balance update plus what was borrowed less what was repaid since; below zero when overpaid.</summary>
    public decimal? Balance => LatestBalance + ChangeSinceLatest;

    /// <summary>Owed now. Never below zero: an overpaid debt is paid off, not money owed to the user.</summary>
    public decimal Owed => Math.Max(Balance ?? 0m, 0m);

    public bool IsPaidOff => Balance <= 0m;

    /// <summary>Repaid less borrowed, since the first balance update.</summary>
    public decimal NetRepaid => Repaid - Borrowed;

    /// <summary>
    /// What the debt has cost so far, in interest and fees: owed now − the first balance + repaid −
    /// borrowed. What was paid that did not lower the debt. Taken from the balance before it is
    /// kept above zero, so overpaying is not counted as interest. Null without a balance update.
    /// </summary>
    public decimal? Cost => Balance - FirstBalance + Repaid - Borrowed;
}

/// <summary>
/// Everything the Debt page shows about one debt, or about every debt together, as of
/// <see cref="AsOf"/>. Entries and balance updates dated later are not part of "now".
/// </summary>
/// <param name="UnassignedEntries">Entries in Debt with no debt chosen (from before Debt was built in): counted nowhere here.</param>
public sealed record DebtOverview(
    DateOnly AsOf,
    IReadOnlyList<DebtSummary> Debts,
    IReadOnlyList<OwedPoint> History,
    int UnassignedEntries)
{
    public bool HasBalance => Debts.Any(d => d.HasBalance);

    public decimal Owed => Debts.Sum(d => d.Owed);

    public decimal Repaid => Debts.Sum(d => d.Repaid);

    public decimal Borrowed => Debts.Sum(d => d.Borrowed);

    public decimal NetRepaid => Repaid - Borrowed;

    public decimal? Cost => HasBalance ? Debts.Sum(d => d.Cost ?? 0m) : null;

    public DateOnly? FirstBalanceDate => Debts.Min(d => d.FirstBalanceDate);

    /// <summary>Every debt with a balance is paid off.</summary>
    public bool IsPaidOff => HasBalance && Debts.Where(d => d.HasBalance).All(d => d.IsPaidOff);
}

/// <summary>How a projection of a debt ends.</summary>
public enum PayoffStatus
{
    /// <summary>Nothing is owed now.</summary>
    PaidOff,

    /// <summary>Paid off on <see cref="DebtProjection.PayoffDate"/>.</summary>
    Projected,

    /// <summary>The repayment does not cover the interest, so what is owed never falls.</summary>
    Never,

    /// <summary>It falls, but is not paid off within <see cref="DebtProjector.MaximumYears"/> years.</summary>
    TooLong,
}

/// <summary>A debt projected ahead month by month, from today.</summary>
/// <param name="Points">Today, then the month ends until it is paid off (or the horizon); just today when it never falls.</param>
/// <param name="InterestToPay">Interest added from today until it is paid off; for Never and TooLong, up to the horizon.</param>
/// <param name="MonthlyInterestNow">The interest the first month adds: what a repayment must beat.</param>
public sealed record DebtProjection(
    IReadOnlyList<OwedPoint> Points,
    PayoffStatus Status,
    DateOnly? PayoffDate,
    int Months,
    decimal InterestToPay,
    decimal MonthlyInterestNow);
