namespace Saldo.Core.Safety;

/// <summary>One way the database after an update differs from the one before.</summary>
/// <param name="Table">The table.</param>
/// <param name="Row">The row's key (its Id, or a setting's Key), or null for the table as a whole.</param>
/// <param name="Column">The column, or null for the row as a whole.</param>
/// <param name="What">What happened, in a few words. Values are given only in <see cref="Before"/> and <see cref="After"/>.</param>
public sealed record InventoryDifference(string Table, string? Row, string? Column, string What, string? Before = null, string? After = null)
{
    /// <summary>Where and what, without the values: safe to print for a copy of someone's real data.</summary>
    public override string ToString() =>
        $"{Table}{(Row is null ? string.Empty : $" #{Row}")}{(Column is null ? string.Empty : $" .{Column}")}: {What}";
}

/// <summary>
/// Sets two inventories of one database side by side — before and after an update — and lists
/// every difference: a table, row or column that went, a value that changed, a row that appeared
/// in a table that was already there. Columns and tables an update adds are not differences.
/// <para>
/// What a migration changes on purpose is listed in <see cref="IntendedChanges"/>, each with the
/// migration that does it, and only excused when the database had not had that migration before.
/// Anything else is a difference, and a difference stops a release.
/// </para>
/// </summary>
public static class InventoryComparison
{
    /// <summary>A change a migration makes on purpose.</summary>
    /// <param name="Migration">The migration that makes it.</param>
    /// <param name="Why">What it is, for the report.</param>
    /// <param name="Excuses">Whether a difference is this change, given the inventory from before.</param>
    public sealed record IntendedChange(string Migration, string Why, Func<InventoryDifference, DatabaseInventory, bool> Excuses);

    /// <summary>Every change a migration makes on purpose. A new migration that changes or removes a stored value adds itself here.</summary>
    public static IReadOnlyList<IntendedChange> IntendedChanges { get; } =
    [
        new(
            "20261111202240_SyncIdentity",
            "Version 0.1's \"Uncategorized\" category (row 1) is removed when nothing ever used it.",
            (difference, before) =>
                difference is { Table: "Categories", Row: "1", Column: null, What: "row removed" }
                && before.Table("Categories")?.Rows.GetValueOrDefault("1") is { } row
                && row.GetValueOrDefault("Name") == "Uncategorized"),
    ];

    /// <summary>The differences, intended ones left out. Empty means everything came through as it was.</summary>
    public static IReadOnlyList<InventoryDifference> Compare(DatabaseInventory before, DatabaseInventory after) =>
        CompareAll(before, after).Where(d => !IsIntended(d, before)).ToList();

    /// <summary>The intended changes this update made, for the report.</summary>
    public static IReadOnlyList<(InventoryDifference Difference, IntendedChange Change)> Intended(DatabaseInventory before, DatabaseInventory after) =>
        CompareAll(before, after)
            .Select(d => (Difference: d, Change: FindIntended(d, before)))
            .Where(x => x.Change is not null)
            .Select(x => (x.Difference, x.Change!))
            .ToList();

    private static bool IsIntended(InventoryDifference difference, DatabaseInventory before) => FindIntended(difference, before) is not null;

    private static IntendedChange? FindIntended(InventoryDifference difference, DatabaseInventory before) =>
        IntendedChanges.FirstOrDefault(c => !before.Migrations.Contains(c.Migration, StringComparer.Ordinal) && c.Excuses(difference, before));

    private static IEnumerable<InventoryDifference> CompareAll(DatabaseInventory before, DatabaseInventory after)
    {
        foreach (var (name, old) in before.Tables)
        {
            if (after.Table(name) is not { } now)
            {
                yield return new InventoryDifference(name, null, null, "table removed", old.Count.ToString(System.Globalization.CultureInfo.InvariantCulture), null);
                continue;
            }

            foreach (var column in old.Columns.Where(c => !now.Has(c)))
            {
                yield return new InventoryDifference(name, null, column, "column removed");
            }

            foreach (var (key, row) in old.Rows)
            {
                if (!now.Rows.TryGetValue(key, out var newRow))
                {
                    yield return new InventoryDifference(name, key, null, "row removed");
                    continue;
                }

                foreach (var (column, value) in row)
                {
                    if (newRow.TryGetValue(column, out var newValue) && !string.Equals(value, newValue, StringComparison.Ordinal))
                    {
                        yield return new InventoryDifference(name, key, column, "value changed", value, newValue);
                    }
                }
            }

            foreach (var key in now.Rows.Keys.Where(k => !old.Rows.ContainsKey(k)))
            {
                yield return new InventoryDifference(name, key, null, "row added");
            }
        }
    }
}
