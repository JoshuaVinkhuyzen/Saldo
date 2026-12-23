using Saldo.Core.Enums;
using Saldo.Core.Formatting;
using Saldo.Core.Tests.TestSupport;
using Saldo.Core.Transfer;

namespace Saldo.Core.Tests;

/// <summary>
/// Excel workbooks through ExcelDataReader: the same made-up workbook as <c>.xlsx</c> and as
/// <c>.xls</c> (Fixtures/make-fixtures.py), with a sheet of notes before the data, a title above the
/// column names, serial dates with and without a date style, a date and an amount typed as text,
/// formulas, and a totals row.
/// </summary>
public sealed class ExcelImportTests : IDisposable
{
    private readonly SqliteTestDatabase _db = new();

    public void Dispose() => _db.Dispose();

    public static TheoryData<string> Files => new() { "household.xlsx", "household.xls" };

    private static (IReadOnlyList<ImportSheet> Sheets, byte[] Bytes) Open(string file)
    {
        var bytes = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", file));
        Assert.True(SheetReader.IsWorkbook(bytes));
        return (SheetReader.Read(bytes, file), bytes);
    }

    [Theory]
    [MemberData(nameof(Files))]
    public void The_data_sheet_and_its_columns_are_found(string file)
    {
        var (sheets, _) = Open(file);

        Assert.Equal(["Notes", "2026"], sheets.Select(s => s.Name));
        var mapping = ColumnGuess.Guess(sheets, FormatSettings.Default);
        Assert.Equal(1, mapping.SheetIndex);
        Assert.Equal(2, mapping.HeaderRow);
        Assert.Equal([ColumnRole.Date, ColumnRole.Description, ColumnRole.Category, ColumnRole.Amount, ColumnRole.Ignore], mapping.Roles);
    }

    [Theory]
    [MemberData(nameof(Files))]
    public void Every_row_is_read_as_it_was_meant(string file)
    {
        var (sheets, _) = Open(file);
        var mapping = ColumnGuess.Guess(sheets, FormatSettings.Default);

        var entries = SpreadsheetImport.Read(sheets[mapping.SheetIndex], mapping, FormatSettings.Default, file, "Imported").Entries;

        var read = entries.Where(e => e.Problem is null).ToList();
        Assert.Equal(
            [new DateOnly(2026, 1, 1), new DateOnly(2026, 1, 5), new DateOnly(2026, 1, 12), new DateOnly(2026, 1, 20), new DateOnly(2026, 1, 23)],
            read.Select(e => e.Date));
        Assert.Equal([3100m, 54.37m, 4.1m, 12.5m, 20m], read.Select(e => e.Amount));
        Assert.Equal([EntryType.Income, EntryType.Expense, EntryType.Expense, EntryType.Expense, EntryType.Income], read.Select(e => e.Type));
        Assert.Equal(["Salary", "Groceries", "Groceries", "Travel", "Travel"], read.Select(e => e.Category!.Name));

        // The totals row has no date, so it is not an entry.
        var total = Assert.Single(entries, e => e.Problem is not null);
        Assert.Equal("There is no date.", total.Problem!.Key);
        Assert.Equal(9, total.Line); // the row number the spreadsheet shows
    }

    [Theory]
    [MemberData(nameof(Files))]
    public async Task A_workbook_comes_in_and_is_undone(string file)
    {
        var (sheets, _) = Open(file);
        var mapping = ColumnGuess.Guess(sheets, FormatSettings.Default);
        var data = SpreadsheetImport.Read(sheets[mapping.SheetIndex], mapping, FormatSettings.Default, file, "Imported");
        var import = TransferSupport.Import(_db);

        var result = await import.ApplyAsync(data, new ImportChoices());

        Assert.Equal(5, result.Entries);
        Assert.Equal(["Groceries", "Salary", "Travel"], (await _db.Categories.GetActiveCategoriesAsync()).Select(c => c.Name));
        await import.UndoAsync(result.BatchId);
        Assert.Empty(await _db.Categories.GetActiveCategoriesAsync());
    }

    [Fact]
    public void A_file_that_is_neither_text_nor_a_workbook_is_refused()
    {
        var error = Assert.Throws<UserErrorException>(() => SheetReader.Read([0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1, 0, 0, 0], "broken.xls"));
        Assert.StartsWith("Saldo can't read that workbook.", error.Key);
        Assert.Throws<UserErrorException>(() => SheetReader.Read([], "empty.csv"));
        Assert.Throws<UserErrorException>(() => SheetReader.Read([1, 2, 0, 0, 5], "binary.csv"));
    }
}
