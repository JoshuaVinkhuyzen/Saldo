namespace Saldo.Core.Entities;

/// <summary>
/// One import: what it added (and, at the user's choice, which settings it changed), so it can be
/// undone as a whole (0.5.0). Local bookkeeping, not part of the ledger: it is never exported or
/// synced, and is forgotten 30 days after the import (<see cref="Transfer.ImportService.ForgetOldImportsAsync"/>),
/// when Undo is no longer offered. The rows themselves stay; only the note of where they came from goes.
/// </summary>
public class ImportBatch
{
    /// <summary>How long an import can be undone, and so how long it is remembered.</summary>
    public static readonly TimeSpan UndoableFor = TimeSpan.FromDays(30);

    public int Id { get; set; }

    public DateTime ImportedUtc { get; set; }

    /// <summary>The file's name as the user chose it ("bank.csv"), for the list of recent imports.</summary>
    public required string FileName { get; set; }

    /// <summary>Saldo's own export, or any other spreadsheet.</summary>
    public ImportSource Source { get; set; }

    /// <summary>How many entries it added: the list of recent imports says so without counting rows.</summary>
    public int EntryCount { get; set; }

    public List<ImportedRow> Rows { get; set; } = [];
}

public enum ImportSource
{
    /// <summary>A CSV or Excel file, read through the column-mapping step.</summary>
    Spreadsheet = 0,

    /// <summary>Saldo's own export (a zip), whose rows carry their Uid.</summary>
    SaldoExport = 1,
}

/// <summary>
/// One thing an import did: a row it added, found by its <see cref="RowKey"/> (a Uid), or a value it
/// changed (a setting, or a built-in category's name or colour), with the value from before. Undo
/// removes what was added and puts back what was changed, but leaves anything the user has changed
/// since: <see cref="Value"/> is what the import wrote, and a different value now means a later edit.
/// </summary>
public class ImportedRow
{
    public int Id { get; set; }

    public int BatchId { get; set; }

    public ImportBatch? Batch { get; set; }

    /// <summary>The table: Entries, Categories, Subcategories, PortfolioValuations, StartingBalances, BalanceChecks or AppSettings.</summary>
    public required string Table { get; set; }

    /// <summary>The row: its Uid in upper case, or a setting's key.</summary>
    public required string RowKey { get; set; }

    /// <summary>Null for a row added; the column for a value changed ("Name", "Color", or "Value" for a setting).</summary>
    public string? Column { get; set; }

    /// <summary>
    /// For a row added, its <see cref="ISyncable.ModifiedUtc"/> as imported, in the round-trip format;
    /// for a value changed, the value the import wrote.
    /// </summary>
    public string? Value { get; set; }

    /// <summary>For a value changed, what it was before; null when there was none (a setting not yet set).</summary>
    public string? PreviousValue { get; set; }
}
