using Saldo.Core.Dtos;

namespace Saldo.Presentation.Charts;

/// <summary>
/// One estimate of a debt ahead: a name for the legend and the readout, how it is drawn, its
/// monthly points, and whether it is the "paying more" line (drawn apart from the others).
/// </summary>
public sealed record DebtLine(string Name, IReadOnlyList<OwedPoint> Points, IReadOnlyList<double>? Dashes, bool IsAlternative);

/// <summary>What the Debt chart draws: what was owed up to today, and the estimates from today on.</summary>
public sealed record DebtChartData(IReadOnlyList<OwedPoint> History, IReadOnlyList<DebtLine> Lines)
{
    public static DebtChartData Empty { get; } = new([], []);
}
