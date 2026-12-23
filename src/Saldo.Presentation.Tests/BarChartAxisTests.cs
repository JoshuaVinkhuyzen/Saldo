using Saldo.Core.Formatting;
using Saldo.Presentation.ViewModels;

namespace Saldo.Presentation.Tests;

/// <summary>
/// The value axis of Analytics' bar charts: round gridlines labelled with the currency, which a
/// phone needs most, having no hover to read a bar's value from.
/// </summary>
public class BarChartAxisTests
{
    private static readonly ValueFormatter Format = new(FormatSettings.Default);

    private static SignedBarChart Build(params decimal[] values) =>
        SignedBarChart.Build(values.Select((_, i) => $"M{i}").ToList(), values, Format);

    [Theory]
    [InlineData(400, 4, 100)]
    [InlineData(1000, 4, 250)]
    [InlineData(1300, 4, 500)]
    [InlineData(77, 4, 20)]
    [InlineData(9, 4, 5)]
    [InlineData(3, 4, 1)]
    [InlineData(0.5, 4, 1)]
    [InlineData(0, 4, 1)]
    [InlineData(250000, 4, 100000)]
    [InlineData(100, 2, 50)]
    public void TheStepIsRound_AndAWholeNumber(double span, int ticks, double expected)
    {
        Assert.Equal((decimal)expected, SignedBarChart.NiceStep((decimal)span, ticks));
    }

    [Fact]
    public void EveryTickShowsTheCurrency_FromTheTopOfThePlotDown()
    {
        var chart = Build(300m, -100m);

        Assert.Equal(
            [Format.FormatWholeMoney(300m), Format.FormatWholeMoney(200m), Format.FormatWholeMoney(100m), Format.FormatWholeMoney(0m), Format.FormatWholeMoney(-100m)],
            chart.Ticks.Select(t => t.Label));
        Assert.All(chart.Ticks, t => Assert.Contains("€", t.Label));
    }

    [Fact]
    public void TheZeroLine_IsTheTickLabelledZero_AndTheTopAndBottomAreTheEdges()
    {
        var chart = Build(300m, -100m);
        var bar = chart.Bars[0];

        Assert.Equal(0, chart.Ticks[0].Position, 6);
        Assert.Equal(1, chart.Ticks[^1].Position, 6);
        var zero = Assert.Single(chart.Ticks, t => t.Label == Format.FormatWholeMoney(0m));
        Assert.Equal(bar.Top, zero.Position, 6);
    }

    [Fact]
    public void TheHighestBar_ReachesTheTopGridline_WhenItIsARoundNumber()
    {
        var chart = Build(300m, 100m);

        Assert.Equal(1.0, chart.Bars[0].Up, 6);
        Assert.Equal(1.0 / 3, chart.Bars[1].Up, 6);
    }

    [Fact]
    public void AnAmountBetweenGridlines_StopsShortOfTheNextOne()
    {
        // 130 is not on the axis (steps of 50): the plot goes up to 150, so the bar is 130/150 of it.
        var chart = Build(130m, 30m);

        Assert.Equal(Format.FormatWholeMoney(150m), chart.Ticks[0].Label);
        Assert.Equal(130.0 / 150, chart.Bars[0].Up, 6);
    }

    [Fact]
    public void AChartThatNeverGoesNegative_SpendsNoRoomBelowZero()
    {
        var chart = Build(80m, 40m);

        Assert.Equal(0, chart.Bars[0].Bottom, 6);
        Assert.Equal(Format.FormatWholeMoney(0m), chart.Ticks[^1].Label);
        Assert.Equal(1, chart.Ticks[^1].Position, 6);
    }

    [Fact]
    public void AChartOfNothing_StillHasAnAxis()
    {
        var chart = Build(0m, 0m);

        Assert.True(chart.HasData);
        Assert.Equal(Format.FormatWholeMoney(0m), chart.Ticks[^1].Label);
        Assert.All(chart.Bars, b => Assert.Equal(0, b.Up + b.Down));
    }

    [Fact]
    public void ASmallChart_AsksForFewerGridlines()
    {
        var values = new[] { 1900m, -700m };
        var small = SignedBarChart.Build(["a", "b"], values, Format, showLabels: false, ticks: 2);

        Assert.True(small.Ticks.Count < Build(values).Ticks.Count);
        Assert.True(small.Ticks.Count >= 3);
    }

    [Fact]
    public void TheAxisFollowsTheUsersCurrencyFormat()
    {
        var dollars = new ValueFormatter(FormatSettings.Default with { CurrencySymbol = "$" });
        var chart = SignedBarChart.Build(["a"], [500m], dollars);

        Assert.All(chart.Ticks, t => Assert.Contains("$", t.Label));
    }
}
