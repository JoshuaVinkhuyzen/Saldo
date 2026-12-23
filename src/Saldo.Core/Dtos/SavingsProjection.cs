namespace Saldo.Core.Dtos;

/// <summary>How the guess at what is saved gets to the emergency fund's target. See <see cref="Services.SavingsProjector"/>.</summary>
public enum SavingsPace
{
    /// <summary>The target is already held: nothing to say about when.</summary>
    AlreadyReached,

    /// <summary>Reached in <see cref="SavingsProjection.Months"/>, on <see cref="SavingsProjection.ReachedOn"/>.</summary>
    Reached,

    /// <summary>Getting there, but not within <see cref="Services.SavingsProjector.MaximumYears"/> years.</summary>
    TooLong,

    /// <summary>Nothing is left over each month and the interest alone does not move it: it never gets there.</summary>
    NotGrowing,
}

/// <param name="Pace">Which case it is; each is worded differently.</param>
/// <param name="ReachedOn">The month the target is reached in, when it is.</param>
/// <param name="Months">How many months from today that is.</param>
/// <param name="YearlyInterest">What the rate earns on what is saved now in a year, in cents; zero without a rate.</param>
public sealed record SavingsProjection(SavingsPace Pace, DateOnly? ReachedOn, int Months, decimal YearlyInterest);
