namespace Saldo.Core.Dtos;

/// <summary>
/// What an emergency fund should hold: <see cref="Months"/> times what an average month costs.
/// The average comes from the last year of spending (<see cref="FromDate"/>, <see cref="ToDate"/>]
/// — or from as much history as there is, when that is less — counting everyday spending, plus
/// one-offs when <see cref="IncludesOneOffs"/>, never Investment or Pension. What is saved is set
/// against it by <see cref="FundStanding"/>.
/// </summary>
public sealed record EmergencyFundResult
{
    /// <summary>How many months the fund should cover: the user's choice.</summary>
    public required int Months { get; init; }

    /// <summary>The day before the first day looked at.</summary>
    public required DateOnly FromDate { get; init; }

    public required DateOnly ToDate { get; init; }

    /// <summary>How many days of spending the average is taken from.</summary>
    public required int HistoryDays { get; init; }

    /// <summary>
    /// True when the ledger does not yet reach back a full year, so the average rests on
    /// <see cref="HistoryDays"/> of entries and will move as more are added.
    /// </summary>
    public required bool IsShortHistory { get; init; }

    /// <summary>The months the average is divided over: twelve, or fewer with a short history (never less than one).</summary>
    public required decimal AveragedMonths { get; init; }

    /// <summary><see cref="MonthlyAverage"/> times <see cref="Months"/>.</summary>
    public required decimal TargetAmount { get; init; }

    /// <summary>What an average month costs, from the spending counted.</summary>
    public required decimal MonthlyAverage { get; init; }

    /// <summary>The same, per week.</summary>
    public required decimal WeeklyAverage { get; init; }

    /// <summary>Whether one-off big expenses were counted.</summary>
    public required bool IncludesOneOffs { get; init; }

    /// <summary>The spending the average was taken from: <see cref="OrdinaryAmount"/>, plus one-offs when counted.</summary>
    public required decimal CountedAmount { get; init; }

    /// <summary>Everyday spending in the period: neither one-offs nor Investment/Pension.</summary>
    public required decimal OrdinaryAmount { get; init; }

    /// <summary>One-off big expenses in the period, whether counted or left out.</summary>
    public required decimal OneOffAmount { get; init; }

    /// <summary>Investment and Pension contributions in the period — always left out.</summary>
    public required decimal PortfolioAmount { get; init; }

    /// <summary>
    /// What is left over in an average month of the same period: income minus every expense
    /// (Investment, Pension, debt and one-offs included). Negative when more went out than came in.
    /// </summary>
    public decimal MonthlyLeftOver { get; init; }

    /// <summary>The period cut into month-long slices ending today, oldest first.</summary>
    public IReadOnlyList<EmergencyFundSlice> Slices { get; init; } = [];

    /// <summary>The categories that make up most of the counted spending, biggest first.</summary>
    public IReadOnlyList<EmergencyFundCategory> TopCategories { get; init; } = [];

    /// <summary>
    /// The same fund for another number of months, without reading anything again: the months
    /// change the target and nothing else (the average month, the slices and the left over stay).
    /// Worked out exactly as <see cref="Services.IEmergencyFundService.CalculateTargetAsync"/> does,
    /// so a slider can follow the thumb and agree with a full calculation to the cent.
    /// </summary>
    public EmergencyFundResult ForMonths(int months) => months == Months
        ? this
        : this with
        {
            Months = months,
            TargetAmount = Money.Round(CountedAmount / AveragedMonths * months),
        };
}

/// <summary>One month-long slice (From exclusive, To inclusive) of the period.</summary>
public sealed record EmergencyFundSlice(DateOnly From, DateOnly To, decimal Ordinary, decimal OneOff);

public sealed record EmergencyFundCategory(string Name, string Color, decimal Amount);
