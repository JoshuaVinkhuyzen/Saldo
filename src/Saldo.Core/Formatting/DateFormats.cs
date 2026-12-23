namespace Saldo.Core.Formatting;

public static class DateFormats
{
    /// <summary>
    /// The date formats the user can pick: the common orders of day, month and year with their
    /// usual separators. The formatter itself accepts any pattern.
    /// </summary>
    public static IReadOnlyList<string> Supported { get; } =
    [
        "yyyy-MM-dd",
        "dd-MM-yyyy",
        "dd/MM/yyyy",
        "dd.MM.yyyy",
        "d/M/yyyy",
        "d.M.yyyy",
        "M/d/yyyy",
        "yyyy/MM/dd",
    ];

    public static bool IsSupported(string pattern) => Supported.Contains(pattern);

    /// <summary>
    /// The supported pattern closest to a region's short date pattern: the same order of day,
    /// month and year, and the same separator when one with that order has it. "d-M-yyyy"
    /// (Dutch) gives "dd-MM-yyyy"; an order nobody offers gives the ISO pattern.
    /// </summary>
    public static string Nearest(string? regionPattern)
    {
        if (string.IsNullOrWhiteSpace(regionPattern))
        {
            return Supported[0];
        }

        if (IsSupported(regionPattern))
        {
            return regionPattern;
        }

        static string Order(string pattern) =>
            new(pattern.Where(c => c is 'd' or 'M' or 'y').Select(char.ToLowerInvariant).Distinct().ToArray());

        static char Separator(string pattern) => pattern.FirstOrDefault(c => c is '-' or '/' or '.');

        var order = Order(regionPattern);
        var sameOrder = Supported.Where(o => Order(o) == order).ToList();

        return sameOrder.FirstOrDefault(o => Separator(o) == Separator(regionPattern))
               ?? sameOrder.FirstOrDefault()
               ?? Supported[0];
    }
}
