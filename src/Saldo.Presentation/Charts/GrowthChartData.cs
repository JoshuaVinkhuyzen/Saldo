using Saldo.Core.Dtos;

namespace Saldo.Presentation.Charts;

/// <summary>One projected future: a name, how it is drawn, and its monthly points.</summary>
public sealed record GrowthScenario(string Name, IReadOnlyList<PortfolioPoint> Points, IReadOnlyList<double>? Dashes, double Thickness);

/// <summary>What the chart draws: the past, and the futures that start where it ends.</summary>
public sealed record GrowthChartData(
    IReadOnlyList<PortfolioPoint> History,
    IReadOnlyList<GrowthScenario> Scenarios)
{
    public static GrowthChartData Empty { get; } = new([], []);
}
