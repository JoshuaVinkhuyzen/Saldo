using Saldo.Core.Enums;
using Saldo.Core.Formatting;
using Saldo.Core.Tests.TestSupport;
using Saldo.Core.Transfer;

namespace Saldo.Core.Tests;

/// <summary>
/// The mapping step's guesses and the readers behind them, on files shaped like real bank exports and
/// home-made spreadsheets (made-up data): one signed amount or separate columns, Af/Bij, dates in
/// every common order, numbers as text, column names below a title.
/// </summary>
public sealed class ColumnMappingTests
{
    private static readonly FormatSettings Dutch = FormatSettings.Default; // € 1.000,00 and ISO dates
    private static readonly FormatSettings American = FormatSettings.Default with { DecimalSeparator = ".", GroupSeparator = ",", DateFormat = "M/d/yyyy" };

    private static List<IncomingEntry> Entries(string csv, FormatSettings? formats = null) => TransferSupport.Read(csv, formats).Entries;

    [Fact]
    public void A_Dutch_bank_export_with_Af_Bij_and_semicolons()
    {
        const string ing =
            "\"Datum\";\"Naam / Omschrijving\";\"Rekening\";\"Tegenrekening\";\"Code\";\"Af Bij\";\"Bedrag (EUR)\";\"Mutatiesoort\";\"Mededelingen\";\"Saldo na mutatie\"\r\n" +
            "\"20260502\";\"Albert Heijn 1234\";\"NL00BANK0123456789\";\"\";\"BA\";\"Af\";\"23,45\";\"Betaalautomaat\";\"Pasvolgnr: 001\";\"1.976,55\"\r\n" +
            "\"20260503\";\"Werkgever BV\";\"NL00BANK0123456789\";\"NL11BANK0987654321\";\"OV\";\"Bij\";\"3.100,00\";\"Overschrijving\";\"Salaris mei\";\"5.076,55\"\r\n";

        var (sheets, mapping) = TransferSupport.Sheet(ing, Dutch);

        Assert.Equal(0, mapping.HeaderRow);
        Assert.Equal(
            [ColumnRole.Date, ColumnRole.Description, ColumnRole.Ignore, ColumnRole.Ignore, ColumnRole.Ignore, ColumnRole.Direction, ColumnRole.Amount, ColumnRole.Ignore, ColumnRole.Description, ColumnRole.Ignore],
            mapping.Roles);

        var entries = SpreadsheetImport.Read(sheets[0], mapping, Dutch, "ing.csv", "Imported").Entries;
        Assert.Equal(new DateOnly(2026, 5, 2), entries[0].Date);
        Assert.Equal(23.45m, entries[0].Amount);
        Assert.Equal(EntryType.Expense, entries[0].Type);
        Assert.Equal("Albert Heijn 1234 · Pasvolgnr: 001", entries[0].Description);
        Assert.Equal(3100m, entries[1].Amount);
        Assert.Equal(EntryType.Income, entries[1].Type);
        Assert.Equal("Imported", entries[1].Category!.Name);
    }

    [Fact]
    public void One_signed_amount_column_gives_the_type_by_its_sign()
    {
        var entries = Entries(
            "Datum,Bedrag,Omschrijving\n" +
            "2026-05-02,\"-12,50\",Lunch\n" +
            "2026-05-03,\"+1.250,00\",Bonus\n" +
            "2026-05-04,\"(7,00)\",Fee\n" +
            "2026-05-05,8.00-,Trailing minus\n", Dutch);

        Assert.Equal([12.50m, 1250m, 7m, 8m], entries.Select(e => e.Amount));
        Assert.Equal([EntryType.Expense, EntryType.Income, EntryType.Expense, EntryType.Expense], entries.Select(e => e.Type));
    }

    [Fact]
    public void Separate_income_and_expense_columns()
    {
        var (sheets, mapping) = TransferSupport.Sheet(
            "Date,Details,Money in,Money out,Balance\n" +
            "02/05/2026,Salary,\"1,500.00\",,\"2,000.00\"\n" +
            "03/05/2026,Groceries,,45.20,\"1,954.80\"\n" +
            "04/05/2026,Refund,5.00,,\"1,959.80\"\n");

        Assert.Equal([ColumnRole.Date, ColumnRole.Description, ColumnRole.Income, ColumnRole.Expense, ColumnRole.Ignore], mapping.Roles);
        var entries = SpreadsheetImport.Read(sheets[0], mapping, Dutch, "bank.csv", "Imported").Entries;
        Assert.Equal([1500m, 45.20m, 5m], entries.Select(e => e.Amount));
        Assert.Equal([EntryType.Income, EntryType.Expense, EntryType.Income], entries.Select(e => e.Type));
        Assert.Equal(new DateOnly(2026, 5, 2), entries[0].Date);
    }

