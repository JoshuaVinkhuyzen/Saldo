using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Saldo.Core.Data;
using Saldo.Core.Entities;
using Saldo.Core.Enums;
using Saldo.Core.Services;
using Microsoft.EntityFrameworkCore;

namespace Saldo.Core.Transfer;

/// <summary>How many rows of each kind an export holds.</summary>
public sealed record ExportSummary(int Entries, int Categories, int Subcategories, int Valuations, bool StartingBalance, int Settings)
{
    public int BalanceChecks { get; init; }
}

/// <summary>
/// Saldo's own export (0.5.0): everything the ledger holds, as one zip of CSV files, so Saldo never
/// holds data it cannot give back. One file per kind of row, every row with its Uid so Saldo knows
/// its own rows when they come back:
/// <list type="bullet">
/// <item><c>entries.csv</c>: every entry but the deleted ones</item>
/// <item><c>categories.csv</c> and <c>subcategories.csv</c>: archived ones too, with colour, role and a debt's rate</item>
/// <item><c>valuations.csv</c>: valuations and a debt's balance updates</item>
/// <item><c>starting-balance.csv</c>: none or one</item>
/// <item><c>balance-checks.csv</c>: the balance checks (format version 2, 0.5.0)</item>
/// <item><c>settings.csv</c>: the user's choices (<see cref="SettingIsCarried"/>)</item>
/// <item><c>saldo-export.json</c>: what made it, and the format's version</item>
/// <item><c>README.txt</c>: what each file is, for whoever opens the zip</item>
/// </list>
/// The CSV is UTF-8 with a byte-order mark, comma-separated, quoted as RFC 4180 says, with a header
/// row; dates are ISO (2026-11-22), times UTC to the tick (2026-11-22T10:15:00.0000000Z), amounts
/// plain with a dot (1234.5) and no grouping or symbol, true and false spelled out.
/// </summary>
public static class SaldoExport
{
    /// <summary>
    /// The format's version. A file of a later one is refused: it may hold what this Saldo can't keep.
    /// 2 (0.5.0) added <c>balance-checks.csv</c>; a version 1 file has none, and reads as before.
    /// 3 (after 0.6.0) added what an amount was given as, in another currency, to every kind of amount,
    /// and the places of a balance check.
    /// </summary>
    public const int FormatVersion = 3;

    public const string ManifestFile = "saldo-export.json";
    public const string FormatName = "saldo-export";
    public const string EntriesFile = "entries.csv";
    public const string CategoriesFile = "categories.csv";
    public const string SubcategoriesFile = "subcategories.csv";
    public const string ValuationsFile = "valuations.csv";
    public const string StartingBalanceFile = "starting-balance.csv";
    public const string BalanceChecksFile = "balance-checks.csv";
    public const string SettingsFile = "settings.csv";
    public const string ReadMeFile = "README.txt";

    internal static readonly string[] EntryColumns = ["Uid", "Date", "Type", "Amount", "CategoryUid", "Category", "SubcategoryUid", "Subcategory", "Description", "OneOff", "OpeningBalance", "CreatedUtc", "ModifiedUtc"];
    internal static readonly string[] CategoryColumns = ["Uid", "Name", "Role", "Color", "Archived", "CreatedUtc", "ModifiedUtc"];
    internal static readonly string[] SubcategoryColumns = ["Uid", "CategoryUid", "Category", "Name", "Archived", "YearlyRate", "CreatedUtc", "ModifiedUtc"];
    internal static readonly string[] ValuationColumns = ["Uid", "Date", "CategoryUid", "Category", "SubcategoryUid", "Subcategory", "Value", "Notes", "CreatedUtc", "ModifiedUtc"];
    internal static readonly string[] StartingBalanceColumns = ["Uid", "Date", "Amount", "ModifiedUtc"];
    internal static readonly string[] BalanceCheckColumns = ["Uid", "Date", "Amount", "CreatedUtc", "ModifiedUtc"];
    internal static readonly string[] SettingColumns = ["Key", "Value"];

    /// <summary>What an amount was given as, in another currency; both empty for one in the main currency. In every file with amounts since version 3.</summary>
    internal static readonly string[] OriginalColumns = ["OriginalAmount", "OriginalCurrency"];

