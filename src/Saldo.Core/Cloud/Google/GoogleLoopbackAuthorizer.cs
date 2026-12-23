using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Saldo.Core.Diagnostics;

namespace Saldo.Core.Cloud.Google;

/// <summary>
/// Signing in to Google on a desktop: the system browser opens Google's own page, and Google sends
/// the browser back to a port Saldo listens on at 127.0.0.1 (the loopback redirect, with PKCE), as
/// Google asks installed apps to do. Saldo never sees the password. What it keeps is the refresh
/// token, locked to this user and device (<see cref="SecretStore"/>, DPAPI on Windows), from which
/// it gets an access token each hour.
/// </summary>
/// <remarks>
/// A plain socket rather than <c>HttpListener</c>: Windows' HTTP.sys asks for rights a normal user
/// may not have, and the one request it has to answer is a single line.
/// </remarks>
public sealed class GoogleLoopbackAuthorizer : IGoogleAuthorizer
{
    public static readonly Uri AuthorizeEndpoint = new("https://accounts.google.com/o/oauth2/v2/auth");
    public static readonly Uri TokenEndpoint = new("https://oauth2.googleapis.com/token");
    public static readonly Uri RevokeEndpoint = new("https://oauth2.googleapis.com/revoke");

    /// <summary>How long the browser has to come back before the sign-in is given up.</summary>
    public static readonly TimeSpan SignInTimeout = TimeSpan.FromMinutes(5);

    private readonly GoogleClient _client;
    private readonly SecretStore _secrets;
    private readonly HttpClient _http;
    private readonly Func<Uri, bool> _openBrowser;
    private readonly ILog _log;
    private readonly SemaphoreSlim _tokenLock = new(1, 1);
    private string? _accessToken;
    private DateTime _accessTokenExpiresUtc;

    /// <param name="openBrowser">Opens a page in the system browser; false when it could not.</param>
    /// <param name="pageText">What the browser shows when it comes back: true for done, false for not.</param>
    public GoogleLoopbackAuthorizer(GoogleClient client, SecretStore secrets, HttpClient http, Func<Uri, bool> openBrowser, ILog log, Func<bool, string>? pageText = null)
    {
        _client = client;
        _secrets = secrets;
        _http = http;
        _openBrowser = openBrowser;
        _log = log;
        PageText = pageText ?? (done => done
            ? "Saldo is signed in to Google Drive. You can close this tab and go back to Saldo."
            : "Saldo was not signed in. You can close this tab and try again in Saldo.");
    }

    /// <summary>What the browser shows after Google sends it back: set by the app in its own language.</summary>
    public Func<bool, string> PageText { get; set; }

    public bool IsAvailable => _client.IsConfigured;

    public bool HasSignIn => RefreshToken() is not null;

    public async Task SignInAsync(CancellationToken ct = default)
    {
        await Background.Hop();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(SignInTimeout);

        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            var redirect = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}";
            var verifier = Base64Url(RandomNumberGenerator.GetBytes(48));
            var state = Base64Url(RandomNumberGenerator.GetBytes(24));
            var challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
            var page = new Uri(AuthorizeEndpoint + "?" + Query(
                ("client_id", _client.ClientId),
                ("redirect_uri", redirect),
                ("response_type", "code"),
                ("scope", GoogleClient.DriveFileScope),
                ("code_challenge", challenge),
                ("code_challenge_method", "S256"),
                ("state", state),
                ("access_type", "offline"),

                // Always a refresh token, also when the user allowed Saldo before.
                ("prompt", "consent")));

            if (!_openBrowser(page))
            {
                throw new CloudStorageException(CloudProblem.Refused, "The browser could not be opened for the sign-in.");
            }

