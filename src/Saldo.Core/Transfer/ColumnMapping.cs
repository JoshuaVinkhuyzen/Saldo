using System.Globalization;
using System.Text;
using Saldo.Core.Enums;
using Saldo.Core.Formatting;
using Saldo.Core.Services;

namespace Saldo.Core.Transfer;

/// <summary>What a column of a spreadsheet holds, as far as an import is concerned.</summary>
public enum ColumnRole
{
    /// <summary>Not imported.</summary>
    Ignore = 0,

    Date,

    /// <summary>One amount for both: income positive, expense negative (unless a direction column says which).</summary>
    Amount,

    /// <summary>Money in, in a column of its own.</summary>
    Income,

    /// <summary>Money out, in a column of its own (with or without a minus).</summary>
    Expense,

    /// <summary>Whether the row is income or expense: "Af"/"Bij", "Debit"/"Credit", "D"/"C".</summary>
    Direction,

    Category,

    Subcategory,

    /// <summary>The description; several columns are joined, in order, with " · ".</summary>
    Description,
}

/// <summary>
/// How a sheet's columns are read: which sheet, which row holds the column names (if any), and the
/// role of each column. <see cref="ColumnGuess.Guess"/> makes a first one; the user corrects it.
/// </summary>
public sealed record ColumnMapping(int SheetIndex, int? HeaderRow, IReadOnlyList<ColumnRole> Roles)
{
    /// <summary>The first row of data: the one under the column names, or the first row when there are none.</summary>
    public int FirstDataRow => HeaderRow is { } header ? header + 1 : 0;

    public ColumnRole RoleOf(int column) => column < Roles.Count ? Roles[column] : ColumnRole.Ignore;

    public IEnumerable<int> ColumnsWith(ColumnRole role) => Enumerable.Range(0, Roles.Count).Where(i => Roles[i] == role);

    /// <summary>The roles only one column can have; a second one is set back to Ignore by <see cref="With"/>.</summary>
    public static bool IsSingle(ColumnRole role) => role is not (ColumnRole.Ignore or ColumnRole.Description);

    /// <summary>The mapping with <paramref name="column"/> set to <paramref name="role"/>, and any other column that had a single role set to Ignore.</summary>
    public ColumnMapping With(int column, ColumnRole role)
    {
        var roles = Roles.ToArray();
        if (column >= roles.Length)
        {
            Array.Resize(ref roles, column + 1);
        }

        if (IsSingle(role))
        {
            for (var i = 0; i < roles.Length; i++)
            {
                if (roles[i] == role)
                {
                    roles[i] = ColumnRole.Ignore;
                }
            }

            // One signed amount, or separate income and expense columns: not both.
            if (role == ColumnRole.Amount)
            {
                Clear(roles, ColumnRole.Income, ColumnRole.Expense);
            }
            else if (role is ColumnRole.Income or ColumnRole.Expense)
            {
                Clear(roles, ColumnRole.Amount, ColumnRole.Direction);
            }
            else if (role == ColumnRole.Direction)
            {
                Clear(roles, ColumnRole.Income, ColumnRole.Expense);
            }
        }

        roles[column] = role;
        return this with { Roles = roles };
    }

    private static void Clear(ColumnRole[] roles, params ColumnRole[] which)
    {
        for (var i = 0; i < roles.Length; i++)
        {
            if (which.Contains(roles[i]))
            {
                roles[i] = ColumnRole.Ignore;
            }
        }
    }

    /// <summary>What is missing before rows can be read, as an English sentence (a translation key); null when nothing is.</summary>
    public string? Missing()
    {
        if (!Roles.Contains(ColumnRole.Date))
        {
            return "Choose which column holds the date.";
        }

        if (!Roles.Contains(ColumnRole.Amount) && !Roles.Contains(ColumnRole.Income) && !Roles.Contains(ColumnRole.Expense))
        {
            return "Choose which column holds the amount, or the columns for income and expense.";
        }

        return null;
    }
}

