using Saldo.Core.Entities;

namespace Saldo.Core.Dtos;

/// <summary>
/// Saldo's guess at what the user has saved: the Ledger's running total as of <see cref="AsOf"/>.
/// Saldo is never told a balance, so this is only what the Ledger adds up to, and every screen
/// that shows it calls it a guess.
/// </summary>
/// <remarks>
/// It is the starting balance, if one was given, plus everything that came in minus everything
/// that went out, up to today; or, once the user has told Saldo a balance check, that check plus
/// what came in and went out after it. Entries dated ahead are not counted until their day, and opening
/// balances of holdings are left out, as they are from the running total. Money paid into
/// Investment or Pension is an expense, so it has already left the guess: what is left is money
/// neither spent nor invested. Interest on savings is never added by Saldo: interest received is
/// an entry like any other.
/// </remarks>
public sealed record SavedEstimate
{
    /// <summary>
    /// The guess: from the latest balance check, its amount plus what came in and went out since;
    /// otherwise <see cref="FromEntries"/> plus the starting balance. Can be zero or negative when
    /// the Ledger lacks what came before it.
    /// </summary>
    public decimal Amount => LatestCheck is { } check ? check.Amount + check.SinceThen + check.RateMovement : FromEntries + (StartingAmount ?? 0m);

    /// <summary>The latest balance check on or before <see cref="AsOf"/>, which the guess counts on from; null when there is none.</summary>
    public CheckBasis? LatestCheck { get; init; }

    public bool HasCheck => LatestCheck is not null;

    /// <summary>What came in minus what went out, over every entry counted.</summary>
    public required decimal FromEntries { get; init; }

    /// <summary>The ledger's starting balance, or null when none was given (or it is dated ahead).</summary>
    public decimal? StartingAmount { get; init; }

    /// <summary>The starting balance's date, when there is one.</summary>
    public DateOnly? StartingDate { get; init; }

    /// <summary>The date of the first entry counted, or null when there is none yet.</summary>
    public required DateOnly? Since { get; init; }

    /// <summary>The day the guess is for: today.</summary>
    public required DateOnly AsOf { get; init; }

    /// <summary>False when the Ledger has no entry to guess from.</summary>
    public bool HasEntries => Since is not null;

    public bool HasStartingBalance => StartingAmount is not null;

    /// <summary>False when there is neither an entry, a starting balance nor a balance check: nothing to guess from.</summary>
    public bool HasAnything => HasEntries || HasStartingBalance || HasCheck;
}

/// <summary>
/// The balance check a guess counts from: what the user said they had on <see cref="Date"/>, and
/// what came in minus what went out after that day, up to today.
/// </summary>
public sealed record CheckBasis(DateOnly Date, decimal Amount, decimal SinceThen)
{
    /// <summary>What of it was given in another currency, or could have been: the check's places, or the plain total itself.</summary>
    public IReadOnlyList<IConvertedAmount> Parts { get; init; } = [];

    /// <summary>What money in other currencies gained or lost since then (<see cref="Rates.RateMovement"/>); zero until it is worked out.</summary>
    public decimal RateMovement { get; init; }
}

/// <summary>Where what is saved stands against what the fund should hold. See <see cref="FundStanding"/>.</summary>
public enum FundState
{
    /// <summary>The Ledger has no entries yet, and no starting balance: nothing to guess from.</summary>
    NoEntries,

    /// <summary>The guess is zero or below: the Ledger shows as much going out as came in, or more.</summary>
    NothingSaved,

    /// <summary>Something is saved, but there is no spending yet to set it against.</summary>
    NoSpending,

    /// <summary>Saved is less than the target.</summary>
    Short,

    /// <summary>Saved is the target or more.</summary>
    Reached,
}

/// <summary>
/// What is saved (a guess) set against what the emergency fund should hold. Worked out here, not in
/// a page, so every screen that shows it says the same.
/// </summary>
/// <param name="State">Which of the cases it is: each is worded differently.</param>
/// <param name="Saved">The guess at what is saved.</param>
/// <param name="Target">What the fund should hold.</param>
/// <param name="ToGo">What is still missing; zero once the target is reached.</param>
/// <param name="Spare">What is saved beyond the target; zero until it is reached.</param>
/// <param name="MonthsCovered">How many of the average months the guess would pay for; zero when nothing is saved.</param>
/// <param name="Share">Saved as a fraction of the target, 0 to 1 (never more, never less).</param>
public sealed record FundStanding(
    FundState State,
    decimal Saved,
    decimal Target,
    decimal ToGo,
    decimal Spare,
    decimal MonthsCovered,
    double Share)
{
    public static FundStanding Of(EmergencyFundResult fund, SavedEstimate saved)
    {
        var amount = saved.Amount;
        var target = fund.TargetAmount;

        var state = !saved.HasAnything ? FundState.NoEntries
            : amount <= 0m ? FundState.NothingSaved
            : target <= 0m ? FundState.NoSpending
            : amount >= target ? FundState.Reached
            : FundState.Short;

        var counts = state is FundState.Short or FundState.Reached;

        // From the target rather than the rounded monthly average, so the months and the share
        // never disagree (4 of 6 months is two thirds of the target, exactly).
        var monthsCovered = counts ? amount * fund.Months / target : 0m;
        var share = counts ? (double)Math.Min(amount / target, 1m) : 0d;

        return new FundStanding(
            state,
            amount,
            target,
            ToGo: state == FundState.Short ? target - amount : 0m,
            Spare: state == FundState.Reached ? amount - target : 0m,
            monthsCovered,
            share);
    }
}
