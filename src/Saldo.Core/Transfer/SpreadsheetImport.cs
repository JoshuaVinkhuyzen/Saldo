using Saldo.Core.Entities;
using Saldo.Core.Enums;
using Saldo.Core.Formatting;

namespace Saldo.Core.Transfer;

/// <summary>
/// Turns a sheet and its column mapping into <see cref="IncomingData"/>: every row of data an entry,
/// or a row with the reason it can't be one. Nothing here knows the ledger; the plan compares.
/// </summary>
public static class SpreadsheetImport
{
    /// <summary>Joins several description columns.</summary>
    public const string DescriptionJoin = " · ";

    /// <param name="fallbackCategory">
    /// What the category for rows that name none is called (in the user's language): the import puts
    /// them there unless the user chooses another.
    /// </param>
    public static IncomingData Read(ImportSheet sheet, ColumnMapping mapping, FormatSettings formats, string fileName, string fallbackCategory)
    {
        var data = new IncomingData { Source = ImportSource.Spreadsheet, FileName = fileName };
        var first = mapping.FirstDataRow;
        var rows = sheet.Rows.Skip(first).ToList();

        IEnumerable<ImportCell> Column(int c) => rows.Select(r => c < r.Length ? r[c] : ImportCell.Empty).Where(x => !x.IsEmpty);
        int? Single(ColumnRole role) => mapping.ColumnsWith(role).Cast<int?>().FirstOrDefault();

        var dateColumn = Single(ColumnRole.Date);
        var amountColumn = Single(ColumnRole.Amount);
        var incomeColumn = Single(ColumnRole.Income);
        var expenseColumn = Single(ColumnRole.Expense);
        var directionColumn = Single(ColumnRole.Direction);
        var categoryColumn = Single(ColumnRole.Category);
        var subcategoryColumn = Single(ColumnRole.Subcategory);
        var descriptionColumns = mapping.ColumnsWith(ColumnRole.Description).ToList();

        var dates = new DateReader(formats).For(dateColumn is { } d ? Column(d) : []);
        var amounts = new AmountReader(formats).For(new[] { amountColumn, incomeColumn, expenseColumn }.OfType<int>().SelectMany(Column));

        var mapped = mapping.Roles.Select((role, i) => (role, i)).Where(x => x.role != ColumnRole.Ignore).Select(x => x.i).ToList();

        for (var r = 0; r < rows.Count; r++)
        {
            var row = rows[r];
            ImportCell Cell(int? column) => column is { } c && c < row.Length ? row[c] : ImportCell.Empty;

            // A row with nothing in the columns that matter is a blank line or a note, not data.
            if (mapped.All(c => Cell(c).IsEmpty))
            {
                continue;
            }

            var line = first + r + 1;
            var raw = string.Join("; ", row.Select(c => c.Text.Trim()).Where(t => t.Length > 0));
            data.Entries.Add(ReadRow(data, Cell, line, raw, dates, amounts, dateColumn, amountColumn, incomeColumn, expenseColumn, directionColumn, categoryColumn, subcategoryColumn, descriptionColumns, fallbackCategory));
        }

        return data;
    }

