using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Saldo.Core.Entities;

namespace Saldo.Core.Cloud.Sync;

/// <summary>
/// One device's file in the cloud (0.5.0): everything that device holds, every row with its
/// version, plus the conflicts it knows of. Each device writes only its own file, named after
/// itself and its counter, so two devices never write the same file, and a file that has not
/// changed is known from its name alone.
/// <para>
/// In the cloud it is JSON, compressed with gzip, then encrypted (<see cref="CloudCipher"/>). The
/// whole state, not a log of changes: a device offline for a month or a new one reads one file per
/// device and has everything, with nothing to replay and nothing to compact. A ledger of a few
/// thousand entries is a few hundred kilobytes.
/// </para>
/// </summary>
public sealed partial class SyncFileData
{
    /// <summary>The format's version. A file of a later one stops sync until Saldo is updated: it may hold what this Saldo can't keep.</summary>
    /// <remarks>2 (after 0.6.0) added what an amount was given as, and the places of a balance check: an older Saldo would drop it and send the row back without it.</remarks>
    public const int CurrentVersion = 2;

    public const string FormatName = "saldo-sync";

    private const string Prefix = "Saldo sync ";
    private const string Suffix = ".saldo";

    public string Format { get; set; } = FormatName;

    public int Version { get; set; } = CurrentVersion;

    public Guid Device { get; set; }

    /// <summary>What the device calls itself, for the other devices to show.</summary>
    public string? DeviceName { get; set; }

    public DateTime WrittenUtc { get; set; }

    public long Counter { get; set; }

    public List<SyncItemData> Items { get; set; } = [];

    public List<SyncConflictData> Conflicts { get; set; } = [];

    /// <summary>"Saldo sync 3f2a…(32 hex) 0000000012.saldo"</summary>
    public static string FileName(Guid device, long counter) =>
        $"{Prefix}{device:N} {counter.ToString("D10", CultureInfo.InvariantCulture)}{Suffix}";

    /// <summary>The device and counter a file name carries; null for a file that is not a sync file.</summary>
    public static (Guid Device, long Counter)? ParseName(string name)
    {
        var match = NamePattern().Match(name);
        return match.Success
            && Guid.TryParseExact(match.Groups[1].Value, "N", out var device)
            && long.TryParse(match.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var counter)
            ? (device, counter)
            : null;
    }

    [GeneratedRegex(@"^Saldo sync ([0-9a-f]{32}) ([0-9]{10,19})\.saldo$")]
    private static partial Regex NamePattern();

    /// <summary>The file's rows as versions.</summary>
    public Dictionary<SyncKey, SyncVersion> Versions()
    {
        var versions = new Dictionary<SyncKey, SyncVersion>();
        foreach (var item in Items)
        {
            var version = item.ToVersion();
            versions[version.Key] = version;
        }

        return versions;
    }

    /// <summary>Whether it holds a ledger worth asking about: an entry, a valuation, a subcategory or a starting balance.</summary>
    public bool HasData => Items.Any(i => !i.D && i.T is SyncTables.Entries or SyncTables.Valuations or SyncTables.Subcategories or SyncTables.StartingBalances or SyncTables.BalanceChecks);

    public async Task WriteAsync(Stream destination, CancellationToken ct = default)
    {
        await using var zip = new GZipStream(destination, CompressionLevel.Optimal, leaveOpen: true);
        await JsonSerializer.SerializeAsync(zip, this, SyncJson.Default.SyncFileData, ct);
    }

    /// <exception cref="CloudFileException">Not a sync file, or one of a later format.</exception>
    public static async Task<SyncFileData> ReadAsync(Stream source, CancellationToken ct = default)
    {
        SyncFileData? data;
        try
        {
            await using var zip = new GZipStream(source, CompressionMode.Decompress, leaveOpen: true);
            data = await JsonSerializer.DeserializeAsync(zip, SyncJson.Default.SyncFileData, ct);
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException or NotSupportedException)
        {
            throw new CloudFileException(CloudFileFault.Damaged, "The sync file could not be read.", ex);
        }

        if (data is null || data.Format != FormatName)
        {
            throw new CloudFileException(CloudFileFault.NotSaldo, "Not a sync file.");
        }

        if (data.Version > CurrentVersion)
        {
            throw new CloudFileException(CloudFileFault.FromNewerVersion, "The sync file was written by a newer Saldo.");
        }

        return data;
    }
}

/// <summary>One version of one row, as it travels: kept short, since a ledger has thousands.</summary>
public sealed class SyncItemData
{
    /// <summary>The table.</summary>
    public string T { get; set; } = string.Empty;

    /// <summary>The Uid, or a setting's key.</summary>
    public string K { get; set; } = string.Empty;

