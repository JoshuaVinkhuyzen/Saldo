using System.Globalization;
using Microsoft.Data.Sqlite;

namespace Saldo.Core.Safety;

/// <summary>
/// Everything a Saldo database holds, read with plain SQL from a file opened read-only: every row
/// of every table, value for value as stored. It reads a database of any version, older or newer
/// than this one, because it asks for no column by name except where it says so
/// (<see cref="InventoryFigures"/>).
/// <para>
/// Taken before and after an update and compared (<see cref="InventoryComparison"/>), it shows
/// whether anything was lost or changed. The golden-database tests do that for every released
/// version, and <c>tools/inventory.cs</c> does it for a copy of real data before a release.
/// </para>
/// </summary>
public sealed class DatabaseInventory
{
    private DatabaseInventory(string path, IReadOnlyList<string> migrations, IReadOnlyDictionary<string, TableSnapshot> tables)
    {
        Path = path;
        Migrations = migrations;
        Tables = tables;
    }

    public string Path { get; }

    /// <summary>The migrations the database says it has, in the order applied.</summary>
    public IReadOnlyList<string> Migrations { get; }

    /// <summary>Saldo's own tables by name; SQLite's and EF Core's bookkeeping tables are left out.</summary>
    public IReadOnlyDictionary<string, TableSnapshot> Tables { get; }

    /// <summary>The table, or null when this version of the database has none by that name.</summary>
    public TableSnapshot? Table(string name) => Tables.GetValueOrDefault(name);

    /// <summary>The settings, key by key, as stored.</summary>
    public IReadOnlyDictionary<string, string?> Settings =>
        Table("AppSettings")?.Rows.ToDictionary(r => r.Key, r => r.Value.GetValueOrDefault("Value"), StringComparer.Ordinal)
        ?? new Dictionary<string, string?>();

    /// <summary>Reads the database at <paramref name="path"/> without changing it: opened read-only, not pooled.</summary>
    public static DatabaseInventory Read(string path)
    {
        var full = System.IO.Path.GetFullPath(path);
        if (!File.Exists(full))
        {
            throw new FileNotFoundException("There is no database there.", full);
        }

        using var connection = OpenReadOnly(full);
        connection.Open();

        var migrations = new List<string>();
        if (TableExists(connection, "__EFMigrationsHistory"))
        {
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT MigrationId FROM \"__EFMigrationsHistory\" ORDER BY MigrationId";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                migrations.Add(reader.GetString(0));
            }
        }

        var names = new List<string>();
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table' ORDER BY name";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                var name = reader.GetString(0);
                if (!name.StartsWith("sqlite_", StringComparison.Ordinal) && !name.StartsWith("__EF", StringComparison.Ordinal))
                {
                    names.Add(name);
                }
            }
        }

        var tables = new SortedDictionary<string, TableSnapshot>(StringComparer.Ordinal);
        foreach (var name in names)
        {
            tables[name] = ReadTable(connection, name);
        }

        return new DatabaseInventory(full, migrations, tables);
    }

    /// <summary>
    /// A connection that cannot write: SQLite refuses any change, and creates no file of its own
    /// except the shared-memory index a database in write-ahead mode needs to be read at all.
    /// </summary>
    public static SqliteConnection OpenReadOnly(string path) => new(ReadOnlyConnectionString(path));

    public static string ReadOnlyConnectionString(string path) => new SqliteConnectionStringBuilder
    {
        DataSource = System.IO.Path.GetFullPath(path),
        Mode = SqliteOpenMode.ReadOnly,
        Pooling = false,
    }.ToString();

    private static bool TableExists(SqliteConnection connection, string name)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = $name";
        command.Parameters.AddWithValue("$name", name);
        return Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture) > 0;
    }

    private static TableSnapshot ReadTable(SqliteConnection connection, string name)
    {
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT * FROM \"{name.Replace("\"", "\"\"", StringComparison.Ordinal)}\" ORDER BY rowid";
        using var reader = command.ExecuteReader();

        var columns = Enumerable.Range(0, reader.FieldCount).Select(reader.GetName).ToList();

        // Rows are known by their Id; settings by their Key; anything else by its place.
        var keyColumn = columns.FirstOrDefault(c => c is "Id") ?? columns.FirstOrDefault(c => c is "Key");
        var rows = new SortedDictionary<string, IReadOnlyDictionary<string, string?>>(KeyOrder.Instance);
        var place = 0;
        while (reader.Read())
        {
            var values = new Dictionary<string, string?>(StringComparer.Ordinal);
            for (var i = 0; i < reader.FieldCount; i++)
            {
                values[columns[i]] = AsText(reader.GetValue(i));
            }

            var key = keyColumn is null ? (place++).ToString(CultureInfo.InvariantCulture) : values[keyColumn] ?? string.Empty;
            rows[key] = values;
        }

        return new TableSnapshot(name, columns, rows);
    }

    /// <summary>A stored value as text, exactly: amounts are TEXT in Saldo and stay as written.</summary>
    private static string? AsText(object value) => value switch
    {
        DBNull => null,
        byte[] bytes => "x'" + Convert.ToHexString(bytes) + "'",
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString(),
    };

    /// <summary>Numeric keys in numeric order, so a report lists row 2 before row 10.</summary>
    private sealed class KeyOrder : IComparer<string>
    {
        public static readonly KeyOrder Instance = new();

        public int Compare(string? x, string? y) =>
            long.TryParse(x, out var a) && long.TryParse(y, out var b) ? a.CompareTo(b) : string.CompareOrdinal(x, y);
    }
}

/// <summary>One table: its columns, and its rows by key (the Id, or a setting's Key).</summary>
public sealed record TableSnapshot(
    string Name,
    IReadOnlyList<string> Columns,
    IReadOnlyDictionary<string, IReadOnlyDictionary<string, string?>> Rows)
{
    public int Count => Rows.Count;

    public bool Has(string column) => Columns.Contains(column, StringComparer.Ordinal);
}
