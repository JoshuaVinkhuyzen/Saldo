namespace Saldo.Core;

/// <summary>
/// Weeks that start on the user's first day of the week (<see cref="Formatting.FormatSettings.FirstDayOfWeek"/>),
/// and how they are numbered. The Ledger's Week period and Analytics' week columns both come from here.
/// <list type="bullet">
/// <item>From <b>Monday</b> the numbering is ISO-8601: week 1 is the week with the year's first
/// Thursday, so it can start in late December, and a week belongs to the year of its Thursday.</item>
/// <item>From any <b>other day</b> it is the convention of the regions that start there (the United
/// States, much of Asia and the Middle East): week 1 is the week with 1 January, and a week
/// belongs to the year of its last day.</item>
/// </list>
/// Both are one rule: a week belongs to the year of one of its days (the fourth from Monday, the
/// seventh otherwise), and week 1 is the first week that year owns. So a week that crosses New
/// Year has one number, never two.
/// </summary>
public static class Weeks
{
    /// <summary>
    /// The days a week may start on: every day a region starts its week on (Monday, Sunday,
    /// Saturday, and Friday in the Maldives). The others are never used by anyone.
    /// </summary>
    public static IReadOnlyList<DayOfWeek> FirstDays { get; } =
        [DayOfWeek.Monday, DayOfWeek.Sunday, DayOfWeek.Saturday, DayOfWeek.Friday];

    public static bool IsOffered(DayOfWeek day) => FirstDays.Contains(day);

    /// <summary>The first day of the week holding <paramref name="date"/>.</summary>
    public static DateOnly StartOf(DateOnly date, DayOfWeek firstDay) =>
        date.AddDays(-(((int)date.DayOfWeek - (int)firstDay + 7) % 7));

    /// <summary>The whole week holding <paramref name="date"/>, first day to last.</summary>
    public static (DateOnly From, DateOnly To) Of(DateOnly date, DayOfWeek firstDay)
    {
        var start = StartOf(date, firstDay);
        return (start, start.AddDays(6));
    }

    /// <summary>The year a week counts in and its number there: (2027, 1) for 28 December 2026 to 3 January 2027.</summary>
    public static (int Year, int Week) Number(DateOnly date, DayOfWeek firstDay)
    {
        var start = StartOf(date, firstDay);
        var year = start.AddDays(OwnerDay(firstDay)).Year;
        return (year, (start.DayNumber - FirstWeekStart(year, firstDay).DayNumber) / 7 + 1);
    }

    /// <summary>The whole of week <paramref name="week"/> of <paramref name="year"/>, which may reach into the next or the previous year.</summary>
    public static (DateOnly From, DateOnly To) Span(int year, int week, DayOfWeek firstDay)
    {
        var start = FirstWeekStart(year, firstDay).AddDays((week - 1) * 7);
        return (start, start.AddDays(6));
    }

    /// <summary>Which day of a week (0 is its first) decides the year it belongs to.</summary>
    private static int OwnerDay(DayOfWeek firstDay) => firstDay == DayOfWeek.Monday ? 3 : 6;

    /// <summary>The first day of week 1: the week whose owning day is the year's earliest such day.</summary>
    private static DateOnly FirstWeekStart(int year, DayOfWeek firstDay) =>
        StartOf(new DateOnly(year, 1, 1).AddDays(6 - OwnerDay(firstDay)), firstDay);
}