    [Fact]
    public void Debit_and_credit_as_a_column_of_their_own()
    {
        var entries = Entries(
            "Booking date;Description;Amount;D/C\n" +
            "2026-05-02;Shop;12.00;D\n" +
            "2026-05-03;Pay;100.00;C\n" +
            "2026-05-04;Odd;5.00;maybe\n");

        Assert.Equal([EntryType.Expense, EntryType.Income], entries.Take(2).Select(e => e.Type));
        Assert.Equal("Saldo can't tell whether “{0}” is income or expense.", entries[2].Problem!.Key);
    }

    [Fact]
    public void The_column_names_need_not_be_in_the_first_row()
    {
        var (_, mapping) = TransferSupport.Sheet(
            "Account statement\n" +
            "Account,NL00BANK0123456789\n" +
            "\n" +
            "Date,Description,Amount\n" +
            "2026-05-02,Shop,-12\n" +
            "2026-05-03,Pay,100\n");

        Assert.Equal(2, mapping.HeaderRow); // the blank line is not a row
        Assert.Equal([ColumnRole.Date, ColumnRole.Description, ColumnRole.Amount], mapping.Roles);
    }

    [Fact]
    public void A_file_without_column_names_is_guessed_from_what_is_in_it()
    {
        var (_, mapping) = TransferSupport.Sheet(
            "2026-05-02,Supermarket on the corner,-12.40\n" +
            "2026-05-03,Salary,2500\n" +
            "2026-05-04,Bakery,-3.10\n");

        Assert.Null(mapping.HeaderRow);
        Assert.Equal([ColumnRole.Date, ColumnRole.Description, ColumnRole.Amount], mapping.Roles);
    }

    [Theory]
    [InlineData("13-05-2026", 2026, 5, 13)]
    [InlineData("2026-05-13", 2026, 5, 13)]
    [InlineData("13.5.2026", 2026, 5, 13)]
    [InlineData("13/05/26", 2026, 5, 13)]
    [InlineData("20260513", 2026, 5, 13)]
    [InlineData("2026-05-13 14:30:00", 2026, 5, 13)]
    [InlineData("2026-05-13T14:30:00Z", 2026, 5, 13)]
    [InlineData("13 May 2026", 2026, 5, 13)]
    [InlineData("13 mei 2026", 2026, 5, 13)]
    [InlineData("May 13, 2026", 2026, 5, 13)]
    [InlineData("46155", 2026, 5, 13)]
    public void Dates_in_every_common_form(string text, int year, int month, int day)
    {
        var reader = new DateReader(Dutch).For([new ImportCell(text)]);
        Assert.True(reader.TryRead(new ImportCell(text), out var date), text);
        Assert.Equal(new DateOnly(year, month, day), date);
    }

    [Fact]
    public void The_order_of_day_and_month_is_settled_by_the_whole_column()
    {
        // 05/02 alone could be either; 25/02 says the column is day first.
        var column = new[] { "05/02/2026", "25/02/2026" }.Select(t => new ImportCell(t)).ToList();
        var reader = new DateReader(American).For(column);
        Assert.True(reader.TryRead(column[0], out var date));
        Assert.Equal(new DateOnly(2026, 2, 5), date);

        // And month first when a second number over 12 says so, whatever the settings.
        var american = new[] { "05/02/2026", "02/25/2026" }.Select(t => new ImportCell(t)).ToList();
        reader = new DateReader(Dutch).For(american);
        Assert.True(reader.TryRead(american[0], out date));
        Assert.Equal(new DateOnly(2026, 5, 2), date);

        // With nothing to tell, the user's own date format decides.
        reader = new DateReader(American).For([new ImportCell("05/02/2026")]);
        Assert.True(reader.TryRead(new ImportCell("05/02/2026"), out date));
        Assert.Equal(new DateOnly(2026, 5, 2), date);
    }

    [Theory]
    [InlineData("1.234,56", 1234.56)]
    [InlineData("1,234.56", 1234.56)]
    [InlineData("€ 12,50", 12.50)]
    [InlineData("12,50 EUR", 12.50)]
    [InlineData("1 234,56", 1234.56)]
    [InlineData("1'234.56", 1234.56)]
    [InlineData("-0,99", -0.99)]
    public void Numbers_stored_as_text(string text, double expected)
    {
        var reader = new AmountReader(Dutch).For([new ImportCell(text)]);
        Assert.True(reader.TryRead(new ImportCell(text), out var amount), text);
        Assert.Equal((decimal)expected, amount);
    }