    /// <summary>The places a balance check's money was in; empty for a plain total. Since version 3.</summary>
    internal const string PlacesColumn = "Places";

    private const string TimeFormat = "yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'";

    /// <summary>
    /// The settings an export carries, sync shares and an import can bring back: the user's own
    /// choices — the language, the formats, the fund's and Investments' choices, the Ledger's folded
    /// chart. Not what one device keeps about itself (the theme since 0.6.0, the screen's rotation,
    /// the setup, the guides seen), and never anything a cloud connection keeps.
    /// </summary>
    public static bool SettingIsCarried(string key) =>
        key is SettingKeys.Language
            or SettingKeys.EmergencyFundMonths or SettingKeys.EmergencyFundIncludeOneOffs
            or SettingKeys.SavingsRate or "Ledger.ChartCollapsed"
        || key.StartsWith("Format.", StringComparison.Ordinal)
        || key.StartsWith("Investments.", StringComparison.Ordinal);

    /// <summary>Whether the bytes are a zip with Saldo's manifest in it.</summary>
    public static bool IsExport(byte[] bytes)
    {
        if (bytes.Length < 4 || bytes[0] != 0x50 || bytes[1] != 0x4B)
        {
            return false;
        }

        try
        {
            using var zip = new ZipArchive(new MemoryStream(bytes, writable: false), ZipArchiveMode.Read);
            return zip.GetEntry(ManifestFile) is not null;
        }
        catch (InvalidDataException)
        {
            return false;
        }
    }

    // ---- writing ------------------------------------------------------------------------------

    /// <summary>Writes the whole ledger to <paramref name="path"/> as one zip, made whole or not at all.</summary>
    public static async Task<ExportSummary> WriteAsync(SaldoDbContext context, string path, string saldoVersion, DateTime nowUtc, CancellationToken ct = default)
    {
        var categories = await context.Categories.AsNoTracking().OrderBy(c => c.Id).ToListAsync(ct);
        var subcategories = await context.Subcategories.AsNoTracking().OrderBy(s => s.Id).ToListAsync(ct);
        var entries = await context.Entries.AsNoTracking().OrderBy(e => e.Id).ToListAsync(ct);
        var valuations = await context.PortfolioValuations.AsNoTracking().OrderBy(v => v.Id).ToListAsync(ct);
        var balances = await context.StartingBalances.AsNoTracking().OrderBy(b => b.Id).ToListAsync(ct);
        var checks = await context.BalanceChecks.AsNoTracking().OrderBy(c => c.Date).ToListAsync(ct);
        var settings = (await context.AppSettings.AsNoTracking().ToListAsync(ct))
            .Where(s => SettingIsCarried(s.Key))
            .OrderBy(s => s.Key, StringComparer.Ordinal)
            .ToList();

        var categoryById = categories.ToDictionary(c => c.Id);
        var subcategoryById = subcategories.ToDictionary(s => s.Id);

        var temporary = path + ".partial";
        if (File.Exists(temporary))
        {
            File.Delete(temporary);
        }

        await using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        using (var zip = new ZipArchive(file, ZipArchiveMode.Create))
        {
            Write(zip, CategoriesFile, CategoryColumns, categories.Select(c => new[]
            {
                Uid(c.Uid), c.Name, Role(c.PortfolioCategory), c.Color, Bool(c.IsArchived), Time(c.CreatedUtc), Time(c.ModifiedUtc),
            }));

            Write(zip, SubcategoriesFile, SubcategoryColumns, subcategories.Select(s => new[]
            {
                Uid(s.Uid), Uid(categoryById[s.CategoryId].Uid), categoryById[s.CategoryId].Name, s.Name, Bool(s.IsArchived),
                s.YearlyRate is { } rate ? Number(rate) : string.Empty, Time(s.CreatedUtc), Time(s.ModifiedUtc),
            }));

            Write(zip, EntriesFile, [.. EntryColumns, .. OriginalColumns], entries.Select(e =>
            {
                var category = categoryById[e.CategoryId];
                var subcategory = e.SubcategoryId is { } id ? subcategoryById[id] : null;
                return new[]
                {
                    Uid(e.Uid), Date(e.Date), e.Type.ToString(), Number(e.Amount), Uid(category.Uid), category.Name,
                    subcategory is null ? string.Empty : Uid(subcategory.Uid), subcategory?.Name ?? string.Empty,
                    e.Description ?? string.Empty, Bool(e.IsOneTimeBigExpense), Bool(e.IsOpeningBalance), Time(e.CreatedUtc), Time(e.ModifiedUtc), OriginalAmount(e), e.OriginalCurrency ?? string.Empty,
                };
            }));

            Write(zip, ValuationsFile, [.. ValuationColumns, .. OriginalColumns], valuations.Select(v =>
            {
                var category = categoryById[v.CategoryId];
                var subcategory = v.SubcategoryId is { } id ? subcategoryById[id] : null;
                return new[]
                {
                    Uid(v.Uid), Date(v.Date), Uid(category.Uid), category.Name, subcategory is null ? string.Empty : Uid(subcategory.Uid),
                    subcategory?.Name ?? string.Empty, Number(v.Value), v.Notes ?? string.Empty, Time(v.CreatedUtc), Time(v.ModifiedUtc), OriginalAmount(v), v.OriginalCurrency ?? string.Empty,
                };
            }));

            Write(zip, StartingBalanceFile, [.. StartingBalanceColumns, .. OriginalColumns], balances.Select(b => new[]
            {
                Uid(b.Uid), Date(b.Date), Number(b.Amount), Time(b.ModifiedUtc), OriginalAmount(b), b.OriginalCurrency ?? string.Empty,
            }));

            Write(zip, BalanceChecksFile, [.. BalanceCheckColumns, .. OriginalColumns, PlacesColumn], checks.Select(c => new[]
            {
                Uid(c.Uid), Date(c.Date), Number(c.Amount), Time(c.CreatedUtc), Time(c.ModifiedUtc), OriginalAmount(c), c.OriginalCurrency ?? string.Empty, c.Places ?? string.Empty,
            }));

            Write(zip, SettingsFile, SettingColumns, settings.Select(s => new[] { s.Key, s.Value }));

            var manifest = zip.CreateEntry(ManifestFile, CompressionLevel.Optimal);
            await using (var stream = manifest.Open())
            {
                WriteManifest(stream, saldoVersion, nowUtc, entries.Count, categories.Count, subcategories.Count, valuations.Count, balances.Count, checks.Count, settings.Count);
            }

            var readMe = zip.CreateEntry(ReadMeFile, CompressionLevel.Optimal);
            await using (var stream = readMe.Open())
            await using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
            {
                await writer.WriteAsync(ReadMe);
            }
        }

        File.Move(temporary, path, overwrite: true);
        return new ExportSummary(entries.Count, categories.Count, subcategories.Count, valuations.Count, balances.Count > 0, settings.Count)
        {
            BalanceChecks = checks.Count,
        };
    }