/// <summary>
/// The first guess at a sheet's layout: where the column names are, and what each column holds,
/// from its name (in English, Dutch, Indonesian and a few other languages banks write in) and from
/// what is in it. A guess, always shown to the user to correct.
/// </summary>
public static class ColumnGuess
{
    // Checked in this order; the first list a name matches decides. Short words must match the
    // whole name ("af" is not "afschrift"); longer ones may sit inside it ("Bedrag (EUR)").
    private static readonly (ColumnRole Role, string[] Whole, string[] Inside)[] Names =
    [
        // A running balance or an account number is never the amount, whatever else the name says.
        (ColumnRole.Ignore, ["code", "munt", "valuta", "currency", "bic", "volgnr", "id"],
            ["saldo", "balance", "iban", "rekening", "account", "kontonummer", "mutatiesoort", "transactiecode", "volgnummer", "rentedatum", "valutadatum", "value date", "reference number"]),
        (ColumnRole.Direction, ["af bij", "af/bij", "bij/af", "d/c", "c/d", "dc", "cd", "in/out", "type", "soort", "jenis", "direction", "richting", "debit/credit", "credit/debit", "soll/haben", "income/expense", "income or expense", "inkomsten/uitgaven"],
            ["debet/credit", "debit/credit", "credit/debit"]),
        (ColumnRole.Subcategory, ["sub", "subcat"], ["subcategor", "sub-categor", "sub categor", "subkategori", "subkategorie"]),
        (ColumnRole.Category, ["post", "rubriek", "groep", "group"], ["categor", "kategori", "kategorie", "catégorie"]),
        (ColumnRole.Date, ["dag", "day", "when", "datum", "date", "tanggal", "fecha"],
            ["datum", "date", "tanggal", "buchungstag", "boekdatum", "transactiedatum"]),
        (ColumnRole.Income, ["bij", "in", "credit", "kredit", "haben", "masuk", "income", "inkomsten", "pemasukan", "deposit", "deposits"],
            ["money in", "paid in", "credit amount", "bedrag bij", "gutschrift", "received", "ontvangen"]),
        (ColumnRole.Expense, ["af", "out", "debit", "debet", "soll", "keluar", "expense", "expenses", "uitgaven", "pengeluaran", "withdrawal", "withdrawals"],
            ["money out", "paid out", "debit amount", "bedrag af", "lastschrift", "betaald", "spent"]),
        (ColumnRole.Amount, ["value", "sum", "nominal", "jumlah", "total", "mutatie"],
            ["amount", "bedrag", "betrag", "montant", "importe", "jumlah", "nominal"]),
        (ColumnRole.Description, ["name", "naam", "memo", "notes", "note", "payee", "details", "merchant", "nama", "item", "what", "wat", "omschrijving"],
            ["description", "omschrijving", "mededeling", "keterangan", "deskripsi", "uraian", "tegenpartij", "counterparty", "beschreibung", "verwendungszweck", "libell", "narrative", "toelichting", "naam", "name"]),
    ];

    /// <summary>
    /// The first row that reads as column names: two or more cells of text, none a number or a date,
    /// with a row of data under it. Null when the first row is already data.
    /// </summary>
    public static int? HeaderRow(ImportSheet sheet, FormatSettings formats)
    {
        var dates = new DateReader(formats);
        var limit = Math.Min(sheet.Rows.Count - 1, 30);
        for (var r = 0; r < limit; r++)
        {
            var row = sheet.Rows[r];
            var filled = row.Where(c => !c.IsEmpty).ToList();
            if (filled.Count < 2 || filled.Any(c => c.Number is not null || c.Date is not null || dates.LooksLikeDate(c) || AmountReader.LooksLikeNumber(c.Text)))
            {
                continue;
            }

            // Data right under it: a cell of the next row is a date.
            if (sheet.Rows[r + 1].Any(dates.LooksLikeDate))
            {
                return r;
            }
        }

        // No date anywhere: a first row of text is still its column names.
        var first = sheet.Rows.Count > 1 ? sheet.Rows[0] : null;
        return first is not null && first.Count(c => !c.IsEmpty) >= 2
            && first.All(c => c.IsEmpty || (c.Number is null && c.Date is null && !AmountReader.LooksLikeNumber(c.Text)))
            ? 0
            : null;
    }

