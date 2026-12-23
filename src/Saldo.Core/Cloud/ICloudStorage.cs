namespace Saldo.Core.Cloud;

/// <summary>A file in Saldo's folder in the cloud.</summary>
public sealed record CloudFile(string Name, long Size, DateTime ModifiedUtc);

/// <summary>
/// Saldo's folder in storage the user owns: list, read, write and delete a file, and nothing else.
/// Google Drive is the first behind it (0.5.0), the user's own server (WebDAV) the second, and sync
/// uses it as the backup does — so nothing of any one service belongs here. Files are named
/// plainly ("Saldo backup 2026-11-22 09.30.00 UTC.saldo"), in one folder, never nested, and what
/// goes in is already encrypted (<see cref="CloudCipher"/>).
/// </summary>
/// <remarks>Every member throws <see cref="CloudStorageException"/> when the storage can't be reached or refuses.</remarks>
public interface ICloudStorage
{
    /// <summary>Every file in Saldo's folder.</summary>
    Task<IReadOnlyList<CloudFile>> ListAsync(CancellationToken ct = default);

    /// <summary>Copies the file's content into <paramref name="destination"/>. <see cref="CloudProblem.NotFound"/> when there is none.</summary>
    Task ReadAsync(string name, Stream destination, CancellationToken ct = default);

    /// <summary>
    /// Puts <paramref name="content"/> in the folder under <paramref name="name"/>, replacing a file
    /// of that name. Either the whole new file is there afterwards, or the old one is untouched.
    /// </summary>
    Task WriteAsync(string name, Stream content, CancellationToken ct = default);

    /// <summary>Removes the file; nothing happens when it is already gone.</summary>
    Task DeleteAsync(string name, CancellationToken ct = default);
}

public static class CloudNames
{
    /// <summary>Whether <paramref name="name"/> is a plain file name every storage can hold.</summary>
    public static bool IsValid(string name) =>
        !string.IsNullOrWhiteSpace(name)
        && name.Length <= 200
        && name.IndexOfAny(['/', '\\', ':', '*', '?', '"', '<', '>', '|']) < 0
        && !name.Any(char.IsControl)
        && name.Trim() == name
        && !name.StartsWith('.');

    public static void Check(string name)
    {
        if (!IsValid(name))
        {
            throw new ArgumentException($"\"{name}\" is not a plain file name.", nameof(name));
        }
    }
}
