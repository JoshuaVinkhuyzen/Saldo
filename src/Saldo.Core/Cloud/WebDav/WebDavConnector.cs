using System.Text.Json;
using Saldo.Core.Diagnostics;

namespace Saldo.Core.Cloud.WebDav;

/// <summary>Why a server couldn't be connected, each with its own way out for the user.</summary>
public enum ServerProblem
{
    /// <summary>What was typed is not an address.</summary>
    Address,

    /// <summary>http to a server that isn't at home: the password would cross the internet in the open.</summary>
    NotSecure,

    /// <summary>Nothing answers there.</summary>
    Unreachable,

    /// <summary>The certificate isn't one the device trusts; <see cref="ServerSignInException.Certificate"/> is its fingerprint.</summary>
    Certificate,

    WrongLogin,

    /// <summary>The server answers, but no WebDAV folder was found.</summary>
    NotWebDav,

    /// <summary>The folder is there, but a file can't be saved in it and read back.</summary>
    CannotSave,

    Full,
}

/// <summary>The message is for the log: no address, name or password in it.</summary>
public sealed class ServerSignInException(ServerProblem problem, string? certificate = null, Exception? inner = null)
    : Exception($"The server was not connected ({problem}).", inner)
{
    public ServerProblem Problem { get; } = problem;

    public string? Certificate { get; } = certificate;
}

/// <summary>
/// The user's own server as a place for the cloud copy (after 0.6.0): an address, a user name and a
/// password, kept locked on this device. Signing in finds the WebDAV folder, and saves, reads and
/// removes a small file there, so what can't work is said at once and not at the first backup.
/// </summary>
public sealed class WebDavConnector(SecretStore secrets, ILog log) : ICloudConnector
{
    public const string ConnectorId = "WebDav";
    private const string TestFileName = "Saldo connection test.saldo";

    private readonly Lock _lock = new();
    private WebDavAccount? _account;
    private bool _loaded;
    private WebDavConnection? _connection;
    private WebDavStorage? _storage;

    public string Id => ConnectorId;

    public bool IsAvailable => true;

    public bool IsSignedIn => Account is not null;

    /// <summary>The server in use, for connecting again without typing it all; null when there is none.</summary>
    public WebDavAccount? Account
    {
        get
        {
            lock (_lock)
            {
                if (!_loaded)
                {
                    _account = Load();
                    _loaded = true;
                }

                return _account;
            }
        }
    }

    public ICloudStorage Storage
    {
        get
        {
            var account = Account ?? throw new CloudStorageException(CloudProblem.NotSignedIn, "No server is connected.");
            lock (_lock)
            {
                if (_storage is null)
                {
                    _connection = new WebDavConnection(account);
                    _storage = new WebDavStorage(_connection, new Uri(account.Address));
                }

                return _storage;
            }
        }
    }

    /// <summary>Checks the server already connected. A new one is connected with <see cref="ConnectAsync"/>.</summary>
    public async Task<string> SignInAsync(CancellationToken ct = default)
    {
        await Storage.ListAsync(ct);
        return Account!.DisplayName();
    }

    /// <summary>Finds the server's WebDAV folder, tries it out, and keeps the sign-in on this device. Hands back the account as the user knows it.</summary>
    /// <exception cref="ServerSignInException">It didn't work; nothing kept before is changed.</exception>
    public async Task<string> ConnectAsync(ServerLogin login, CancellationToken ct = default)
    {
        await Background.Hop();
        var account = await FindAsync(login, ct);
        secrets.Write(SecretStore.ServerName, JsonSerializer.SerializeToUtf8Bytes(account, CloudJson.Default.WebDavAccount));
        Use(account);
        log.Info("Connected to the user's own server.");
        return account.DisplayName();
    }

    public Task SignOutAsync(CancellationToken ct = default)
    {
        secrets.Delete(SecretStore.ServerName);
        Use(null);
        return Task.CompletedTask;
    }

    private void Use(WebDavAccount? account)
    {
        lock (_lock)
        {
            _connection?.Dispose();
            _connection = null;
            _storage = null;
            _account = account;
            _loaded = true;
        }
    }

    private WebDavAccount? Load()
    {
        if (secrets.Read(SecretStore.ServerName) is not { } bytes)
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize(bytes, CloudJson.Default.WebDavAccount);
        }
        catch (JsonException)
        {
            // Not the exception itself: it could quote what is in the file.
            log.Error("The kept sign-in for the server could not be read; it is ignored.");
            return null;
        }
    }

    private async Task<WebDavAccount> FindAsync(ServerLogin login, CancellationToken ct)
    {
        var address = ServerAddress.Parse(login.Address) ?? throw new ServerSignInException(ServerProblem.Address);
        var wrongLogin = false;
        foreach (var candidate in ServerAddress.Candidates(address, login.UserName.Trim()))
        {
            var at = candidate;
            for (var hop = 0; hop < 4; hop++)
            {
                if (at.Scheme != Uri.UriSchemeHttps && !ServerAddress.IsAtHome(at))
                {
                    throw new ServerSignInException(ServerProblem.NotSecure);
                }

                var account = new WebDavAccount
                {
                    Address = at.AbsoluteUri,
                    UserName = login.UserName.Trim(),
                    Password = login.Password,
                    TrustedCertificate = login.TrustedCertificate,
                };
                using var connection = new WebDavConnection(account);
                try
                {
                    var storage = new WebDavStorage(connection, at);
                    var (answer, moved) = await storage.AskAsync(ct);
                    if (answer == WebDavStorage.FolderAnswer.Found)
                    {
                        await TryOutAsync(storage, ct);
                        return account;
                    }

                    wrongLogin |= answer == WebDavStorage.FolderAnswer.WrongLogin;

                    // Only within the same server, and never from https back to http: the password goes along.
                    if (moved is null || moved.Host != at.Host || (at.Scheme == Uri.UriSchemeHttps && moved.Scheme != Uri.UriSchemeHttps))
                    {
                        break;
                    }

                    at = ServerAddress.Parse(moved.AbsoluteUri) ?? at;
                }
                catch (CloudStorageException ex)
                {
                    throw new ServerSignInException(
                        ex.Problem == CloudProblem.Untrusted ? ServerProblem.Certificate : ServerProblem.Unreachable,
                        connection.RejectedCertificate,
                        ex);
                }
            }
        }

        throw new ServerSignInException(wrongLogin ? ServerProblem.WrongLogin : ServerProblem.NotWebDav);
    }

    /// <summary>A small file saved, read back and removed: all Saldo will ever ask of the server.</summary>
    private static async Task TryOutAsync(WebDavStorage storage, CancellationToken ct)
    {
        var sent = Guid.NewGuid().ToByteArray();
        try
        {
            await storage.ListAsync(ct);

            // Twice, since replacing a file is what some servers turn down.
            await storage.WriteAsync(TestFileName, new MemoryStream([0]), ct);
            await storage.WriteAsync(TestFileName, new MemoryStream(sent), ct);
            using var back = new MemoryStream();
            await storage.ReadAsync(TestFileName, back, ct);
            var listed = (await storage.ListAsync(ct)).Any(f => f.Name == TestFileName);
            await storage.DeleteAsync(TestFileName, ct);
            if (!listed || !back.ToArray().AsSpan().SequenceEqual(sent))
            {
                throw new ServerSignInException(ServerProblem.CannotSave);
            }
        }
        catch (CloudStorageException ex)
        {
            throw new ServerSignInException(ex.Problem == CloudProblem.Full ? ServerProblem.Full : ServerProblem.CannotSave, inner: ex);
        }
    }
}
