using System.Globalization;

namespace Saldo.Core.Tests;

public class WeeksTests
{
    private static IEnumerable<DateOnly> Days(DateOnly from, DateOnly to)
    {
        for (var day = from; day <= to; day = day.AddDays(1))
        {
            yield return day;
        }
    }

    public static IEnumerable<object[]> FirstDays => Weeks.FirstDays.Select(d => new object[] { d });

    [Theory]
    [MemberData(nameof(FirstDays))]
    public void A_week_starts_on_the_first_day_and_holds_the_date(DayOfWeek firstDay)
    {
        foreach (var day in Days(new DateOnly(2024, 12, 1), new DateOnly(2027, 1, 31)))
        {
            var (from, to) = Weeks.Of(day, firstDay);

            Assert.Equal(firstDay, from.DayOfWeek);
            Assert.Equal(from.AddDays(6), to);
            Assert.InRange(day, from, to);
        }
    }

    [Theory]
    [InlineData(DayOfWeek.Monday, "2026-11-16")]
    [InlineData(DayOfWeek.Sunday, "2026-11-15")]
    [InlineData(DayOfWeek.Saturday, "2026-11-21")]
    [InlineData(DayOfWeek.Friday, "2026-11-20")]
    public void The_week_of_Saturday_21_November_2026(DayOfWeek firstDay, string start)
    {
        Assert.Equal(DateOnly.Parse(start, CultureInfo.InvariantCulture), Weeks.StartOf(new DateOnly(2026, 11, 21), firstDay));
    }

    [Fact]
    public void From_Monday_the_numbers_are_ISO_8601()
    {
        foreach (var day in Days(new DateOnly(2019, 12, 1), new DateOnly(2032, 1, 31)))
        {
            var time = day.ToDateTime(TimeOnly.MinValue);
            Assert.Equal((ISOWeek.GetYear(time), ISOWeek.GetWeekOfYear(time)), Weeks.Number(day, DayOfWeek.Monday));
        }
    }

    [Theory]
    [MemberData(nameof(FirstDays))]
    public void A_week_number_gives_back_the_same_week(DayOfWeek firstDay)
    {
        foreach (var day in Days(new DateOnly(2019, 12, 1), new DateOnly(2032, 1, 31)))
        {
            var (year, week) = Weeks.Number(day, firstDay);

            Assert.Equal(Weeks.Of(day, firstDay), Weeks.Span(year, week, firstDay));
        }
    }

    [Theory]
    [MemberData(nameof(FirstDays))]
    public void Weeks_count_up_by_one_and_start_again_at_one(DayOfWeek firstDay)
    {
        var previous = Weeks.Number(new DateOnly(2019, 12, 2), firstDay);
        for (var start = Weeks.StartOf(new DateOnly(2019, 12, 9), firstDay); start.Year < 2032; start = start.AddDays(7))
        {
            var (year, week) = Weeks.Number(start, firstDay);
            if (year == previous.Year)
            {
                Assert.Equal(previous.Week + 1, week);
            }
            else
            {
                Assert.Equal((previous.Year + 1, 1), (year, week));
                Assert.InRange(previous.Week, 52, 53);
            }

            previous = (year, week);
        }
    }

    [Theory]
    [InlineData(DayOfWeek.Sunday)]
    [InlineData(DayOfWeek.Saturday)]
    [InlineData(DayOfWeek.Friday)]
    public void Away_from_Monday_week_1_is_the_week_with_1_January(DayOfWeek firstDay)
    {
        for (var year = 2000; year <= 2040; year++)
        {
            var newYear = new DateOnly(year, 1, 1);
            Assert.Equal((year, 1), Weeks.Number(newYear, firstDay));

            // And the days before it in that week, still in December, count in the new year too.
            Assert.Equal((year, 1), Weeks.Number(Weeks.StartOf(newYear, firstDay), firstDay));
        }
    }

    [Theory]
    // 1 January 2026 is a Thursday.
    [InlineData(DayOfWeek.Sunday, "2025-12-27", 2025, 52)]
    [InlineData(DayOfWeek.Sunday, "2025-12-28", 2026, 1)]
    [InlineData(DayOfWeek.Sunday, "2026-01-03", 2026, 1)]
    [InlineData(DayOfWeek.Sunday, "2026-01-04", 2026, 2)]
    [InlineData(DayOfWeek.Sunday, "2026-12-26", 2026, 52)]
    [InlineData(DayOfWeek.Sunday, "2026-12-27", 2027, 1)]
    [InlineData(DayOfWeek.Sunday, "2026-12-31", 2027, 1)]
    [InlineData(DayOfWeek.Saturday, "2025-12-26", 2025, 52)]
    [InlineData(DayOfWeek.Saturday, "2025-12-27", 2026, 1)]
    [InlineData(DayOfWeek.Saturday, "2026-01-03", 2026, 2)]
    [InlineData(DayOfWeek.Monday, "2025-12-29", 2026, 1)]
    [InlineData(DayOfWeek.Monday, "2027-01-01", 2026, 53)]
    // 2028 is a leap year starting on a Saturday: from Sunday, 31 December is already 2029's week 1.
    [InlineData(DayOfWeek.Sunday, "2028-12-30", 2028, 53)]
    [InlineData(DayOfWeek.Sunday, "2028-12-31", 2029, 1)]
    public void Weeks_around_New_Year(DayOfWeek firstDay, string date, int year, int week)
    {
        Assert.Equal((year, week), Weeks.Number(DateOnly.Parse(date, CultureInfo.InvariantCulture), firstDay));
    }

    [Fact]
    public void Only_the_days_a_region_starts_on_are_offered()
    {
        Assert.Equal([DayOfWeek.Monday, DayOfWeek.Sunday, DayOfWeek.Saturday, DayOfWeek.Friday], Weeks.FirstDays);

        // Every region's own first day is one of them.
        Assert.All(
            CultureInfo.GetCultures(CultureTypes.SpecificCultures),
            culture => Assert.True(Weeks.IsOffered(culture.DateTimeFormat.FirstDayOfWeek), culture.Name));
    }
}
