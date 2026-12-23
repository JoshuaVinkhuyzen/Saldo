using System.Globalization;
using System.IO.Compression;

namespace Saldo.Core.Rates;

/// <summary>
/// The European Central Bank's table of euro reference rates, as far as it is needed: the bank
/// publishes a zip with one CSV, a header row of currency codes and a row per working day since
/// 1999, each figure being what one euro was worth ("N/A" where there was no rate).
/// </summary>
public sealed class RateTable
{
    /// <summary>
    /// How far back a rate may lie from the day asked for. The longest gap between two working days
    /// (Easter, Christmas) is under a week; a currency silent for longer is no longer published.
    /// </summary>
    public const int MaxGapDays = 10;

    /// <summary>The table is about 2 MB unpacked; anything far beyond that is not the table.</summary>
    private const long MaxUnpackedBytes = 32 * 1024 * 1024;

    // By day: what one euro was worth in each of the currencies asked for, null without a rate.
    private readonly Dictionary<DateOnly, decimal?[]> _days = [];
    private readonly List<string> _codes;

    private RateTable(IEnumerable<string> codes) => _codes = codes.Select(c => c.ToUpperInvariant()).Distinct().ToList();

    /// <summary>The newest day in the table.</summary>
    public DateOnly Newest { get; private set; }

    /// <summary>Reads the rates of <paramref name="codes"/>. Throws <see cref="InvalidDataException"/> when the file is not the table.</summary>
    public static RateTable Load(string zipPath, IEnumerable<string> codes)
    {
        var table = new RateTable(codes);
        using var zip = ZipFile.OpenRead(zipPath);
        var entry = zip.Entries.FirstOrDefault(e => e.Name.EndsWith(".csv", StringComparison.OrdinalIgnoreCase));
        if (entry is null || entry.Length > MaxUnpackedBytes)
        {
            throw new InvalidDataException("The file is not the table of rates.");
        }

        using var reader = new StreamReader(entry.Open());
        var header = (reader.ReadLine() ?? string.Empty).Split(',').Select(h => h.Trim()).ToArray();
        if (header[0] != "Date" || !header.Contains("USD"))
        {
            throw new InvalidDataException("The file is not the table of rates.");
        }

        var columns = table._codes.Select(c => c == "EUR" ? 0 : Array.IndexOf(header, c)).ToArray();
        while (reader.ReadLine() is { } line)
        {
            var cells = line.Split(',');
            if (DateOnly.TryParseExact(cells[0].Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
            {
                table._days[day] = columns.Select(at => at == 0 ? 1m : Parse(cells, at)).ToArray();
                table.Newest = day > table.Newest ? day : table.Newest;
            }
        }

        return table._days.Count > 0 ? table : throw new InvalidDataException("The rates have no days in them.");
    }

    private static decimal? Parse(string[] cells, int at) =>
        at > 0
        && at < cells.Length
        && decimal.TryParse(cells[at].Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var rate)
        && rate > 0m
            ? rate
            : null;

    /// <summary>
    /// What one <paramref name="from"/> was worth in <paramref name="to"/> on the last day up to
    /// <paramref name="date"/> that has both, at most <see cref="MaxGapDays"/> earlier; null when none has.
    /// </summary>
    public (decimal Rate, DateOnly Date)? Find(string from, string to, DateOnly date)
    {
        var (one, other) = (_codes.IndexOf(from.ToUpperInvariant()), _codes.IndexOf(to.ToUpperInvariant()));
        for (var back = 0; back <= MaxGapDays; back++)
        {
            var day = date.AddDays(-back);
            if (_days.TryGetValue(day, out var rates) && rates[one] is { } perEuro && rates[other] is { } wanted)
            {
                return (wanted / perEuro, day);
            }
        }

        return null;
    }
}