    /// <summary>The whole first guess: sheet, column names, roles.</summary>
    public static ColumnMapping Guess(IReadOnlyList<ImportSheet> sheets, FormatSettings formats)
    {
        // The sheet that reads as a list of entries, the longest if several do; else the first with rows.
        var readable = sheets
            .Select((sheet, i) => (Mapping: Guess(sheets, i, formats), Rows: sheet.Rows.Count))
            .Where(x => x.Rows > 0 && x.Mapping.Missing() is null)
            .OrderByDescending(x => x.Rows)
            .Select(x => x.Mapping)
            .FirstOrDefault();
        return readable ?? Guess(sheets, Math.Max(0, sheets.ToList().FindIndex(s => s.Rows.Count > 0)), formats);
    }

    public static ColumnMapping Guess(IReadOnlyList<ImportSheet> sheets, int sheetIndex, FormatSettings formats)
    {
        var sheet = sheets[sheetIndex];
        return Guess(sheet, sheetIndex, HeaderRow(sheet, formats), formats);
    }

    /// <summary>The roles for a sheet whose column names are in <paramref name="headerRow"/> (null: none).</summary>
    public static ColumnMapping Guess(ImportSheet sheet, int sheetIndex, int? headerRow, FormatSettings formats)
    {
        var count = sheet.ColumnCount;
        var roles = new ColumnRole[count];
        var first = headerRow is { } h ? h + 1 : 0;
        var dates = new DateReader(formats);

        bool Fits(int column, ColumnRole role)
        {
            var values = Values(sheet, column, first).ToList();
            if (values.Count == 0)
            {
                return role is ColumnRole.Income or ColumnRole.Expense or ColumnRole.Description or ColumnRole.Category or ColumnRole.Subcategory;
            }

            return role switch
            {
                ColumnRole.Date => Share(values, dates.LooksLikeDate) >= 0.6,
                ColumnRole.Amount or ColumnRole.Income or ColumnRole.Expense => Share(values, c => c.Number is not null || AmountReader.LooksLikeNumber(c.Text)) >= 0.6,
                ColumnRole.Direction => Share(values, c => DirectionReader.Read(c.Text) is not null) >= 0.6,
                _ => true,
            };
        }

        if (headerRow is { } header)
        {
            for (var c = 0; c < count; c++)
            {
                var role = FromName(sheet.Cell(header, c).Text);
                if (role is not ColumnRole.Ignore && (!ColumnMapping.IsSingle(role) || !roles.Contains(role)) && Fits(c, role))
                {
                    roles[c] = role;
                }
            }
        }

        // Two separate amount columns without a signed one.
        if (roles.Contains(ColumnRole.Amount) && (roles.Contains(ColumnRole.Income) || roles.Contains(ColumnRole.Expense)))
        {
            for (var c = 0; c < count; c++)
            {
                if (roles[c] is ColumnRole.Income or ColumnRole.Expense)
                {
                    roles[c] = ColumnRole.Ignore;
                }
            }
        }

        // Fill in what the names did not say, from what the columns hold.
        if (!roles.Contains(ColumnRole.Date))
        {
            var c = Enumerable.Range(0, count).FirstOrDefault(i => roles[i] == ColumnRole.Ignore && !IsNamedIgnore(sheet, headerRow, i) && Fits(i, ColumnRole.Date), -1);
            if (c >= 0)
            {
                roles[c] = ColumnRole.Date;
            }
        }

        if (!roles.Contains(ColumnRole.Amount) && !roles.Contains(ColumnRole.Income) && !roles.Contains(ColumnRole.Expense))
        {
            var c = Enumerable.Range(0, count).FirstOrDefault(i => roles[i] == ColumnRole.Ignore && !IsNamedIgnore(sheet, headerRow, i) && Values(sheet, i, first).Any() && Fits(i, ColumnRole.Amount), -1);
            if (c >= 0)
            {
                roles[c] = ColumnRole.Amount;
            }
        }

        if (!roles.Contains(ColumnRole.Description))
        {
            // The column with the longest text that is not a date or a number.
            var best = Enumerable.Range(0, count)
                .Where(i => roles[i] == ColumnRole.Ignore && !IsNamedIgnore(sheet, headerRow, i))
                .Select(i => (Column: i, Values: Values(sheet, i, first).ToList()))
                .Where(x => x.Values.Count > 0 && Share(x.Values, v => v.Number is null && v.Date is null && !dates.LooksLikeDate(v) && !AmountReader.LooksLikeNumber(v.Text)) >= 0.8)
                .OrderByDescending(x => x.Values.Average(v => v.Text.Length))
                .Select(x => (int?)x.Column)
                .FirstOrDefault();
            if (best is { } column)
            {
                roles[column] = ColumnRole.Description;
            }
        }

        return new ColumnMapping(sheetIndex, headerRow, roles);
    }

