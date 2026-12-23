using System.Reflection;

namespace Saldo.Core.Cloud.Google;

/// <summary>
/// Saldo's OAuth client at Google: the "Desktop app" client Windows signs in with. <b>Built in at
/// build time</b>, never read from the repository: Joshua makes the Google Cloud project and its
/// clients (docs/google-drive-setup.md) and names them in <c>src/GoogleOAuth.props</c>
/// (gitignored) or in <c>SALDO_GOOGLE_CLIENT_ID</c> and <c>SALDO_GOOGLE_CLIENT_SECRET</c>; the build
/// writes them into the head's assembly as metadata. A build without them has no Google Drive, and
/// Settings says so. Anyone building Saldo from source makes a project of their own.
/// </summary>
/// <remarks>
/// A desktop client's "secret" is not a secret: Google says so for installed apps, since anyone can
/// read it out of the program, and the sign-in's safety rests on PKCE and the user's own consent.
/// It is kept out of git all the same, until Joshua decides how the public repository carries it.
/// </remarks>
public sealed record GoogleClient(string ClientId, string ClientSecret)
{
    /// <summary>The assembly metadata the build writes (src/GoogleOAuth.targets).</summary>
    public const string ClientIdKey = "Saldo.GoogleClientId";
    public const string ClientSecretKey = "Saldo.GoogleClientSecret";

    /// <summary>Only the files Saldo made: Google calls it non-sensitive, so no security review.</summary>
    public const string DriveFileScope = "https://www.googleapis.com/auth/drive.file";

    public static readonly GoogleClient None = new(string.Empty, string.Empty);

    /// <summary>A client id was built in.</summary>
    public bool IsConfigured => ClientId.EndsWith(".apps.googleusercontent.com", StringComparison.Ordinal);

    /// <summary>What the build put in <paramref name="assembly"/>; <see cref="None"/> when nothing.</summary>
    public static GoogleClient FromAssembly(Assembly assembly)
    {
        string Read(string key) => assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == key)?.Value?.Trim() ?? string.Empty;

        return new GoogleClient(Read(ClientIdKey), Read(ClientSecretKey));
    }
}

/// <summary>
/// Gets Google's permission to use Drive for Saldo, and the short-lived access tokens that carry
/// it. Windows signs in through the browser (<see cref="GoogleLoopbackAuthorizer"/>); Android
/// from the phone's own Google accounts (in Saldo.Android). Drive's code only asks for a token.
/// </summary>
public interface IGoogleAuthorizer
{
    /// <summary>This build and device can sign in to Google at all.</summary>
    bool IsAvailable { get; }

    /// <summary>A sign-in is kept, so tokens come without asking the user.</summary>
    bool HasSignIn { get; }

    /// <summary>Asks the user to sign in and allow Saldo its folder in Drive.</summary>
    /// <exception cref="CloudStorageException">Turned down, failed, or no connection.</exception>
    Task SignInAsync(CancellationToken ct = default);

    /// <summary>A token for Drive's API. <paramref name="renew"/> when the last one was refused.</summary>
    /// <exception cref="CloudStorageException"><see cref="CloudProblem.NotSignedIn"/> when the sign-in is gone; <see cref="CloudProblem.Offline"/> without a connection.</exception>
    Task<string> GetAccessTokenAsync(bool renew, CancellationToken ct = default);

    /// <summary>Forgets the sign-in here and withdraws it at Google where it can. Never throws for a lost connection.</summary>
    Task SignOutAsync(CancellationToken ct = default);
}

/// <summary>Google Drive as Saldo's cloud: Google's sign-in, then the "Saldo" folder.</summary>
public sealed class GoogleDriveConnector(IGoogleAuthorizer authorizer, GoogleDriveStorage storage) : ICloudConnector
{
    public const string ConnectorId = "GoogleDrive";

    public string Id => ConnectorId;

    public bool IsAvailable => authorizer.IsAvailable;

    public bool IsSignedIn => authorizer.HasSignIn;

    public ICloudStorage Storage => storage;

    public async Task<string> SignInAsync(CancellationToken ct = default)
    {
        await authorizer.SignInAsync(ct);
        storage.Forget();
        return await storage.GetAccountAsync(ct);
    }

    public async Task SignOutAsync(CancellationToken ct = default)
    {
        storage.Forget();
        await authorizer.SignOutAsync(ct);
    }
}
