using Saldo.Core.Entities;
using Saldo.Core.Enums;

namespace Saldo.Core.Transfer;

/// <summary>Where a category from the file goes: into one the ledger has, or a new one.</summary>
/// <param name="ExistingId">The ledger's category; null to create one.</param>
public readonly record struct CategoryChoice(int? ExistingId)
{
    public static CategoryChoice Create => new(null);

    public static CategoryChoice Into(int categoryId) => new(categoryId);

    public bool Creates => ExistingId is null;
}

/// <summary>What the user decided on the preview. Anything not decided takes the plan's default.</summary>
public sealed class ImportChoices
{
    /// <summary>Per category from the file: create it, or put its rows in one the ledger has.</summary>
    public Dictionary<IncomingCategory, CategoryChoice> Categories { get; } = [];

    /// <summary>Rows ticked or unticked by hand, by their line.</summary>
    public Dictionary<int, bool> Ticked { get; } = [];

    /// <summary>
    /// A Saldo export only: take its settings, and its names and colours for Investment, Pension and
    /// Debt, over the ledger's own. Off unless the user chooses it; undone with the import.
    /// </summary>
    public bool ApplySettings { get; set; }
}

public enum PlannedStatus
{
    /// <summary>Comes in.</summary>
    New,

    /// <summary>The ledger has an entry with the same date, amount, type and description: unticked until the user says otherwise.</summary>
    LikelyDuplicate,

    /// <summary>A row of Saldo's own whose Uid the ledger already has.</summary>
    AlreadyThere,

    /// <summary>Can't come in, for the reason in the note.</summary>
    Skipped,
}

/// <summary>How a category from the file was matched.</summary>
public enum CategoryMatch
{
    /// <summary>The ledger has the very row (the same Uid): nothing to decide.</summary>
    Same,

    /// <summary>Investment, Pension or Debt in the file, matched to the ledger's own by its role.</summary>
    Role,

    /// <summary>Into one the ledger has: the one of the same name, or the user's choice.</summary>
    Existing,

    /// <summary>A new category.</summary>
    New,
}

public sealed class PlannedCategory
{
    public required IncomingCategory Incoming { get; init; }

    public required CategoryMatch Match { get; init; }

    /// <summary>The ledger's category its rows go into; null for a new one.</summary>
    public int? ExistingId { get; init; }

    /// <summary>The name its rows show under: the ledger's category's, or the new one's.</summary>
    public required string TargetName { get; init; }

    /// <summary>The role of where the rows go.</summary>
    public PortfolioCategory TargetRole { get; init; }

    /// <summary>Whether the user decides where it goes (not for <see cref="CategoryMatch.Same"/> or <see cref="CategoryMatch.Role"/>).</summary>
    public bool IsChoice => Match is CategoryMatch.Existing or CategoryMatch.New;

    /// <summary>Whether a new category may be made under its name: not when the ledger has one of that name.</summary>
    public bool CanCreate { get; init; }

    /// <summary>How many of the file's entries are in it.</summary>
    public int EntryCount { get; init; }

    /// <summary>Its subcategories that the import would create, by name: those with a row going in, or all of them from a Saldo export.</summary>
    public List<string> NewSubcategories { get; } = [];

    /// <summary>Whether the import makes it: a new one with something going in, or any new one from a Saldo export.</summary>
    public bool WillCreate { get; set; }
}

public sealed class PlannedEntry
{
    public required IncomingEntry Incoming { get; init; }

    public required PlannedStatus Status { get; init; }

    /// <summary>Whether it comes in: ticked.</summary>
    public required bool Included { get; init; }

    /// <summary>Whether the user may tick or untick it.</summary>
    public bool CanTick => Status is PlannedStatus.New or PlannedStatus.LikelyDuplicate;

    /// <summary>Why it is skipped or wants a look; else a remark, or null.</summary>
    public ImportNote? Note { get; init; }

    /// <summary>Where it goes: "Food" or "Food › Lunch"; empty for a row that can't be read.</summary>
    public string Where { get; init; } = string.Empty;
}

public sealed class PlannedValuation
{
    public required IncomingValuation Incoming { get; init; }

    public required PlannedStatus Status { get; init; }

    public ImportNote? Note { get; init; }
}

public sealed class PlannedBalanceCheck
{
    public required IncomingBalanceCheck Incoming { get; init; }

    public required PlannedStatus Status { get; init; }

    public ImportNote? Note { get; init; }
}

/// <summary>A value the import would change when <see cref="ImportChoices.ApplySettings"/> is on.</summary>
/// <param name="Table">AppSettings, or Categories for a built-in's name or colour.</param>
/// <param name="Key">The setting's key, or the category's Uid.</param>
/// <param name="Column">"Value" for a setting; "Name" or "Color" for a category.</param>
/// <param name="Label">What it is, for the preview: the key, or the category's name now.</param>
public sealed record PlannedChange(string Table, string Key, string Column, string Label, string? Before, string After);

/// <summary>
/// The preview of one import: what would come in, what not and why, and the decisions it needs.
/// Nothing is written until <see cref="ImportService.ApplyAsync"/>, which works the plan out
/// afresh with the same choices, so the ledger cannot have changed under it.
/// </summary>
public sealed class ImportPlan
{
    public required IncomingData Data { get; init; }

    public List<PlannedCategory> Categories { get; } = [];

    public List<PlannedEntry> Entries { get; } = [];

    public List<PlannedValuation> Valuations { get; } = [];

    public PlannedStatus? StartingBalance { get; set; }

    public ImportNote? StartingBalanceNote { get; set; }

    public List<PlannedBalanceCheck> BalanceChecks { get; } = [];

    public int BalanceChecksToAdd => BalanceChecks.Count(c => c.Status == PlannedStatus.New);

    /// <summary>What "use this file's settings" would change. Empty when the file has none, or they match.</summary>
    public List<PlannedChange> Changes { get; } = [];

    public int EntriesToAdd => Entries.Count(e => e.Included);

    public int ValuationsToAdd => Valuations.Count(v => v.Status == PlannedStatus.New);

    public int CategoriesToCreate => Categories.Count(c => c.WillCreate);

    public int SubcategoriesToCreate => Categories.Sum(c => c.NewSubcategories.Count);

    public int Count(PlannedStatus status) => Entries.Count(e => e.Status == status);

    /// <summary>Whether importing would add or change anything at all.</summary>
    public bool HasAnything(bool applySettings) =>
        EntriesToAdd > 0 || ValuationsToAdd > 0 || StartingBalance == PlannedStatus.New || BalanceChecksToAdd > 0 || CategoriesToCreate > 0 || SubcategoriesToCreate > 0
        || (applySettings && Changes.Count > 0);
}

/// <summary>An import that can still be undone, for Settings' list.</summary>
public sealed record ImportRecord(int Id, DateTime ImportedUtc, string FileName, ImportSource Source, int Entries, int Others, bool ChangedSettings)
{
    /// <summary>The last moment it can be undone.</summary>
    public DateTime UndoableUntilUtc => ImportedUtc + ImportBatch.UndoableFor;
}

/// <summary>What an import did.</summary>
public sealed record ImportResult(int BatchId, int Entries, int Categories, int Subcategories, int Valuations, bool StartingBalance, int Changes)
{
    public int BalanceChecks { get; init; }
}

/// <summary>What undoing one did: removed, and kept because they were changed or used since.</summary>
public sealed record UndoResult(int EntriesRemoved, int EntriesKept, int OthersRemoved, int OthersKept, bool ChangedSettings);
