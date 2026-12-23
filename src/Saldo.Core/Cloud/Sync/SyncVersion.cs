using System.Security.Cryptography;
using System.Text;

namespace Saldo.Core.Cloud.Sync;

/// <summary>The tables sync carries, by the names their rows' <see cref="Entities.DeletedRecord.Kind"/> uses.</summary>
public static class SyncTables
{
    public const string Categories = "Categories";
    public const string Subcategories = "Subcategories";
    public const string Entries = "Entries";
    public const string Valuations = "PortfolioValuations";
    public const string StartingBalances = "StartingBalances";
    public const string BalanceChecks = "BalanceChecks";

    /// <summary>The settings <see cref="Transfer.SaldoExport.SettingIsCarried"/> lets travel; the formats as one item.</summary>
    public const string Settings = "AppSettings";

    /// <summary>The key the formats travel under: they are one choice, applied together or not at all.</summary>
    public const string FormatsKey = "Format.*";

    /// <summary>Rows with a Uid, parents before children.</summary>
    public static readonly string[] Rows = [Categories, Subcategories, Entries, Valuations, StartingBalances, BalanceChecks];

    public static bool IsRow(string table) => Array.IndexOf(Rows, table) >= 0;

    /// <summary>
    /// Whether sync shares this item. A setting that is no longer carried (the theme, from 0.6.0)
    /// is left out on every side: what an older Saldo still sends is ignored, and what this
    /// device synced before is forgotten rather than counted as removed, so nothing is taken from
    /// a device still on 0.5.0.
    /// </summary>
    public static bool IsShared(SyncKey key) =>
        key.Table != Settings || key.Key == FormatsKey || Transfer.SaldoExport.SettingIsCarried(key.Key);
}

/// <summary>One row (or setting) as sync knows it: a table and its Uid (or a setting's key).</summary>
public readonly record struct SyncKey(string Table, string Key)
{
    public override string ToString() => $"{Table}/{Key}";
}

/// <summary>
/// One version of a row: what it holds (every column, the row's references as the Uids they point
/// at), which changes it includes (<see cref="Versions"/>), and when it was made by the clock of
/// the device that made it (<see cref="Stamp"/>, the row's own change time). A row removed for
/// good is a version too: <see cref="Deleted"/>, with no values.
/// </summary>
public sealed class SyncVersion
{
    /// <summary>The columns that say when, not what: two versions that differ only there hold the same.</summary>
    private static readonly HashSet<string> TimeColumns = ["ModifiedUtc", "DeletedUtc"];

    private string? _hash;
    private string? _meaning;

    public SyncVersion(SyncKey key, VersionVector versions, long stamp, bool deleted, IReadOnlyDictionary<string, string?>? values)
    {
        Key = key;
        Versions = versions;
        Stamp = stamp;
        Deleted = deleted;
        Values = deleted ? null : new SortedDictionary<string, string?>(values!.ToDictionary(), StringComparer.Ordinal);
    }

    public SyncKey Key { get; }

    public VersionVector Versions { get; }

    /// <summary>The change time in ticks (UTC): the row's ModifiedUtc, or when it was removed.</summary>
    public long Stamp { get; }

    /// <summary>Removed for good.</summary>
    public bool Deleted { get; }

    /// <summary>The columns by name; null when removed.</summary>
    public IReadOnlyDictionary<string, string?>? Values { get; }

    public string? this[string column] => Values?.GetValueOrDefault(column);

    /// <summary>Removed for good, or an entry in the bin: either way not in the ledger.</summary>
    public bool IsGone => Deleted || this["Deleted"] == "true";

    /// <summary>Everything it holds, its change time included: a row whose hash differs from the last sync's was changed here.</summary>
    public string Hash => _hash ??= Deleted ? "deleted" : HashOf(Values!, includeTimes: true);

    /// <summary>What it holds, its change time left out: two versions with the same meaning are no conflict.</summary>
    public string Meaning => _meaning ??= IsGone ? "gone" : HashOf(Values!, includeTimes: false);

    public SyncVersion WithVersions(VersionVector versions) => new(Key, versions, Stamp, Deleted, Values);

    /// <summary>The same row with some values changed (by a rule: a merged category, a reference pointed elsewhere).</summary>
    public SyncVersion WithValues(VersionVector versions, IReadOnlyDictionary<string, string?> changes)
    {
        var values = new Dictionary<string, string?>(Values!, StringComparer.Ordinal);
        foreach (var (column, value) in changes)
        {
            values[column] = value;
        }

        return new SyncVersion(Key, versions, Stamp, false, values);
    }

    /// <summary>The row removed for good, at <paramref name="stamp"/>.</summary>
    public SyncVersion AsDeleted(VersionVector versions, long stamp) => new(Key, versions, stamp, true, null);

    private static string HashOf(IReadOnlyDictionary<string, string?> values, bool includeTimes)
    {
        var text = new StringBuilder();
        foreach (var (column, value) in values)
        {
            if (!includeTimes && TimeColumns.Contains(column))
            {
                continue;
            }

            text.Append(column).Append('=').Append(value is null ? "\u0000" : value.Replace("\n", "\n ", StringComparison.Ordinal)).Append('\n');
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())), 0, 16);
    }
}