    private static bool IsNamedIgnore(ImportSheet sheet, int? headerRow, int column) =>
        headerRow is { } header && sheet.Cell(header, column).Text is { Length: > 0 } name && FromName(name) == ColumnRole.Ignore && Matches(name, Names[0].Whole, Names[0].Inside);

    /// <summary>The role a column's name suggests, or Ignore.</summary>
    public static ColumnRole FromName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return ColumnRole.Ignore;
        }

        foreach (var (role, whole, inside) in Names)
        {
            if (Matches(name, whole, inside))
            {
                return role;
            }
        }

        return ColumnRole.Ignore;
    }

    private static bool Matches(string name, string[] whole, string[] inside)
    {
        var plain = Plain(name);
        return whole.Contains(plain) || inside.Any(word => plain.Contains(word, StringComparison.Ordinal));
    }

    /// <summary>Lower case, without accents, brackets or a trailing currency ("Bedrag (EUR)" is "bedrag").</summary>
    internal static string Plain(string name)
    {
        var lower = name.Trim().ToLowerInvariant();
        var bracket = lower.IndexOfAny(['(', '[']);
        if (bracket > 0)
        {
            lower = lower[..bracket].Trim();
        }

        var decomposed = lower.Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        foreach (var c in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
            {
                builder.Append(c is '_' or '.' ? ' ' : c);
            }
        }

        return string.Join(' ', builder.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries)).Replace(" / ", "/", StringComparison.Ordinal);
    }

    private static IEnumerable<ImportCell> Values(ImportSheet sheet, int column, int firstRow) =>
        sheet.Rows.Skip(firstRow).Take(200).Select(r => column < r.Length ? r[column] : ImportCell.Empty).Where(c => !c.IsEmpty);

    private static double Share(IReadOnlyCollection<ImportCell> values, Func<ImportCell, bool> test) =>
        values.Count == 0 ? 0 : values.Count(test) / (double)values.Count;
}

/// <summary>
/// Reads the dates of one column, deciding the order of day and month from the whole column rather
/// than date by date: one "13-02-2026" says every date there is day first. Takes a spreadsheet's
/// own dates, Excel serial numbers (45678), <c>yyyyMMdd</c> (as Dutch banks write them), dates with
/// a time after them, and month names in English, Dutch, Indonesian, German and French.
/// </summary>
public sealed class DateReader
{
    private static readonly CultureInfo[] NamedMonthCultures = Cultures("en-GB", "en-US", "nl-NL", "id-ID", "de-DE", "fr-FR");

    /// <summary>The cultures this platform has, the invariant one first; one it lacks is left out.</summary>
    private static CultureInfo[] Cultures(params string[] tags)
    {
        var cultures = new List<CultureInfo> { CultureInfo.InvariantCulture };
        foreach (var tag in tags)
        {
            try
            {
                cultures.Add(CultureInfo.GetCultureInfo(tag));
            }
            catch (CultureNotFoundException)
            {
            }
        }

        return [.. cultures];
    }

    private readonly FormatSettings _formats;
    private bool? _dayFirst;

    public DateReader(FormatSettings formats) => _formats = formats;

