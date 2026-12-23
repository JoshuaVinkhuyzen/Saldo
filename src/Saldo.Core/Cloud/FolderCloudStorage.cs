namespace Saldo.Core.Cloud;

/// <summary>
/// The cloud stood in for by a folder: <c>SALDO_CLOUD_FOLDER</c> picks it, so the whole flow
/// (passphrase, backup, restore, a wrong passphrase, no connection) can be tried in the running app
/// and on the emulator with no Google account. Files go in a "Saldo" folder inside it, as in Drive.
/// A folder that is not there stands for no connection, like a server that cannot be reached.
/// </summary>
public sealed class FolderCloudStorage(string root) : ICloudStorage
{
    /// <summary>The environment variable that switches Google Drive for a folder.</summary>
    public const string Variable = "SALDO_CLOUD_FOLDER";

    public string Root { get; } = Path.GetFullPath(root);

    public string Folder => Path.Combine(Root, "Saldo");

    public async Task<IReadOnlyList<CloudFile>> ListAsync(CancellationToken ct = default)
    {
        await Background.Hop();
        return Guard(() =>
        {
            var folder = EnsureFolder();
            return (IReadOnlyList<CloudFile>)new DirectoryInfo(folder)
                .GetFiles()
                .Where(f => CloudNames.IsValid(f.Name) && !f.Name.EndsWith(".partial", StringComparison.Ordinal))
                .Select(f => new CloudFile(f.Name, f.Length, f.LastWriteTimeUtc))
                .OrderBy(f => f.Name, StringComparer.Ordinal)
                .ToList();
        });
    }

    public async Task ReadAsync(string name, Stream destination, CancellationToken ct = default)
    {
        CloudNames.Check(name);
        await Background.Hop();
        var path = Path.Combine(Guard(EnsureFolder), name);
        if (!File.Exists(path))
        {
            throw new CloudStorageException(CloudProblem.NotFound, "The file is not in the folder.");
        }

        try
        {
            await using var source = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
            await source.CopyToAsync(destination, ct);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new CloudStorageException(CloudProblem.Offline, "The file could not be read from the folder.", ex);
        }
    }

    public async Task WriteAsync(string name, Stream content, CancellationToken ct = default)
    {
        CloudNames.Check(name);
        await Background.Hop();
        var folder = Guard(EnsureFolder);
        var path = Path.Combine(folder, name);
        var partial = path + ".partial";
        try
        {
            // Written beside it, then moved over it: a write cut short leaves the old file as it was.
            await using (var target = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                await content.CopyToAsync(target, ct);
            }

            File.Move(partial, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            TryDelete(partial);
            if (ex is OperationCanceledException)
            {
                throw;
            }

            throw new CloudStorageException(
                ex is IOException io && IsDiskFull(io) ? CloudProblem.Full : CloudProblem.Offline,
                "The file could not be written to the folder.",
                ex);
        }
    }

    public async Task DeleteAsync(string name, CancellationToken ct = default)
    {
        CloudNames.Check(name);
        await Background.Hop();
        var path = Path.Combine(Guard(EnsureFolder), name);
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new CloudStorageException(CloudProblem.Offline, "The file could not be deleted from the folder.", ex);
        }
    }

    /// <summary>The "Saldo" folder, made if need be; the folder around it must be there.</summary>
    private string EnsureFolder()
    {
        if (!Directory.Exists(Root))
        {
            throw new CloudStorageException(CloudProblem.Offline, "The test folder is not there (standing in for no connection).");
        }

        Directory.CreateDirectory(Folder);
        return Folder;
    }

    private static T Guard<T>(Func<T> action)
    {
        try
        {
            return action();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new CloudStorageException(CloudProblem.Offline, "The test folder could not be used.", ex);
        }
    }

    private static bool IsDiskFull(IOException ex) => (ex.HResult & 0xFFFF) is 0x70 or 0x27;

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Left for the next write to replace.
        }
    }
}
