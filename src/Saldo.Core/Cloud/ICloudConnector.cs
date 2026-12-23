namespace Saldo.Core.Cloud;

/// <summary>
/// A place the cloud copy can go, and signing in to it: Google Drive (0.5.0), the test folder, or
/// the user's own server (WebDAV). What lies behind it is used only through <see cref="Storage"/>.
/// </summary>
public interface ICloudConnector
{
    /// <summary>"GoogleDrive", "WebDav", "Folder": what <see cref="CloudState.Connector"/> remembers.</summary>
    string Id { get; }

    /// <summary>Whether this build of Saldo can use it at all (Google Drive needs its OAuth client built in).</summary>
    bool IsAvailable { get; }

    /// <summary>Whether a sign-in is kept on this device, so files can be reached without asking.</summary>
    bool IsSignedIn { get; }

    /// <summary>Signs in, asking the user (Google's page in the browser, or the phone's accounts). Hands back the account as the user knows it.</summary>
    /// <exception cref="CloudStorageException">The sign-in failed or was turned down; <see cref="OperationCanceledException"/> when cancelled.</exception>
    Task<string> SignInAsync(CancellationToken ct = default);

    /// <summary>Forgets the sign-in on this device, and withdraws it at the service where it can. Never throws for a lost connection.</summary>
    Task SignOutAsync(CancellationToken ct = default);

    /// <summary>Saldo's folder there. Usable while <see cref="IsSignedIn"/>.</summary>
    ICloudStorage Storage { get; }
}

/// <summary>The test folder as a connector: always signed in, and the account is the folder.</summary>
public sealed class FolderCloudConnector(FolderCloudStorage storage) : ICloudConnector
{
    public const string ConnectorId = "Folder";

    public string Id => ConnectorId;

    public bool IsAvailable => true;

    public bool IsSignedIn => true;

    public ICloudStorage Storage => storage;

    public async Task<string> SignInAsync(CancellationToken ct = default)
    {
        // Reaching the folder is the sign-in: a missing one is "no connection".
        await storage.ListAsync(ct);
        return storage.Folder;
    }

    public Task SignOutAsync(CancellationToken ct = default) => Task.CompletedTask;
}

/// <summary>Nothing to connect to: a build without Google's OAuth client, or a test with no cloud.</summary>
public sealed class UnavailableCloudConnector : ICloudConnector
{
    public string Id => "None";

    public bool IsAvailable => false;

    public bool IsSignedIn => false;

    public ICloudStorage Storage => throw new InvalidOperationException("There is no cloud storage in this build.");

    public Task<string> SignInAsync(CancellationToken ct = default) =>
        throw new CloudStorageException(CloudProblem.Refused, "There is no cloud storage in this build.");

    public Task SignOutAsync(CancellationToken ct = default) => Task.CompletedTask;
}
