namespace Saldo.Core.Analytics;

/// <summary>
/// The one place the running total is added up (0.5.0): the Ledger's line, the emergency fund's
/// guess at what is saved, and a balance check's "Saldo counted" all come from here, so they agree.
/// <list type="number">
/// <item>The <b>starting balance</b> joins on its own date, before that day's entries. Entries before
/// it still count, as they always did.</item>
/// <item>Each day's <b>entries</b> (cash flow only, signed) are added.</item>
/// <item>A <b>balance check</b> on that day then <i>is</i> the total: what Saldo had counted is kept on
/// the point (<see cref="CheckMark"/>), and the next day counts on from the check. A check includes
/// its own day, as a debt's balance update does.</item>
/// </list>
/// Nothing here knows about today: the callers leave out what lies ahead.
/// </summary>
public static class RunningTotal
{
    /// <summary>One point per day that has anything on it, oldest first, each the day's closing total.</summary>
    /// <param name="entries">Signed amounts (income positive), in any order.</param>
    /// <param name="start">The starting balance, if there is one.</param>
    /// <param name="checks">The balance checks, at most one per day (should two share a day, the last given counts).</param>
    public static List<CumulativePoint> Points(
        IEnumerable<(DateOnly Date, decimal Amount)> entries,
        (DateOnly Date, decimal Amount)? start,
        IEnumerable<(DateOnly Date, decimal Amount)> checks)
    {
        var perDay = new SortedDictionary<DateOnly, decimal>();
        foreach (var (date, amount) in entries)
        {
            perDay[date] = perDay.GetValueOrDefault(date) + amount;
        }

        var checkOn = new Dictionary<DateOnly, decimal>();
        foreach (var (date, amount) in checks)
        {
            checkOn[date] = amount;
            perDay.TryAdd(date, 0m);
        }

        if (start is { } s)
        {
            perDay.TryAdd(s.Date, 0m);
        }

        var running = 0m;
        var points = new List<CumulativePoint>(perDay.Count);
        foreach (var (date, flow) in perDay)
        {
            if (start is { } begins && begins.Date == date)
            {
                running += begins.Amount;
            }

            running += flow;
            if (checkOn.TryGetValue(date, out var checkAmount))
            {
                points.Add(new CumulativePoint(date, checkAmount) { Check = new CheckMark(running, checkAmount) });
                running = checkAmount;
            }
            else
            {
                points.Add(new CumulativePoint(date, running));
            }
        }

        return points;
    }

    /// <summary>The total at the end of <paramref name="day"/>: the last point on or before it, or zero before the first.</summary>
    public static decimal At(IReadOnlyList<CumulativePoint> points, DateOnly day)
    {
        var total = 0m;
        foreach (var point in points)
        {
            if (point.Date > day)
            {
                break;
            }

            total = point.Running;
        }

        return total;
    }
}