    /// <summary>Settles the order of day and month from every value in the column.</summary>
    public DateReader For(IEnumerable<ImportCell> column)
    {
        var dayFirst = 0;
        var monthFirst = 0;
        foreach (var cell in column)
        {
            if (Numbers(cell.Text) is { } parts && parts[0].Length <= 2 && parts[2].Length is 2 or 4)
            {
                var a = int.Parse(parts[0], CultureInfo.InvariantCulture);
                var b = int.Parse(parts[1], CultureInfo.InvariantCulture);
                if (a > 12 && b <= 12)
                {
                    dayFirst++;
                }
                else if (b > 12 && a <= 12)
                {
                    monthFirst++;
                }
            }
        }

        _dayFirst = dayFirst > 0 && monthFirst == 0 ? true
            : monthFirst > 0 && dayFirst == 0 ? false
            : null;
        return this;
    }

    public bool LooksLikeDate(ImportCell cell) => cell.Date is not null || (cell.Number is null && TryRead(cell, out _) && !IsSerial(cell.Text));

    /// <summary>Reads one date, as the column's order says. False for anything that isn't one, or lies outside 1900–2200.</summary>
    public bool TryRead(ImportCell cell, out DateOnly date)
    {
        date = default;
        if (cell.Date is { } stored)
        {
            date = DateOnly.FromDateTime(stored);
            return InRange(date);
        }

        if (cell.Number is { } number)
        {
            return TrySerial(number, out date);
        }

        var text = cell.Text.Trim();
        if (text.Length == 0)
        {
            return false;
        }

        // A time after the date: "2026-01-12 14:30", "2026-01-12T14:30:00Z".
        var t = text.IndexOf('T');
        if (t == 10 && text.Length > 11 && char.IsAsciiDigit(text[11]))
        {
            text = text[..10];
        }

        var space = text.IndexOf(' ');
        if (space > 0 && text.IndexOf(':', space) > space)
        {
            text = text[..space];
        }

        // 20260112, as several banks write it; and an Excel serial number written out.
        if (text.All(char.IsAsciiDigit))
        {
            if (text.Length == 8 && TryBuild(Int(text[..4]), Int(text[4..6]), Int(text[6..]), out date))
            {
                return true;
            }

            if (text.Length == 8 && TryBuild(Int(text[4..]), Int(text[2..4]), Int(text[..2]), out date))
            {
                return true;
            }

            return IsSerial(text) && TrySerial(Int(text), out date);
        }

        if (Numbers(text) is { } parts)
        {
            var numbers = parts.Select(Int).ToArray();
            if (parts[0].Length == 4)
            {
                return TryBuild(numbers[0], numbers[1], numbers[2], out date);
            }

            if (parts[2].Length is not (2 or 4))
            {
                return false;
            }

            var year = parts[2].Length == 2 ? TwoDigitYear(numbers[2]) : numbers[2];
            var dayFirst = _dayFirst ?? !_formats.DateFormat.StartsWith('M');
            return dayFirst
                ? TryBuild(year, numbers[1], numbers[0], out date) || (_dayFirst is null && TryBuild(year, numbers[0], numbers[1], out date))
                : TryBuild(year, numbers[0], numbers[1], out date) || (_dayFirst is null && TryBuild(year, numbers[1], numbers[0], out date));
        }

        // Month names: "12 Jan 2026", "January 12, 2026", "12 januari 2026".
        if (text.Any(char.IsLetter) && text.Any(char.IsAsciiDigit))
        {
            foreach (var culture in NamedMonthCultures)
            {
                if (DateTime.TryParse(text, culture, DateTimeStyles.AllowWhiteSpaces | DateTimeStyles.NoCurrentDateDefault, out var parsed) && parsed.Year > 1)
                {
                    date = DateOnly.FromDateTime(parsed);
                    return InRange(date);
                }
            }
        }

        return false;
    }

    /// <summary>Three numbers between - / . or spaces, or null.</summary>
    private static string[]? Numbers(string text)
    {
        var parts = text.Trim().Split(['-', '/', '.', ' '], StringSplitOptions.RemoveEmptyEntries);
        return parts.Length == 3 && parts.All(p => p.Length is >= 1 and <= 4 && p.All(char.IsAsciiDigit)) ? parts : null;
    }

