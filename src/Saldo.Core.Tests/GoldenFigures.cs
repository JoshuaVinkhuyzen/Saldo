namespace Saldo.Core.Tests;

/// <summary>
/// What the pages show for each golden database as of <see cref="GoldenDatabaseTests.AsOf"/>,
/// after the update. Taken once from the services and checked by hand against the fixture
/// (0.2.0's running total: 51,330.00 in less 28,959.29 out, the opening balance left out, the
/// entry dated 2027 not yet counted; 0.1.0's is 12.345 lower, its three-decimal entry not yet
/// rounded by the first start).
/// <para>
/// A change here means old data shows differently after an update. That may be meant (a fix in
/// how a figure is worked out), but it is never a side effect: say why in the commit.
/// </para>
/// </summary>
internal sealed record GoldenFigures(decimal RunningTotal, decimal AverageMonth, decimal FundTarget, (string, decimal, decimal)[] Holdings, (string, decimal)[] Debts)
{
    private static readonly (string, decimal, decimal)[] SameHoldings =
    [
        ("Investment", 300m, 310m),
        ("Investment › Broker B", 2500m, 2575m),
        ("Investment › Index fund", 7080m, 7510.80m),
        ("Pension › Employer scheme", 750m, 19170.10m),
    ];

    private static readonly (string, decimal)[] Debts030 =
    [
        ("Car loan", 6760.15m),
        ("Credit card", 0m),
        ("Student loan", 16700.40m),
    ];

    public static GoldenFigures For(string version) => version switch
    {
        "0.1.0" => new(22358.365m, 1343.32m, 12089.91m, SameHoldings, []),
        "0.2.0" => new(22370.71m, 1342.30m, 12080.66m, SameHoldings, []),
        "0.3.0" => new(18925.71m, 1756.88m, 15811.91m, SameHoldings, Debts030),
        "0.4.0" => new(18925.71m, 1756.88m, 15811.91m, SameHoldings, Debts030),

        // From the balance check of 18,025.50 on 2026-07-31: August to October's entries (Rent put
        // back to 1,150 on this device, Pay kept at the other device's 3,210) and November's five
        // imported ones (-156.55) take it to 20,995.30.
        "0.5.0" or "0.6.0" => new(20995.30m, 1773.05m, 15957.44m, SameHoldings, Debts030),

        // From the balance check of 17,796.00 on 2026-10-31, less November's five imported entries
        // (156.55); one more expense than 0.6.0's in the year (46.00), and Broker B valued at 2,610.
        "1.0.0" => new(17639.45m, 1776.88m, 15991.94m,
            [SameHoldings[0], ("Investment › Broker B", 2500m, 2610m), SameHoldings[2], SameHoldings[3]], Debts030),
        _ => throw new ArgumentOutOfRangeException(nameof(version), version, "No golden figures for that version."),
    };
}