    private const string ReadMe =
        "Saldo's export\r\n" +
        "==============\r\n\r\n" +
        "Everything Saldo held when this was made, one CSV file per kind of row. Saldo's Import\r\n" +
        "(Settings, Data, Your data) reads this zip back as it is.\r\n\r\n" +
        "entries.csv            every entry (deleted ones are left out)\r\n" +
        "categories.csv         every category, archived ones too\r\n" +
        "subcategories.csv      every subcategory, with a debt's yearly rate in percent\r\n" +
        "valuations.csv         what a holding was worth on a date, and a debt's balance updates\r\n" +
        "starting-balance.csv   what was saved when the running total starts, if anything\r\n" +
        "balance-checks.csv     what all your money together was on a date, as you told Saldo\r\n" +
        "settings.csv           the look, language, formats and the pages' choices\r\n" +
        "saldo-export.json      which Saldo made this, and the format's version\r\n\r\n" +
        "The files are UTF-8, comma-separated, with a header row. Dates are written 2026-11-22, times\r\n" +
        "in UTC, amounts with a dot and no thousands separator (1234.50). Type is Income or Expense;\r\n" +
        "the amount is always positive. Uid is a row's permanent identity. OriginalAmount and\r\n" +
        "OriginalCurrency are what was given in another currency, before it was converted. Places is\r\n" +
        "what a balance check was made of, one place after another.\r\n\r\n" +
        "In Excel: Data, From Text/CSV, so the commas are read as commas whatever your region.\r\n";

