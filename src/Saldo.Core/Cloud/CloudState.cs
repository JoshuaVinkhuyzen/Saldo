using System.Text.Json;
using System.Text.Json.Serialization;
using Saldo.Core.Diagnostics;

namespace Saldo.Core.Cloud;

/// <summary>What stopped the last cloud backup, as the user is told it.</summary>
public enum CloudIssue
{
    /// <summary>No connection: it waits and tries again; nothing to do.</summary>
    Offline,

    /// <summary>The sign-in was withdrawn or ran out: sign in again.</summary>
    NotSignedIn,

    /// <summary>The storage is full.</summary>
    Full,

    /// <summary>Another device changed the passphrase: type the new one here.</summary>
    PassphraseChanged,

    /// <summary>Anything else; the details are in the log.</summary>
    Failed,

    /// <summary>The user's own server showed another certificate than the one trusted.</summary>
    Untrusted,
}

/// <summary>
/// This device's link to the cloud: where it backs up, as whom, and how the last backup went. A
/// small file in the data folder (<c>Cloud\state.json</c>), not a setting in the database: it
/// belongs to the device, so restoring a backup must not bring an old one back. Nothing secret is
/// in it (<see cref="SecretStore"/> keeps those).
/// </summary>
public sealed class CloudState
{
    /// <summary>The connector in use (<see cref="ICloudConnector.Id"/>); null when none is.</summary>
    public string? Connector { get; set; }

    /// <summary>Who is signed in, as the user knows the account: an e-mail address, or the test folder.</summary>
    public string? Account { get; set; }

    /// <summary>When a backup last went up.</summary>
    public DateTime? LastBackupUtc { get; set; }

    /// <summary>When the cloud was last known to hold the data as it is: a backup went up, or there was nothing new.</summary>
    public DateTime? LastCheckedUtc { get; set; }

    /// <summary>A hash of the data last backed up, so an unchanged ledger is not uploaded again each day.</summary>
    public string? LastSnapshotHash { get; set; }

    /// <summary>How many backups the cloud held after the last one.</summary>
    public int? BackupsKept { get; set; }

    /// <summary>When a backup was last tried, whether it worked or not.</summary>
    public DateTime? LastAttemptUtc { get; set; }

    /// <summary>What stopped the last try; null when it worked.</summary>
    public CloudIssue? Issue { get; set; }

    public static CloudState Load(string path, ILog? log = null)
    {
        try
        {
            if (File.Exists(path))
            {
                return JsonSerializer.Deserialize(File.ReadAllText(path), CloudJson.Default.CloudState) ?? new CloudState();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            log?.Error("The cloud state could not be read; starting from nothing.", ex);
        }

        return new CloudState();
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var partial = path + ".partial";
        File.WriteAllText(partial, JsonSerializer.Serialize(this, CloudJson.Default.CloudState));
        File.Move(partial, path, overwrite: true);
    }
}

/// <summary>Every JSON shape the cloud code reads or writes, generated at build time: nothing found by reflection, so trimming and full AOT keep it.</summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, UseStringEnumConverter = true, WriteIndented = true)]
[JsonSerializable(typeof(CloudState))]
[JsonSerializable(typeof(WebDav.WebDavAccount))]
[JsonSerializable(typeof(Google.TokenResponse))]
[JsonSerializable(typeof(Google.OAuthError))]
[JsonSerializable(typeof(Google.DriveFile))]
[JsonSerializable(typeof(Google.DriveFileList))]
[JsonSerializable(typeof(Google.DriveAbout))]
[JsonSerializable(typeof(Google.DriveErrorResponse))]
[JsonSerializable(typeof(Google.DriveNewFile))]
[JsonSerializable(typeof(Google.DriveTrash))]
public sealed partial class CloudJson : JsonSerializerContext;
