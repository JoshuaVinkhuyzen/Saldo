using Saldo.Core.Dtos;
using Saldo.Core.Services;

namespace Saldo.Core.Tests;

public class DebtProjectorTests
{
    private static readonly DateOnly Today = new(2026, 6, 15);

    [Fact]
    public void WithoutInterest_TheDebtFallsByTheRepayment_AndIsPaidOffWhenItRunsOut()
    {
        var projection = DebtProjector.Project(Today, 1_000m, 300m, new YearlyRate(0m));

        Assert.Equal(PayoffStatus.Projected, projection.Status);
        Assert.Equal([1_000m, 700m, 400m, 100m, 0m], projection.Points.Select(p => p.Owed));
        Assert.Equal(Today.AddMonths(4), projection.PayoffDate);
        Assert.Equal(4, projection.Months);
        Assert.Equal(0m, projection.InterestToPay);
    }

    [Fact]
    public void Interest_CompoundsMonthly_SoAYearAddsTheYearlyRate()
    {
        // Twelve months at (1 + 12 %)^(1/12) with a repayment of nothing would be 12 % exactly;
        // the first month's interest is what a repayment must beat.
        var rate = new YearlyRate(12m);
        Assert.Equal(1.12, Math.Pow(1 + rate.Monthly, 12), 10);

        var projection = DebtProjector.Project(Today, 10_000m, 1_000m, rate);

        Assert.Equal(Core.Money.Round(10_000m * (decimal)rate.Monthly), projection.MonthlyInterestNow);
        Assert.Equal(94.89m, projection.MonthlyInterestNow);
        Assert.Equal(PayoffStatus.Projected, projection.Status);
        Assert.Equal(11, projection.Months);
        Assert.InRange(projection.InterestToPay, 500m, 600m);

        // What was repaid covers the debt and its interest, to the cent.
        var repaid = 1_000m * (projection.Months - 1) + LastPayment(projection, rate);
        Assert.Equal(10_000m + projection.InterestToPay, repaid);
    }

    private static decimal LastPayment(DebtProjection projection, YearlyRate rate)
    {
        var before = projection.Points[^2].Owed;
        return before + Core.Money.Round(before * (decimal)rate.Monthly);
    }

    [Fact]
    public void ARepaymentThatDoesNotCoverTheInterest_NeverPaysItOff_AndDrawsNoLine()
    {
        var projection = DebtProjector.Project(Today, 10_000m, 90m, new YearlyRate(12m));

        Assert.Equal(PayoffStatus.Never, projection.Status);
        Assert.Null(projection.PayoffDate);
        Assert.Single(projection.Points);
        Assert.Equal(94.89m, projection.MonthlyInterestNow);

        Assert.Equal(PayoffStatus.Never, DebtProjector.Project(Today, 500m, 0m, new YearlyRate(0m)).Status);
    }

    [Fact]
    public void ARepaymentJustAboveTheInterest_FallsTooSlowlyToEndWithinFiftyYears()
    {
        var projection = DebtProjector.Project(Today, 10_000m, 95m, new YearlyRate(12m));

        Assert.Equal(PayoffStatus.TooLong, projection.Status);
        Assert.Null(projection.PayoffDate);
        Assert.True(projection.Points[^1].Owed < 10_000m);
    }

    [Fact]
    public void PayingMore_PaysItOffSooner_WithLessInterest()
    {
        var rate = new YearlyRate(5m);
        var now = DebtProjector.Project(Today, 20_000m, 400m, rate);
        var more = DebtProjector.Project(Today, 20_000m, 500m, rate);

        Assert.True(more.PayoffDate < now.PayoffDate);
        Assert.True(more.InterestToPay < now.InterestToPay);
    }

    [Fact]
    public void NothingOwed_IsPaidOffToday()
    {
        var projection = DebtProjector.Project(Today, 0m, 100m, new YearlyRate(5m));

        Assert.Equal(PayoffStatus.PaidOff, projection.Status);
        Assert.Equal(Today, projection.PayoffDate);
    }

    [Fact]
    public void Combined_AddsUpMonthByMonth_AndEndsWithTheLastDebt()
    {
        var a = DebtProjector.Project(Today, 1_000m, 500m, new YearlyRate(0m));
        var b = DebtProjector.Project(Today, 3_000m, 500m, new YearlyRate(0m));
        var paidOff = DebtProjector.Project(Today, 0m, 100m, new YearlyRate(0m));

        var all = DebtProjector.Combine([a, b, paidOff]);

        Assert.Equal(PayoffStatus.Projected, all.Status);
        Assert.Equal([4_000m, 3_000m, 2_000m, 1_500m, 1_000m, 500m, 0m], all.Points.Select(p => p.Owed));
        Assert.Equal(Today.AddMonths(6), all.PayoffDate);

        var never = DebtProjector.Project(Today, 1_000m, 0m, new YearlyRate(0m));
        Assert.Equal(PayoffStatus.Never, DebtProjector.Combine([a, never]).Status);
    }

    [Fact]
    public void ARate_IsCheckedForADebt_BetweenZeroAndThirty()
    {
        Assert.Null(YearlyRate.CheckedDebtRate(null));
        Assert.Equal(4.13m, YearlyRate.CheckedDebtRate(4.125m));
        Assert.Throws<UserErrorException>(() => YearlyRate.CheckedDebtRate(30.5m));
        Assert.Throws<UserErrorException>(() => YearlyRate.CheckedDebtRate(-0.1m));
    }
}