    private static void Write(ZipArchive zip, string name, string[] header, IEnumerable<string[]> rows)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
        using var stream = entry.Open();
        using var writer = new StreamWriter(stream, Csv.Encoding);
        Csv.WriteLine(writer, header);
        foreach (var row in rows)
        {
            Csv.WriteLine(writer, row);
        }
    }

    private static void WriteManifest(Stream stream, string saldoVersion, DateTime nowUtc, int entries, int categories, int subcategories, int valuations, int balances, int checks, int settings)
    {
        using var json = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true });
        json.WriteStartObject();
        json.WriteString("format", FormatName);
        json.WriteNumber("formatVersion", FormatVersion);
        json.WriteString("saldoVersion", saldoVersion);
        json.WriteString("exportedUtc", Time(nowUtc));
        json.WriteStartObject("rows");
        json.WriteNumber("entries", entries);
        json.WriteNumber("categories", categories);
        json.WriteNumber("subcategories", subcategories);
        json.WriteNumber("valuations", valuations);
        json.WriteNumber("startingBalance", balances);
        json.WriteNumber("balanceChecks", checks);
        json.WriteNumber("settings", settings);
        json.WriteEndObject();
        json.WriteEndObject();
    }

    public static string Uid(Guid uid) => uid.ToString("D").ToUpperInvariant();

    private static string Date(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    internal static string Time(DateTime time) => DateTime.SpecifyKind(time, DateTimeKind.Utc).ToString(TimeFormat, CultureInfo.InvariantCulture);

    private static string Number(decimal value) => value.ToString(CultureInfo.InvariantCulture);

    private static string OriginalAmount(IConvertedAmount row) => row.OriginalAmount is { } amount ? Number(amount) : string.Empty;

    private static string Bool(bool value) => value ? "true" : "false";

    private static string Role(PortfolioCategory role) => role == PortfolioCategory.None ? string.Empty : role.ToString();

    // ---- reading ------------------------------------------------------------------------------

    /// <summary>
    /// Reads an export back into <see cref="IncomingData"/>. Throws <see cref="UserErrorException"/>
    /// for a zip that isn't one of Saldo's, is of a later format, or is damaged. A row that can't be
    /// read is kept with its problem, for the preview to show.
    /// </summary>
    public static IncomingData Read(byte[] bytes, string fileName)
    {
        ZipArchive zip;
        try
        {
            zip = new ZipArchive(new MemoryStream(bytes, writable: false), ZipArchiveMode.Read);
        }
        catch (InvalidDataException)
        {
            throw new UserErrorException("That zip is damaged, so Saldo can't read it.");
        }

        using (zip)
        {
            CheckManifest(zip);
            var data = new IncomingData { Source = ImportSource.SaldoExport, FileName = fileName };
            var categories = new Dictionary<Guid, IncomingCategory>();
            var subcategories = new Dictionary<Guid, IncomingSubcategory>();

            foreach (var row in Rows(zip, CategoriesFile, CategoryColumns))
            {
                var category = new IncomingCategory
                {
                    Uid = ParseUid(row["Uid"]),
                    Name = row["Name"],
                    Role = string.IsNullOrEmpty(row["Role"]) ? PortfolioCategory.None : Enum.Parse<PortfolioCategory>(row["Role"]),
                    Color = row["Color"],
                    IsArchived = ParseBool(row["Archived"]),
                    CreatedUtc = ParseTime(row["CreatedUtc"]),
                    ModifiedUtc = ParseTime(row["ModifiedUtc"]),
                };
                categories.Add(category.Uid!.Value, category);
                data.Categories.Add(category);
            }

            IncomingCategory CategoryOf(string uid, string name)
            {
                var key = ParseUid(uid);
                if (!categories.TryGetValue(key, out var category))
                {
                    category = new IncomingCategory { Uid = key, Name = name };
                    categories.Add(key, category);
                    data.Categories.Add(category);
                }

                return category;
            }

            foreach (var row in Rows(zip, SubcategoriesFile, SubcategoryColumns))
            {
                var parent = CategoryOf(row["CategoryUid"], row["Category"]);
                var subcategory = new IncomingSubcategory
                {
                    Uid = ParseUid(row["Uid"]),
                    Name = row["Name"],
                    Parent = parent,
                    IsArchived = ParseBool(row["Archived"]),
                    YearlyRate = string.IsNullOrEmpty(row["YearlyRate"]) ? null : ParseNumber(row["YearlyRate"]),
                    CreatedUtc = ParseTime(row["CreatedUtc"]),
                    ModifiedUtc = ParseTime(row["ModifiedUtc"]),
                };
                subcategories.Add(subcategory.Uid!.Value, subcategory);
                parent.Subcategories.Add(subcategory);
            }

            IncomingSubcategory? SubcategoryOf(IncomingCategory parent, string uid, string name)
            {
                if (string.IsNullOrEmpty(uid))
                {
                    return null;
                }

                var key = ParseUid(uid);
                if (!subcategories.TryGetValue(key, out var subcategory))
                {
                    subcategory = new IncomingSubcategory { Uid = key, Name = name, Parent = parent };
                    subcategories.Add(key, subcategory);
                    parent.Subcategories.Add(subcategory);
                }

                return subcategory;
            }

            var line = 1;
            foreach (var row in Rows(zip, EntriesFile, EntryColumns, OriginalColumns))
            {
                line++;
                data.Entries.Add(ReadEntry(row, line, CategoryOf, SubcategoryOf));
            }

            line = 1;
            foreach (var row in Rows(zip, ValuationsFile, ValuationColumns, OriginalColumns))
            {
                line++;
                var category = CategoryOf(row["CategoryUid"], row["Category"]);
                data.Valuations.Add(new IncomingValuation
                {
                    Line = line,
                    Uid = ParseUid(row["Uid"]),
                    Date = ParseDate(row["Date"]),
                    Value = ParseNumber(row["Value"]),
                    OriginalAmount = ParseOptional(row["OriginalAmount"]),
                    OriginalCurrency = row["OriginalCurrency"] is { Length: > 0 } rowCurrency ? rowCurrency : null,
                    Category = category,
                    Subcategory = SubcategoryOf(category, row["SubcategoryUid"], row["Subcategory"]),
                    Notes = string.IsNullOrEmpty(row["Notes"]) ? null : row["Notes"],
                    CreatedUtc = ParseTime(row["CreatedUtc"]),
                    ModifiedUtc = ParseTime(row["ModifiedUtc"]),
                });
            }

            if (Rows(zip, StartingBalanceFile, StartingBalanceColumns, OriginalColumns).FirstOrDefault() is { } balance)
            {
                data.StartingBalance = new IncomingStartingBalance
                {
                    Uid = ParseUid(balance["Uid"]),
                    Date = ParseDate(balance["Date"]),
                    Amount = ParseNumber(balance["Amount"]),
                    OriginalAmount = ParseOptional(balance["OriginalAmount"]),
                    OriginalCurrency = balance["OriginalCurrency"] is { Length: > 0 } balanceCurrency ? balanceCurrency : null,
                    ModifiedUtc = ParseTime(balance["ModifiedUtc"]),
                };
            }

            line = 1;
            foreach (var row in Rows(zip, BalanceChecksFile, BalanceCheckColumns, [.. OriginalColumns, PlacesColumn]))
            {
                line++;
                data.BalanceChecks.Add(new IncomingBalanceCheck
                {
                    Line = line,
                    Uid = ParseUid(row["Uid"]),
                    Date = ParseDate(row["Date"]),
                    Amount = ParseNumber(row["Amount"]),
                    OriginalAmount = ParseOptional(row["OriginalAmount"]),
                    OriginalCurrency = row["OriginalCurrency"] is { Length: > 0 } rowCurrency ? rowCurrency : null,
                    Places = row[PlacesColumn] is { Length: > 0 } places ? places : null,
                    CreatedUtc = ParseTime(row["CreatedUtc"]),
                    ModifiedUtc = ParseTime(row["ModifiedUtc"]),
                });
            }

            foreach (var row in Rows(zip, SettingsFile, SettingColumns))
            {
                if (SettingIsCarried(row["Key"]))
                {
                    data.Settings[row["Key"]] = row["Value"];
                }
            }

            return data;
        }
    }

    private static IncomingEntry ReadEntry(
        IReadOnlyDictionary<string, string> row,
        int line,
        Func<string, string, IncomingCategory> categoryOf,
        Func<IncomingCategory, string, string, IncomingSubcategory?> subcategoryOf)
    {
        var category = categoryOf(row["CategoryUid"], row["Category"]);
        var subcategory = subcategoryOf(category, row["SubcategoryUid"], row["Subcategory"]);
        var uid = ParseUid(row["Uid"]);
        try
        {
            return new IncomingEntry
            {
                Line = line,
                Uid = uid,
                Date = ParseDate(row["Date"]),
                Type = Enum.Parse<EntryType>(row["Type"]),
                Amount = ParseNumber(row["Amount"]),
                OriginalAmount = ParseOptional(row["OriginalAmount"]),
                OriginalCurrency = row["OriginalCurrency"] is { Length: > 0 } rowCurrency ? rowCurrency : null,
                Category = category,
                Subcategory = subcategory,
                Description = string.IsNullOrEmpty(row["Description"]) ? null : row["Description"],
                IsOneTimeBigExpense = ParseBool(row["OneOff"]),
                IsOpeningBalance = ParseBool(row["OpeningBalance"]),
                CreatedUtc = ParseTime(row["CreatedUtc"]),
                ModifiedUtc = ParseTime(row["ModifiedUtc"]),
            };
        }
        catch (Exception ex) when (ex is FormatException or ArgumentException or OverflowException)
        {
            return new IncomingEntry
            {
                Line = line,
                Uid = uid,
                Category = category,
                Problem = new ImportNote("Saldo can't read this row."),
                Raw = string.Join(", ", row.Values),
            };
        }
    }

    private static void CheckManifest(ZipArchive zip)
    {
        var entry = zip.GetEntry(ManifestFile) ?? throw new UserErrorException("That zip is not one of Saldo's exports.");
        try
        {
            using var stream = entry.Open();
            using var json = JsonDocument.Parse(stream);
            var root = json.RootElement;
            if (!root.TryGetProperty("format", out var format) || format.GetString() != FormatName)
            {
                throw new UserErrorException("That zip is not one of Saldo's exports.");
            }

            if (!root.TryGetProperty("formatVersion", out var version) || version.GetInt32() > FormatVersion)
            {
                throw new UserErrorException("That export was made by a newer Saldo. Update Saldo, then import it.");
            }
        }
        catch (JsonException)
        {
            throw new UserErrorException("That zip is damaged, so Saldo can't read it.");
        }
    }

    /// <summary>A file's rows by column name. A file that is missing is empty; one without the columns Saldo writes is damaged.</summary>
    private static IEnumerable<IReadOnlyDictionary<string, string>> Rows(ZipArchive zip, string name, string[] columns, string[]? optional = null)
    {
        if (zip.GetEntry(name) is not { } entry)
        {
            return [];
        }

        string text;
        using (var stream = entry.Open())
        using (var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true))
        {
            text = reader.ReadToEnd();
        }

        var lines = Csv.Read(text);
        if (lines.Count == 0)
        {
            return [];
        }

        var header = lines[0];
        var at = columns.ToDictionary(c => c, c => Array.IndexOf(header, c));
        if (at.Values.Any(i => i < 0))
        {
            throw new UserErrorException("That export is damaged: {0} lacks columns Saldo needs.", name);
        }

        // Columns a later format added: empty in a file from before them.
        foreach (var column in optional ?? [])
        {
            at[column] = Array.IndexOf(header, column);
        }

        return lines.Skip(1).Select(fields => (IReadOnlyDictionary<string, string>)at.ToDictionary(
            pair => pair.Key,
            pair => pair.Value >= 0 && pair.Value < fields.Length ? fields[pair.Value] : string.Empty));
    }

    private static Guid ParseUid(string text) =>
        Guid.TryParse(text, out var uid) && uid != Guid.Empty ? uid : throw new UserErrorException("That export is damaged: a row has no Uid.");

    private static DateOnly ParseDate(string text) => DateOnly.ParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static decimal ParseNumber(string text) => decimal.Parse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);

    private static decimal? ParseOptional(string text) => string.IsNullOrEmpty(text) ? null : ParseNumber(text);

    private static bool ParseBool(string text) => text.Equals("true", StringComparison.OrdinalIgnoreCase) || text == "1";

    private static DateTime? ParseTime(string text) =>
        string.IsNullOrEmpty(text) ? null
        : DateTime.TryParseExact(text, TimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var exact) ? exact
        : DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var loose) ? loose
        : null;
}
