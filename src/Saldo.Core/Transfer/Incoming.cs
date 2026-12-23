using Saldo.Core.Entities;
using Saldo.Core.Enums;

namespace Saldo.Core.Transfer;

/// <summary>
/// Something the preview says about a row: why it is skipped or wants a look. <see cref="Key"/> is
/// the English sentence (a translation key) and <see cref="Args"/> fill it, as with
/// <see cref="UserErrorException"/>.
/// </summary>
public sealed record ImportNote(string Key, params object?[] Args)
{
    public override string ToString() => Args.Length == 0 ? Key : string.Format(System.Globalization.CultureInfo.InvariantCulture, Key, Args);
}

/// <summary>
/// What a file holds, read but not yet compared with the ledger: the same shape whether it came from
/// Saldo's own export (rows with their Uid and every detail) or from any spreadsheet (entries only,
/// categories by name). <see cref="ImportService.PlanAsync"/> sets it against the ledger.
/// </summary>
public sealed class IncomingData
{
    public required ImportSource Source { get; init; }

    public required string FileName { get; init; }

    public List<IncomingCategory> Categories { get; } = [];

    public List<IncomingEntry> Entries { get; } = [];

    public List<IncomingValuation> Valuations { get; } = [];

    public IncomingStartingBalance? StartingBalance { get; set; }

    /// <summary>The balance checks in a Saldo export (format version 2 on).</summary>
    public List<IncomingBalanceCheck> BalanceChecks { get; } = [];

    /// <summary>The settings in a Saldo export, the ones <see cref="SaldoExport.SettingIsCarried"/> lets through.</summary>
    public Dictionary<string, string> Settings { get; } = new(StringComparer.Ordinal);

    /// <summary>The category by name, made the first time it is asked for: how a spreadsheet's categories come in.</summary>
    public IncomingCategory CategoryNamed(string name)
    {
        var found = Categories.FirstOrDefault(c => c.Uid is null && Services.CategoryService.NameOrder.Equals(c.Name, name));
        if (found is null)
        {
            found = new IncomingCategory { Name = name };
            Categories.Add(found);
        }

        return found;
    }
}

public sealed class IncomingCategory
{
    public Guid? Uid { get; init; }

    public required string Name { get; init; }

    public PortfolioCategory Role { get; init; }

    public string? Color { get; init; }

    public bool IsArchived { get; init; }

    public DateTime? CreatedUtc { get; init; }

    public DateTime? ModifiedUtc { get; init; }

    public List<IncomingSubcategory> Subcategories { get; } = [];

    public IncomingSubcategory SubcategoryNamed(string name)
    {
        var found = Subcategories.FirstOrDefault(s => s.Uid is null && Services.CategoryService.NameOrder.Equals(s.Name, name));
        if (found is null)
        {
            found = new IncomingSubcategory { Name = name, Parent = this };
            Subcategories.Add(found);
        }

        return found;
    }

    public override string ToString() => Name;
}

public sealed class IncomingSubcategory
{
    public Guid? Uid { get; init; }

    public required string Name { get; init; }

    public required IncomingCategory Parent { get; init; }

    public bool IsArchived { get; init; }

    public decimal? YearlyRate { get; init; }

    public DateTime? CreatedUtc { get; init; }

    public DateTime? ModifiedUtc { get; init; }

    public override string ToString() => $"{Parent.Name} › {Name}";
}

public sealed class IncomingEntry
{
    /// <summary>Where it is in the file: the row number a spreadsheet shows, counting from 1.</summary>
    public required int Line { get; init; }

    public Guid? Uid { get; init; }

    public DateOnly Date { get; init; }

    /// <summary>Positive, whole cents.</summary>
    public decimal Amount { get; init; }

    /// <summary>What it was given as in another currency, with <see cref="OriginalCurrency"/>; null otherwise.</summary>
    public decimal? OriginalAmount { get; init; }

    public string? OriginalCurrency { get; init; }

    public EntryType Type { get; init; }

    /// <summary>Null when the row names none; the import then puts it in the category chosen for those.</summary>
    public IncomingCategory? Category { get; init; }

    public IncomingSubcategory? Subcategory { get; init; }

    public string? Description { get; init; }

    public bool IsOneTimeBigExpense { get; init; }

    public bool IsOpeningBalance { get; init; }

    public DateTime? CreatedUtc { get; init; }

    public DateTime? ModifiedUtc { get; init; }

    /// <summary>Why the row can't come in as it is; null when it can.</summary>
    public ImportNote? Problem { get; init; }

    /// <summary>Something worth knowing that does not stop it: a description shortened, say.</summary>
    public ImportNote? Remark { get; init; }

    /// <summary>The row as it stood in the file, for the preview of one that couldn't be read.</summary>
    public string? Raw { get; init; }
}

public sealed class IncomingValuation
{
    public required int Line { get; init; }

    public Guid? Uid { get; init; }

    public DateOnly Date { get; init; }

    public decimal Value { get; init; }

    /// <summary>What it was given as in another currency, with <see cref="OriginalCurrency"/>; null otherwise.</summary>
    public decimal? OriginalAmount { get; init; }

    public string? OriginalCurrency { get; init; }

    public required IncomingCategory Category { get; init; }

    public IncomingSubcategory? Subcategory { get; init; }

    public string? Notes { get; init; }

    public DateTime? CreatedUtc { get; init; }

    public DateTime? ModifiedUtc { get; init; }
}

public sealed class IncomingBalanceCheck
{
    public required int Line { get; init; }

    public Guid? Uid { get; init; }

    public DateOnly Date { get; init; }

    public decimal Amount { get; init; }

    /// <summary>What it was given as in another currency, with <see cref="OriginalCurrency"/>; null otherwise.</summary>
    public decimal? OriginalAmount { get; init; }

    public string? OriginalCurrency { get; init; }

    /// <summary>The places it was in, as the check stores them; null for a plain total.</summary>
    public string? Places { get; init; }

    public DateTime? CreatedUtc { get; init; }

    public DateTime? ModifiedUtc { get; init; }
}

public sealed class IncomingStartingBalance
{
    public Guid? Uid { get; init; }

    public DateOnly Date { get; init; }

    public decimal Amount { get; init; }

    /// <summary>What it was given as in another currency, with <see cref="OriginalCurrency"/>; null otherwise.</summary>
    public decimal? OriginalAmount { get; init; }

    public string? OriginalCurrency { get; init; }

    public DateTime? ModifiedUtc { get; init; }
}