    /// <summary>The version vector.</summary>
    public string V { get; set; } = string.Empty;

    /// <summary>The change time, in ticks.</summary>
    public long S { get; set; }

    /// <summary>Removed for good.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool D { get; set; }

    /// <summary>The columns; absent when removed.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, string?>? C { get; set; }

    public static SyncItemData From(SyncVersion version) => new()
    {
        T = version.Key.Table,
        K = version.Key.Key,
        V = version.Versions.ToString(),
        S = version.Stamp,
        D = version.Deleted,
        C = version.Values?.ToDictionary(),
    };

    public SyncVersion ToVersion() => new(new SyncKey(T, K), VersionVector.Parse(V), S, D, D ? null : C ?? []);

    public string ToJson() => JsonSerializer.Serialize(this, SyncJson.Default.SyncItemData);

    public static SyncVersion? VersionFromJson(string? json) =>
        json is null ? null : JsonSerializer.Deserialize(json, SyncJson.Default.SyncItemData)?.ToVersion();
}

/// <summary>A conflict as it travels, so every device can show it and put the other side back.</summary>
public sealed class SyncConflictData
{
    public Guid Id { get; set; }

    public string T { get; set; } = string.Empty;

    public string K { get; set; } = string.Empty;

    public SyncConflictKind Kind { get; set; }

    public DateTime DetectedUtc { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SyncItemData? Lost { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SyncItemData? Won { get; set; }

    public SyncConflictStatus Status { get; set; }

    public DateTime StatusUtc { get; set; }

    public static SyncConflictData From(SyncConflict conflict) => new()
    {
        Id = conflict.Id,
        T = conflict.Table,
        K = conflict.RowKey,
        Kind = conflict.Kind,
        DetectedUtc = conflict.DetectedUtc,
        Lost = conflict.Lost is null ? null : JsonSerializer.Deserialize(conflict.Lost, SyncJson.Default.SyncItemData),
        Won = conflict.Won is null ? null : JsonSerializer.Deserialize(conflict.Won, SyncJson.Default.SyncItemData),
        Status = conflict.Status,
        StatusUtc = conflict.StatusUtc,
    };
}

/// <summary>What this device keeps about sync outside the database, for Settings: a restore must not bring back another moment's status.</summary>
public sealed class SyncLocalState
{
    public DateTime? LastAttemptUtc { get; set; }

    public DateTime? LastSyncUtc { get; set; }

    public SyncIssue? Issue { get; set; }

    /// <summary>Both this device and the cloud hold data: the user chooses how to join.</summary>
    public bool NeedsChoice { get; set; }

    /// <summary>
    /// While <see cref="NeedsChoice"/>: what each side holds, so the question can say it (0.6.0).
    /// Null in a state file written by 0.5.0; the question is asked without the figures then.
    /// </summary>
    public JoinSummary? Join { get; set; }

    /// <summary>The other devices, by the names they give themselves.</summary>
    public List<string> OtherDevices { get; set; } = [];

    /// <summary>Other devices whose files are locked with another passphrase: they haven't been given the new one yet.</summary>
    public int DevicesOnOtherPassphrase { get; set; }

    public static SyncLocalState Load(string path, Diagnostics.ILog? log)
    {
        try
        {
            if (File.Exists(path))
            {
                return JsonSerializer.Deserialize(File.ReadAllText(path), SyncJson.Default.SyncLocalState) ?? new SyncLocalState();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            log?.Error("The sync state could not be read; starting from nothing.", ex);
        }

        return new SyncLocalState();
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var partial = path + ".partial";
        File.WriteAllText(partial, JsonSerializer.Serialize(this, SyncJson.Default.SyncLocalState));
        File.Move(partial, path, overwrite: true);
    }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, UseStringEnumConverter = true)]
[JsonSerializable(typeof(SyncFileData))]
[JsonSerializable(typeof(SyncItemData))]
[JsonSerializable(typeof(SyncConflictData))]
[JsonSerializable(typeof(SyncLocalState))]
[JsonSerializable(typeof(JoinSummary))]
public sealed partial class SyncJson : JsonSerializerContext;

/// <summary>
/// What this device and the cloud each hold, when a device with data first meets a cloud with
/// data (0.6.0): the entries on each side, when this device's data last changed, and when the
/// cloud's was last written and by which devices. The user decides with it which to keep.
/// </summary>
public sealed class JoinSummary
{
    public int LocalEntries { get; set; }

    public DateTime? LocalChangedUtc { get; set; }

    public int CloudEntries { get; set; }

    public DateTime? CloudWrittenUtc { get; set; }

    public List<string> CloudDevices { get; set; } = [];
}