    private static IncomingEntry ReadRow(
        IncomingData data,
        Func<int?, ImportCell> cell,
        int line,
        string raw,
        DateReader dates,
        AmountReader amounts,
        int? dateColumn,
        int? amountColumn,
        int? incomeColumn,
        int? expenseColumn,
        int? directionColumn,
        int? categoryColumn,
        int? subcategoryColumn,
        IReadOnlyList<int> descriptionColumns,
        string fallbackCategory)
    {
        IncomingEntry Problem(ImportNote note) => new() { Line = line, Problem = note, Raw = raw };

        // The date.
        var dateCell = cell(dateColumn);
        if (dateCell.IsEmpty)
        {
            return Problem(new ImportNote("There is no date."));
        }

        if (!dates.TryRead(dateCell, out var date))
        {
            return Problem(new ImportNote("Saldo can't read the date “{0}”.", dateCell.Text.Trim()));
        }

        // The amount, and which way it goes.
        decimal amount;
        EntryType type;
        if (amountColumn is not null)
        {
            var amountCell = cell(amountColumn);
            if (amountCell.IsEmpty)
            {
                return Problem(new ImportNote("There is no amount."));
            }

            if (!amounts.TryRead(amountCell, out var signed))
            {
                return Problem(new ImportNote("Saldo can't read the amount “{0}”.", amountCell.Text.Trim()));
            }

            if (directionColumn is not null)
            {
                var directionCell = cell(directionColumn);
                if (DirectionReader.Read(directionCell.Text) is not { } direction)
                {
                    return Problem(new ImportNote("Saldo can't tell whether “{0}” is income or expense.", directionCell.Text.Trim()));
                }

                type = direction;
                amount = Math.Abs(signed);
            }
            else
            {
                type = signed < 0 ? EntryType.Expense : EntryType.Income;
                amount = Math.Abs(signed);
            }
        }
        else
        {
            decimal Read(int? column, out bool unreadable, out string text)
            {
                var c = cell(column);
                text = c.Text.Trim();
                unreadable = false;
                if (c.IsEmpty)
                {
                    return 0m;
                }

                if (!amounts.TryRead(c, out var value))
                {
                    unreadable = true;
                    return 0m;
                }

                return Math.Abs(value);
            }

            var income = Read(incomeColumn, out var badIncome, out var incomeText);
            var expense = Read(expenseColumn, out var badExpense, out var expenseText);
            if (badIncome || badExpense)
            {
                return Problem(new ImportNote("Saldo can't read the amount “{0}”.", badIncome ? incomeText : expenseText));
            }

            if (Money.Round(income) != 0m && Money.Round(expense) != 0m)
            {
                return Problem(new ImportNote("It has both an income and an expense amount."));
            }

            (amount, type) = Money.Round(income) != 0m ? (income, EntryType.Income) : (expense, EntryType.Expense);
            if (cell(incomeColumn).IsEmpty && cell(expenseColumn).IsEmpty)
            {
                return Problem(new ImportNote("There is no amount."));
            }
        }

        if (amount > Money.Largest)
        {
            return Problem(new ImportNote("That amount is too large. The most Saldo accepts is {0}.", Money.Largest));
        }

        amount = Money.Round(amount);
        if (amount == 0m)
        {
            return Problem(new ImportNote("The amount is zero."));
        }

        // Category and subcategory, by name.
        ImportNote? remark = null;
        var categoryName = Name(cell(categoryColumn).Text, ref remark);
        var subcategoryName = Name(cell(subcategoryColumn).Text, ref remark);
        var category = data.CategoryNamed(categoryName ?? fallbackCategory);
        var subcategory = subcategoryName is null ? null : category.SubcategoryNamed(subcategoryName);

        var description = string.Join(
            DescriptionJoin,
            descriptionColumns.Select(c => Clean(cell(c).Text)).Where(t => t.Length > 0));
        if (description.Length > Entry.MaxDescriptionLength)
        {
            description = description[..Entry.MaxDescriptionLength].TrimEnd();
            remark ??= new ImportNote("The description was shortened to {0} characters.", Entry.MaxDescriptionLength);
        }

        return new IncomingEntry
        {
            Line = line,
            Date = date,
            Amount = amount,
            Type = type,
            Category = category,
            Subcategory = subcategory,
            Description = description.Length == 0 ? null : description,
            Remark = remark,
            Raw = raw,
        };
    }

    /// <summary>A category's or subcategory's name as it may be stored: trimmed, at most 60 characters; null when empty.</summary>
    private static string? Name(string text, ref ImportNote? remark)
    {
        var name = Clean(text);
        if (name.Length == 0)
        {
            return null;
        }

        if (name.Length > Category.MaxNameLength)
        {
            remark ??= new ImportNote("A name was shortened to {0} characters.", Category.MaxNameLength);
            name = name[..Category.MaxNameLength].TrimEnd();
        }

        return name;
    }

    /// <summary>Line breaks and runs of spaces, which spreadsheets keep in a cell, made one space.</summary>
    private static string Clean(string text) => string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
