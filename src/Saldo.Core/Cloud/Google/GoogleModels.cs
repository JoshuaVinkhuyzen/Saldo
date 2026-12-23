using System.Text.Json.Serialization;

namespace Saldo.Core.Cloud.Google;

// The JSON Google's OAuth and Drive endpoints send and take, only the fields Saldo reads.
// Generated serialisers (CloudJson), so nothing is found by reflection under trimming or AOT.

public sealed class TokenResponse
{
    [JsonPropertyName("access_token")]
    public string? AccessToken { get; set; }

    [JsonPropertyName("expires_in")]
    public int ExpiresIn { get; set; }

    [JsonPropertyName("refresh_token")]
    public string? RefreshToken { get; set; }

    [JsonPropertyName("scope")]
    public string? Scope { get; set; }
}

public sealed class OAuthError
{
    [JsonPropertyName("error")]
    public string? Error { get; set; }

    [JsonPropertyName("error_description")]
    public string? Description { get; set; }
}

public sealed class DriveFile
{
    public string? Id { get; set; }

    public string? Name { get; set; }

    /// <summary>Drive writes the size as a string.</summary>
    [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
    public long? Size { get; set; }

    public DateTime? ModifiedTime { get; set; }
}

public sealed class DriveFileList
{
    public string? NextPageToken { get; set; }

    public List<DriveFile>? Files { get; set; }
}

public sealed class DriveUser
{
    public string? DisplayName { get; set; }

    public string? EmailAddress { get; set; }
}

public sealed class DriveAbout
{
    public DriveUser? User { get; set; }
}

public sealed class DriveErrorReason
{
    public string? Reason { get; set; }
}

public sealed class DriveError
{
    public int Code { get; set; }

    public List<DriveErrorReason>? Errors { get; set; }
}

public sealed class DriveErrorResponse
{
    public DriveError? Error { get; set; }
}

/// <summary>A new file's metadata: its name, and the folder it goes in.</summary>
public sealed class DriveNewFile
{
    public string? Name { get; set; }

    public string? MimeType { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? Parents { get; set; }
}

public sealed class DriveTrash
{
    public bool Trashed { get; set; }
}
