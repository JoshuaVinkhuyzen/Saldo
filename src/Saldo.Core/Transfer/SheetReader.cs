using System.Globalization;
using System.Text;
using ExcelDataReader;

namespace Saldo.Core.Transfer;

/// <summary>One cell as the file holds it: its text, and for a spreadsheet the number or date behind it.</summary>
/// <param name="Text">What the cell shows, or a number or date written plainly (invariant, ISO).</param>
/// <param name="Number">A spreadsheet's number, exactly; null for text and for every CSV cell.</param>
/// <param name="Date">A spreadsheet's date (a number formatted as a date); null otherwise.</param>
public readonly record struct ImportCell(string Text, double? Number = null, DateTime? Date = null)
{
    public static readonly ImportCell Empty = new(string.Empty);

    public bool IsEmpty => Number is null && Date is null && string.IsNullOrWhiteSpace(Text);
}

/// <summary>One sheet of a workbook, or the one table of a CSV file: rows of cells, as many as each row has.</summary>
public sealed record ImportSheet(string Name, IReadOnlyList<ImportCell[]> Rows)
{
    /// <summary>The widest row's number of cells.</summary>
    public int ColumnCount => Rows.Count == 0 ? 0 : Rows.Max(r => r.Length);

    public ImportCell Cell(int row, int column) =>
        row < Rows.Count && column < Rows[row].Length ? Rows[row][column] : ImportCell.Empty;
}

/// <summary>
/// Reads a CSV or Excel file (<c>.csv</c>, <c>.txt</c>, <c>.tsv</c>, <c>.xlsx</c>, <c>.xls</c>) into
/// sheets of cells. Excel files go through ExcelDataReader, which reads the values formulas left
/// behind, not the formulas; a merged cell's value is in its first cell only.
/// </summary>
public static class SheetReader
{
    /// <summary>The kinds of file the import screen offers.</summary>
    public static readonly string[] Extensions = [".csv", ".txt", ".tsv", ".xlsx", ".xls", ".zip"];

    /// <summary>More rows than this is not a household's spreadsheet, and would only make the preview crawl.</summary>
    public const int MaxRows = 100_000;

    private static int _codePagesRegistered;

    /// <summary>
    /// An old <c>.xls</c> stores text in a Windows code page, which .NET only knows once the code
    /// pages are registered. Done once, the first time a file is read.
    /// </summary>
    public static void RegisterCodePages()
    {
        if (Interlocked.Exchange(ref _codePagesRegistered, 1) == 0)
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        }
    }

    /// <summary>Whether the file looks like a workbook rather than text, by its first bytes.</summary>
    public static bool IsWorkbook(byte[] bytes) =>
        (bytes.Length >= 4 && bytes[0] == 0x50 && bytes[1] == 0x4B && bytes[2] == 0x03 && bytes[3] == 0x04) // a zip: .xlsx
        || (bytes.Length >= 8 && bytes[0] == 0xD0 && bytes[1] == 0xCF && bytes[2] == 0x11 && bytes[3] == 0xE0); // OLE: .xls

    /// <summary>Reads the file's sheets. Throws <see cref="UserErrorException"/> for a file that is neither text nor a workbook Saldo can read.</summary>
    public static IReadOnlyList<ImportSheet> Read(byte[] bytes, string fileName)
    {
        if (bytes.Length == 0)
        {
            throw new UserErrorException("That file is empty.");
        }

        if (IsWorkbook(bytes))
        {
            return ReadWorkbook(bytes);
        }

        var text = Csv.Decode(bytes);
        if (text.Contains('\0', StringComparison.Ordinal))
        {
            throw new UserErrorException("Saldo can't read that file. Choose a CSV file or an Excel workbook (.xlsx or .xls).");
        }

        var rows = Csv.Read(text);
        if (rows.Count > MaxRows)
        {
            throw new UserErrorException("That file has more than {0} rows. Split it into smaller files.", MaxRows);
        }

        var name = Path.GetFileNameWithoutExtension(fileName);
        return [new ImportSheet(name, rows.Select(r => r.Select(t => new ImportCell(t)).ToArray()).ToList())];
    }

    private static List<ImportSheet> ReadWorkbook(byte[] bytes)
    {
        RegisterCodePages();
        var sheets = new List<ImportSheet>();
        try
        {
            using var stream = new MemoryStream(bytes, writable: false);
            using var reader = ExcelReaderFactory.CreateReader(stream);
            do
            {
                var rows = new List<ImportCell[]>();
                while (reader.Read())
                {
                    if (rows.Count >= MaxRows)
                    {
                        throw new UserErrorException("That file has more than {0} rows. Split it into smaller files.", MaxRows);
                    }

                    var cells = new ImportCell[reader.FieldCount];
                    for (var i = 0; i < cells.Length; i++)
                    {
                        cells[i] = ToCell(reader.GetValue(i));
                    }

                    rows.Add(Trim(cells));
                }

                // Rows with nothing in them at the end are formatting, not data.
                while (rows.Count > 0 && rows[^1].All(c => c.IsEmpty))
                {
                    rows.RemoveAt(rows.Count - 1);
                }

                sheets.Add(new ImportSheet(reader.Name ?? $"Sheet {sheets.Count + 1}", rows));
            }
            while (reader.NextResult());
        }
        catch (Exception ex) when (ex is not UserErrorException and not OutOfMemoryException)
        {
            // A damaged or password-protected workbook, or one of a kind ExcelDataReader doesn't know.
            throw new UserErrorException("Saldo can't read that workbook. If it has a password, save a copy without one; otherwise save it as CSV and import that.");
        }

        return sheets;
    }

    /// <summary>Empty cells at a row's end are left off.</summary>
    private static ImportCell[] Trim(ImportCell[] cells)
    {
        var length = cells.Length;
        while (length > 0 && cells[length - 1].IsEmpty)
        {
            length--;
        }

        return length == cells.Length ? cells : cells[..length];
    }

    private static ImportCell ToCell(object? value) => value switch
    {
        null or DBNull => ImportCell.Empty,
        string text => new ImportCell(text),
        DateTime date => new ImportCell(date.ToString(date.TimeOfDay == TimeSpan.Zero ? "yyyy-MM-dd" : "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture), Date: date),
        double number => new ImportCell(number.ToString("R", CultureInfo.InvariantCulture), Number: number),
        int number => new ImportCell(number.ToString(CultureInfo.InvariantCulture), Number: number),
        long number => new ImportCell(number.ToString(CultureInfo.InvariantCulture), Number: number),
        decimal number => new ImportCell(number.ToString(CultureInfo.InvariantCulture), Number: (double)number),
        bool flag => new ImportCell(flag ? "TRUE" : "FALSE"),
        TimeSpan time => new ImportCell(time.ToString("c", CultureInfo.InvariantCulture)),
        IFormattable other => new ImportCell(other.ToString(null, CultureInfo.InvariantCulture)),
        _ => new ImportCell(value.ToString() ?? string.Empty),
    };
}
