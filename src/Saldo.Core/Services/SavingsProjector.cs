using Saldo.Core.Dtos;

namespace Saldo.Core.Services;

/// <summary>
/// When the emergency fund is reached, at this pace: the guess at what is saved, run forward month
/// by month from today, each month earning the savings rate (<see cref="YearlyRate"/>, as debts and
/// portfolios do) and gaining the average monthly left over. Pure arithmetic. An estimate, and
/// every screen says so: rates change, and so does what is left over.
/// </summary>
/// <remarks>
/// Saldo never adds this interest to what is saved itself. Interest actually received is entered
/// in the Ledger as income, so the running total stays exactly what the Ledger says; the rate is
/// only for looking ahead.
/// </remarks>
public static class SavingsProjector
{
    /// <summary>How far ahead it looks before it says "not within 50 years", as <see cref="DebtProjector"/> does.</summary>
    public const int MaximumYears = DebtProjector.MaximumYears;

    /// <summary>
    /// When <paramref name="saved"/>, growing at <paramref name="rate"/> (none: zero) and by
    /// <paramref name="monthlyLeftOver"/> a month, first holds <paramref name="target"/>.
    /// </summary>
    public static SavingsProjection ToTarget(DateOnly today, decimal saved, decimal target, decimal monthlyLeftOver, YearlyRate? rate)
    {
        var yearlyInterest = rate is { } r && saved > 0m ? Money.Round(saved * r.Percent / 100m) : 0m;
        if (saved >= target)
        {
            return new SavingsProjection(SavingsPace.AlreadyReached, null, 0, yearlyInterest);
        }

        var monthly = rate?.Monthly ?? 0d;
        var balance = saved;
        for (var month = 1; month <= MaximumYears * 12; month++)
        {
            // Interest only on money there is: a balance below zero earns nothing (and costs nothing here).
            var earned = balance > 0m ? Money.Round((decimal)((double)balance * monthly)) : 0m;
            var next = balance + earned + monthlyLeftOver;

            // Not getting anywhere: neither the left over nor the interest moves it up.
            if (next <= balance)
            {
                return new SavingsProjection(SavingsPace.NotGrowing, null, 0, yearlyInterest);
            }

            balance = next;
            if (balance >= target)
            {
                return new SavingsProjection(SavingsPace.Reached, today.AddMonths(month), month, yearlyInterest);
            }
        }

        return new SavingsProjection(SavingsPace.TooLong, null, MaximumYears * 12, yearlyInterest);
    }
}