    /// <summary>A whole number an Excel serial date could be: 1900 to 2200 is 1 to about 110 000.</summary>
    private static bool IsSerial(string text) => text.Length is 4 or 5 or 6 && int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n is >= 1000 and <= 110_000;

    private static bool TrySerial(double serial, out DateOnly date)
    {
        date = default;
        // Below 1000 (1902) a number in a date column is a day or a count, not a date.
        if (serial is < 1000 or > 110_000 || double.IsNaN(serial))
        {
            return false;
        }

        // Excel's day 1 is 1 January 1900, and it counts a 29 February 1900 that never was;
        // OADate matches it from March 1900 on, which is every date Saldo takes but two months.
        date = DateOnly.FromDateTime(DateTime.FromOADate(Math.Floor(serial)));
        return InRange(date);
    }

    private static int TwoDigitYear(int yy) => yy < 70 ? 2000 + yy : 1900 + yy;

    private static int Int(string digits) => int.Parse(digits, CultureInfo.InvariantCulture);

    private static bool TryBuild(int year, int month, int day, out DateOnly date)
    {
        date = default;
        if (year is < EntryService.EarliestYear or > EntryService.LatestYear || month is < 1 or > 12 || day < 1 || day > DateTime.DaysInMonth(year, month))
        {
            return false;
        }

        date = new DateOnly(year, month, day);
        return true;
    }

    private static bool InRange(DateOnly date) => date.Year is >= EntryService.EarliestYear and <= EntryService.LatestYear;
}

/// <summary>
/// Reads the amounts of one column, deciding from the whole column which of the dot and the comma is
/// the decimal sign: one "12,50" says every amount there has a decimal comma. Takes currency
/// symbols and codes, spaces of every kind, a sign before or after, and brackets for a minus.
/// </summary>
public sealed class AmountReader
{
    private char _decimal;

    public AmountReader(FormatSettings formats) => _decimal = formats.DecimalSeparator is "." ? '.' : ',';

    /// <summary>Settles the decimal sign from every value in the column.</summary>
    public AmountReader For(IEnumerable<ImportCell> column)
    {
        int dot = 0, comma = 0;
        foreach (var cell in column.Where(c => c.Number is null))
        {
            var digits = Clean(cell.Text, out _);
            if (digits is null)
            {
                continue;
            }

            var lastDot = digits.LastIndexOf('.');
            var lastComma = digits.LastIndexOf(',');
            if (lastDot >= 0 && lastComma >= 0)
            {
                if (lastDot > lastComma)
                {
                    dot++;
                }
                else
                {
                    comma++;
                }
            }
            else if (lastDot >= 0 || lastComma >= 0)
            {
                var mark = lastDot >= 0 ? '.' : ',';
                var at = Math.Max(lastDot, lastComma);
                var after = digits.Length - at - 1;
                var several = digits.Count(c => c == mark) > 1;
                if (several)
                {
                    // 1.000.000: the mark groups, so the decimal sign is the other one.
                    if (mark == '.')
                    {
                        comma++;
                    }
                    else
                    {
                        dot++;
                    }
                }
                else if (after != 3 || digits[..at].TrimStart('-') is "" or "0" || at > 3)
                {
                    if (mark == '.')
                    {
                        dot++;
                    }
                    else
                    {
                        comma++;
                    }
                }
            }
        }

        // The sign most of the column uses; a value that can only be read the other way still is (see TryRead).
        if (dot > comma)
        {
            _decimal = '.';
        }
        else if (comma > dot)
        {
            _decimal = ',';
        }

        return this;
    }

    /// <summary>The decimal sign this column uses.</summary>
    public char DecimalSign => _decimal;

    public static bool LooksLikeNumber(string? text) => Clean(text, out _) is { Length: > 0 } digits && digits.Any(char.IsAsciiDigit);

