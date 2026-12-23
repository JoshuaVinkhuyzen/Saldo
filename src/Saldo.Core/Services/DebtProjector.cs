using Saldo.Core.Dtos;

namespace Saldo.Core.Services;

/// <summary>
/// Runs a debt forward month by month from today: each month the interest is added at
/// (1 + r)^(1/12) − 1 (<see cref="YearlyRate"/>), as <see cref="PortfolioProjector"/> grows a
/// portfolio, and the repayment is taken off. Pure arithmetic, so the page can redraw as a number
/// is typed. An estimate: rates change, and so do repayments.
/// </summary>
public static class DebtProjector
{
    /// <summary>How far ahead a projection runs before it gives up: longer than any mortgage.</summary>
    public const int MaximumYears = 50;

    public static DebtProjection Project(DateOnly start, decimal owed, decimal monthlyRepayment, YearlyRate rate)
    {
        var monthly = rate.Monthly;
        var points = new List<OwedPoint> { new(start, Math.Max(owed, 0m)) };
        if (owed <= 0m)
        {
            return new DebtProjection(points, PayoffStatus.PaidOff, start, 0, 0m, 0m);
        }

        var interestNow = Money.Round((decimal)((double)owed * monthly));

        // A repayment that does not beat the interest never brings it down: no line that never ends.
        if (monthlyRepayment <= interestNow || monthlyRepayment <= 0m)
        {
            return new DebtProjection(points, PayoffStatus.Never, null, 0, 0m, interestNow);
        }

        decimal interest = 0m;
        var balance = owed;
        for (var month = 1; month <= MaximumYears * 12; month++)
        {
            // Interest is a ratio of money, worked in double and rounded back to cents, as lenders do.
            var added = Money.Round((decimal)((double)balance * monthly));
            interest += added;
            balance = Math.Max(balance + added - monthlyRepayment, 0m);
            var date = start.AddMonths(month);
            points.Add(new OwedPoint(date, balance));
            if (balance == 0m)
            {
                return new DebtProjection(points, PayoffStatus.Projected, date, month, interest, interestNow);
            }
        }

        return new DebtProjection(points, PayoffStatus.TooLong, null, MaximumYears * 12, interest, interestNow);
    }

    /// <summary>
    /// Several debts' projections added up month by month, each at its own rate and repayment. Paid
    /// off when the last of them is; never, when any of them never is.
    /// </summary>
    public static DebtProjection Combine(IReadOnlyList<DebtProjection> projections)
    {
        if (projections.Count == 1)
        {
            return projections[0];
        }

        var start = projections.Count == 0 ? default : projections[0].Points[0].Date;
        var interestNow = projections.Sum(p => p.MonthlyInterestNow);
        var owing = projections.Where(p => p.Status != PayoffStatus.PaidOff).ToList();
        if (owing.Count == 0)
        {
            return new DebtProjection([new OwedPoint(start, 0m)], PayoffStatus.PaidOff, start, 0, 0m, interestNow);
        }

        if (owing.Any(p => p.Status == PayoffStatus.Never))
        {
            return new DebtProjection(
                [new OwedPoint(start, projections.Sum(p => p.Points[0].Owed))], PayoffStatus.Never, null, 0, 0m, interestNow);
        }

        var months = owing.Max(p => p.Points.Count - 1);
        var points = Enumerable.Range(0, months + 1)
            .Select(m => new OwedPoint(start.AddMonths(m), projections.Sum(p => m < p.Points.Count ? p.Points[m].Owed : 0m)))
            .ToList();
        var tooLong = owing.Any(p => p.Status == PayoffStatus.TooLong);
        return new DebtProjection(
            points,
            tooLong ? PayoffStatus.TooLong : PayoffStatus.Projected,
            tooLong ? null : start.AddMonths(months),
            months,
            owing.Sum(p => p.InterestToPay),
            interestNow);
    }
}