    [Fact]
    public void The_decimal_sign_is_settled_by_the_whole_column()
    {
        // "1.250" alone is ambiguous; "3.5" in the same column says the dot is the decimal sign.
        var column = new[] { "1.250", "3.5" }.Select(t => new ImportCell(t)).ToList();
        var reader = new AmountReader(Dutch).For(column);
        Assert.True(reader.TryRead(column[0], out var amount));
        Assert.Equal(1.25m, amount);

        // And with nothing to tell, the user's own decimal sign: a Dutch 1.250 is twelve hundred and fifty.
        reader = new AmountReader(Dutch).For([new ImportCell("1.250")]);
        Assert.True(reader.TryRead(new ImportCell("1.250"), out amount));
        Assert.Equal(1250m, amount);
    }

    [Fact]
    public void A_spreadsheet_number_is_taken_as_it_is()
    {
        var reader = new AmountReader(Dutch);
        Assert.True(reader.TryRead(new ImportCell("1.255", Number: 1.255), out var amount));
        Assert.Equal(1.255m, amount);
    }

    [Fact]
    public void Excel_serial_dates_as_numbers_and_as_dates()
    {
        var reader = new DateReader(Dutch);
        Assert.True(reader.TryRead(new ImportCell("46155", Number: 46155), out var date));
        Assert.Equal(new DateOnly(2026, 5, 13), date);
        Assert.True(reader.TryRead(new ImportCell("2026-05-13", Date: new DateTime(2026, 5, 13)), out date));
        Assert.Equal(new DateOnly(2026, 5, 13), date);
        Assert.False(reader.TryRead(new ImportCell("12", Number: 12), out _)); // 1900: too early to be meant
    }

    [Fact]
    public void Setting_a_role_takes_it_from_the_column_that_had_it()
    {
        var mapping = new ColumnMapping(0, 0, [ColumnRole.Date, ColumnRole.Amount, ColumnRole.Description, ColumnRole.Description]);

        var moved = mapping.With(2, ColumnRole.Date);
        Assert.Equal([ColumnRole.Ignore, ColumnRole.Amount, ColumnRole.Date, ColumnRole.Description], moved.Roles);

        var split = mapping.With(3, ColumnRole.Income);
        Assert.Equal([ColumnRole.Date, ColumnRole.Ignore, ColumnRole.Description, ColumnRole.Income], split.Roles);
        Assert.Equal("Choose which column holds the date.", moved.With(2, ColumnRole.Ignore).Missing());
    }

    [Fact]
    public void Long_descriptions_and_names_are_shortened_and_said_so()
    {
        var entries = Entries($"Date,Description,Amount,Category\n2026-05-02,{new string('x', 600)},-1,{new string('c', 70)}\n");

        Assert.Equal(500, entries[0].Description!.Length);
        Assert.Equal(60, entries[0].Category!.Name.Length);
        Assert.NotNull(entries[0].Remark);
    }

    [Fact]
    public void The_separator_is_found()
    {
        Assert.Equal(';', Csv.FindSeparator("a;b;c\n1;2,5;3\n"));
        Assert.Equal('\t', Csv.FindSeparator("a\tb\tc\n1\t2,5\t3\n"));
        Assert.Equal(',', Csv.FindSeparator("a,b,c\n\"1;2\",2,3\n"));
    }

    [Fact]
    public void Quoted_fields_keep_their_commas_quotes_and_line_breaks()
    {
        var writer = new StringWriter();
        Csv.WriteLine(writer, ["plain", "a, b", "say \"hi\"", "two\r\nlines", " edge "]);
        var rows = Csv.Read(writer.ToString());
        Assert.Equal(["plain", "a, b", "say \"hi\"", "two\r\nlines", " edge "], Assert.Single(rows));
    }

    [Fact]
    public void A_file_in_Windows_1252_is_read_too()
    {
        System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
        var bytes = System.Text.Encoding.GetEncoding(1252).GetBytes("Date,Description,Amount\n2026-05-02,Café,-3\n");
        var sheet = Assert.Single(SheetReader.Read(bytes, "old.csv"));
        Assert.Equal("Café", sheet.Rows[1][1].Text);
    }
}