            var code = await WaitForCodeAsync(listener, state, timeout.Token);
            await ExchangeAsync(
                [("grant_type", "authorization_code"), ("code", code), ("redirect_uri", redirect), ("code_verifier", verifier)],
                timeout.Token);
            _log.Info("Signed in to Google.");
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new CloudStorageException(CloudProblem.Refused, "The browser did not come back within five minutes.");
        }
        finally
        {
            listener.Stop();
        }
    }

    /// <summary>
    /// Answers the browser's requests until one carries Google's answer with our state. Anything
    /// else (a favicon, a stray request) is answered and ignored.
    /// </summary>
    private async Task<string> WaitForCodeAsync(TcpListener listener, string state, CancellationToken ct)
    {
        while (true)
        {
            using var connection = await listener.AcceptTcpClientAsync(ct);
            await using var stream = connection.GetStream();
            var line = await ReadRequestLineAsync(stream, ct);
            var target = line.Split(' ') is [_, var path, ..] ? path : "/";
            var query = ParseQuery(target.Contains('?') ? target[(target.IndexOf('?') + 1)..] : string.Empty);

            if (!query.TryGetValue("state", out var got) || got != state)
            {
                await RespondAsync(stream, "404 Not Found", string.Empty, ct);
                continue;
            }

            if (query.TryGetValue("code", out var code) && code.Length > 0)
            {
                await RespondAsync(stream, "200 OK", PageText(true), ct);
                return code;
            }

            await RespondAsync(stream, "200 OK", PageText(false), ct);
            var error = query.GetValueOrDefault("error") ?? "no code";
            throw new CloudStorageException(CloudProblem.Refused, $"Google did not sign Saldo in ({error}).");
        }
    }

    /// <summary>
    /// The request's first line ("GET /?code=… HTTP/1.1"). The headers after it are read to the
    /// end too, though not needed: a socket closed with unread data is reset, and the browser
    /// would lose the page saying it can be closed.
    /// </summary>
    private static async Task<string> ReadRequestLineAsync(Stream stream, CancellationToken ct)
    {
        var first = await ReadLineAsync(stream, ct);
        for (var headers = 0; headers < 100 && (await ReadLineAsync(stream, ct)).Length > 0; headers++)
        {
        }

        return first;
    }

    private static async Task<string> ReadLineAsync(Stream stream, CancellationToken ct)
    {
        var line = new StringBuilder();
        var buffer = new byte[1];
        while (line.Length < 8192 && await stream.ReadAsync(buffer, ct) == 1 && buffer[0] != '\n')
        {
            line.Append((char)buffer[0]);
        }

        return line.ToString().TrimEnd('\r');
    }

    private static async Task RespondAsync(Stream stream, string status, string message, CancellationToken ct)
    {
        var body = message.Length == 0 ? string.Empty
            : $"<!doctype html><html><head><meta charset=\"utf-8\"><title>Saldo</title></head>"
              + "<body style=\"font-family:sans-serif;background:#FBF8F3;color:#2A2622;display:flex;justify-content:center;padding-top:20vh\">"
              + $"<p style=\"max-width:28em;font-size:18px;line-height:1.5\">{WebUtility.HtmlEncode(message)}</p></body></html>";
        var bytes = Encoding.UTF8.GetBytes(body);
        var head = Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {bytes.Length}\r\nConnection: close\r\n\r\n");
        await stream.WriteAsync(head, ct);
        await stream.WriteAsync(bytes, ct);
        await stream.FlushAsync(ct);
    }

    public async Task<string> GetAccessTokenAsync(bool renew, CancellationToken ct = default)
    {
        await _tokenLock.WaitAsync(ct);
        try
        {
            if (!renew && _accessToken is { } token && DateTime.UtcNow < _accessTokenExpiresUtc)
            {
                return token;
            }

            var refresh = RefreshToken() ?? throw new CloudStorageException(CloudProblem.NotSignedIn, "There is no Google sign-in on this device.");
            await ExchangeAsync([("grant_type", "refresh_token"), ("refresh_token", refresh)], ct);
            return _accessToken!;
        }
        finally
        {
            _tokenLock.Release();
        }
    }

    public async Task SignOutAsync(CancellationToken ct = default)
    {
        var refresh = RefreshToken();
        _secrets.Delete(SecretStore.SignInName);
        _accessToken = null;
        if (refresh is null)
        {
            return;
        }

        try
        {
            using var response = await _http.PostAsync(RevokeEndpoint, Form([("token", refresh)]), ct);
            if (!response.IsSuccessStatusCode)
            {
                _log.Info($"Google did not withdraw the sign-in ({(int)response.StatusCode}); it is forgotten here all the same.");
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            _log.Info("Google could not be reached to withdraw the sign-in; it is forgotten here all the same.");
        }
    }

    /// <summary>One call to the token endpoint: a code for tokens, or a refresh token for a new access token.</summary>
    private async Task ExchangeAsync((string Key, string Value)[] fields, CancellationToken ct)
    {
        var all = fields.Append(("client_id", _client.ClientId));
        if (_client.ClientSecret.Length > 0)
        {
            all = all.Append(("client_secret", _client.ClientSecret));
        }

        HttpResponseMessage response;
        try
        {
            response = await _http.PostAsync(TokenEndpoint, Form(all), ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            throw new CloudStorageException(CloudProblem.Offline, "Google could not be reached.", ex);
        }

        using (response)
        {
            var body = await response.Content.ReadAsStringAsync(ct);
            if (!response.IsSuccessStatusCode)
            {
                var error = TryParse(body, CloudJson.Default.OAuthError)?.Error ?? ((int)response.StatusCode).ToString(System.Globalization.CultureInfo.InvariantCulture);

                // The sign-in was withdrawn, expired (seven days while the app is in Testing), or the
                // password changed: forget it, so Settings asks to sign in again.
                if (error is "invalid_grant" or "unauthorized_client")
                {
                    _secrets.Delete(SecretStore.SignInName);
                    _accessToken = null;
                    throw new CloudStorageException(CloudProblem.NotSignedIn, $"Google turned the sign-in down ({error}).");
                }

                throw new CloudStorageException(
                    (int)response.StatusCode >= 500 ? CloudProblem.Offline : CloudProblem.Refused,
                    $"Google's token endpoint answered {(int)response.StatusCode} ({error}).");
            }

            var tokens = TryParse(body, CloudJson.Default.TokenResponse);
            if (tokens?.AccessToken is not { Length: > 0 } access)
            {
                throw new CloudStorageException(CloudProblem.Refused, "Google's answer held no access token.");
            }

            if (tokens.Scope is { } scope && !scope.Split(' ').Contains(GoogleClient.DriveFileScope))
            {
                // The user unticked Drive on Google's page.
                throw new CloudStorageException(CloudProblem.Refused, "The sign-in did not allow Saldo its folder in Drive.");
            }

            if (tokens.RefreshToken is { Length: > 0 } refresh)
            {
                _secrets.Write(SecretStore.SignInName, Encoding.UTF8.GetBytes(refresh));
            }

            _accessToken = access;

            // A minute's margin, so a token never runs out on the way.
            _accessTokenExpiresUtc = DateTime.UtcNow.AddSeconds(Math.Max(60, tokens.ExpiresIn) - 60);
        }
    }

    private string? RefreshToken() => _secrets.Read(SecretStore.SignInName) is { Length: > 0 } bytes ? Encoding.UTF8.GetString(bytes) : null;

    private static T? TryParse<T>(string json, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> type)
    {
        try
        {
            return JsonSerializer.Deserialize(json, type);
        }
        catch (JsonException)
        {
            return default;
        }
    }

    private static FormUrlEncodedContent Form(IEnumerable<(string Key, string Value)> fields) =>
        new(fields.Select(f => new KeyValuePair<string, string>(f.Key, f.Value)));

    private static string Query(params (string Key, string Value)[] fields) =>
        string.Join('&', fields.Select(f => $"{Uri.EscapeDataString(f.Key)}={Uri.EscapeDataString(f.Value)}"));

    public static Dictionary<string, string> ParseQuery(string query)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var part in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var equals = part.IndexOf('=');
            var key = Uri.UnescapeDataString((equals < 0 ? part : part[..equals]).Replace('+', ' '));
            values[key] = equals < 0 ? string.Empty : Uri.UnescapeDataString(part[(equals + 1)..].Replace('+', ' '));
        }

        return values;
    }

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