    /// <summary>Reads one amount, signed as written. False for anything that isn't a number.</summary>
    public bool TryRead(ImportCell cell, out decimal amount)
    {
        amount = 0m;
        if (cell.Number is { } number)
        {
            if (double.IsNaN(number) || double.IsInfinity(number) || Math.Abs(number) > (double)decimal.MaxValue / 10)
            {
                return false;
            }

            amount = (decimal)number;
            return true;
        }

        if (Clean(cell.Text, out var negative) is not { Length: > 0 } digits || !digits.Any(char.IsAsciiDigit))
        {
            return false;
        }

        var decimalSign = _decimal;
        var grouping = decimalSign == '.' ? ',' : '.';

        // A grouping mark is followed by exactly three digits. "8.00" in a column of "12,50"s has a
        // decimal point all the same, and is read that way.
        if (!digits.Contains(decimalSign) && digits.Contains(grouping) && !IsGrouped(digits, grouping))
        {
            (decimalSign, grouping) = (grouping, decimalSign);
        }

        var plain = digits.Replace(grouping.ToString(), string.Empty, StringComparison.Ordinal);
        if (plain.Count(c => c == decimalSign) > 1)
        {
            return false;
        }

        plain = plain.Replace(decimalSign, '.');
        if (!decimal.TryParse(plain, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out amount))
        {
            return false;
        }

        if (negative)
        {
            amount = -amount;
        }

        return true;
    }

    /// <summary>"1.234.567": one to three digits (not a lone 0), then groups of exactly three.</summary>
    private static bool IsGrouped(string digits, char mark)
    {
        var groups = digits.Split(mark);
        return groups[0].Length is >= 1 and <= 3 && groups[0] != "0" && groups.Skip(1).All(g => g.Length == 3);
    }

    /// <summary>
    /// The digits, dots and commas of an amount, with its sign taken off; null when anything else is
    /// left once currency, spaces and signs are gone.
    /// </summary>
    private static string? Clean(string? text, out bool negative)
    {
        negative = false;
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var builder = new StringBuilder(text.Length);
        var signs = 0;
        foreach (var c in text.Trim())
        {
            if (char.IsAsciiDigit(c) || c is '.' or ',')
            {
                builder.Append(c);
            }
            else if (c is '-' or '−' or '–')
            {
                negative = true;
                signs++;
            }
            else if (c == '(' || c == ')')
            {
                negative |= c == '(';
            }
            else if (c == '+')
            {
                signs++;
            }
            else if (char.IsWhiteSpace(c) || c is '\'' or '’' || CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.CurrencySymbol || char.IsLetter(c))
            {
                // Currency (€, EUR, Rp), spaces, a Swiss apostrophe: none of them change the number.
                if (char.IsLetter(c) && builder.Length > 0 && char.IsAsciiDigit(builder[^1]) && !IsCurrencyLetter(text, c))
                {
                    return null;
                }
            }
            else
            {
                return null;
            }
        }

        if (signs > 1)
        {
            return null;
        }

        var digits = builder.ToString().Trim('.', ',');
        return digits.Length == 0 ? null : digits;
    }

    /// <summary>Letters beside the digits are fine only as a currency: "EUR", "Rp", "kr", three at most.</summary>
    private static bool IsCurrencyLetter(string text, char c) => text.Count(char.IsLetter) is >= 1 and <= 3;
}

/// <summary>Reads whether a row is income or expense from words banks use: Af/Bij, Debit/Credit, D/C, In/Out, +/-.</summary>
public static class DirectionReader
{
    private static readonly string[] IncomeWords =
        ["bij", "credit", "cr", "c", "in", "+", "income", "inkomsten", "inkomen", "ontvangen", "ontvangst", "pemasukan", "masuk", "kredit", "haben", "h", "gutschrift", "deposit", "received", "receipt", "money in", "paid in"];

    private static readonly string[] ExpenseWords =
        ["af", "debit", "debet", "dr", "d", "out", "-", "expense", "uitgaven", "uitgave", "betaald", "betaling", "pengeluaran", "keluar", "soll", "s", "lastschrift", "withdrawal", "payment", "paid", "money out", "paid out", "spent"];

    public static EntryType? Read(string? text)
    {
        var plain = ColumnGuess.Plain(text ?? string.Empty);
        if (plain.Length == 0)
        {
            return null;
        }

        if (IncomeWords.Contains(plain))
        {
            return EntryType.Income;
        }

        if (ExpenseWords.Contains(plain))
        {
            return EntryType.Expense;
        }

        return null;
    }
}
