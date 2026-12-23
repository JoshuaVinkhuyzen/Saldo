using System.Net;
using System.Security.Cryptography;
using System.Text;
using Saldo.Core.Cloud;
using Saldo.Core.Cloud.Google;
using Saldo.Core.Tests.TestSupport;

namespace Saldo.Core.Tests;

/// <summary>
/// Signing in to Google on a desktop, with no network: Google's token endpoint is a fake HTTP
/// handler, and the "browser" is the test, which reads the page Saldo would open and comes back to
/// Saldo's loopback port the way Google sends the browser back. Never a real Google account.
/// </summary>
public sealed class GoogleSignInTests : IDisposable
{
    private static readonly GoogleClient Client = new("1234-test.apps.googleusercontent.com", "not-a-secret");

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "SaldoSignIn_" + Guid.NewGuid());
    private readonly SecretStore _secrets;
    private readonly ListLog _log = new();
    private readonly FakeHttp _google;
    private readonly HttpClient _http;
    private Func<Dictionary<string, string>, string> _tokenAnswer;
    private HttpStatusCode _tokenStatus = HttpStatusCode.OK;
    private bool _unreachable;

    public GoogleSignInTests()
    {
        _secrets = new SecretStore(_folder, new TestProtector(), _log);
        _tokenAnswer = form => form["grant_type"] == "authorization_code"
            ? """{"access_token":"access-1","expires_in":3599,"refresh_token":"refresh-1","scope":"https://www.googleapis.com/auth/drive.file"}"""
            : """{"access_token":"access-2","expires_in":3599,"scope":"https://www.googleapis.com/auth/drive.file"}""";
        _google = new FakeHttp((request, body) =>
        {
            if (_unreachable)
            {
                throw new HttpRequestException("No route to host (fake).");
            }

            if (request.RequestUri == GoogleLoopbackAuthorizer.RevokeEndpoint)
            {
                return new HttpResponseMessage(HttpStatusCode.OK);
            }

            return FakeHttp.Json(_tokenStatus, _tokenAnswer(GoogleLoopbackAuthorizer.ParseQuery(body ?? string.Empty)));
        });
        _http = new HttpClient(_google);
    }

    public void Dispose()
    {
        _http.Dispose();
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    /// <summary>A browser that signs in at once: it reads where Google would send it back, and goes there.</summary>
    private GoogleLoopbackAuthorizer Authorizer(Func<Dictionary<string, string>, string>? comeBackWith = null, List<Uri>? opened = null, List<string>? pages = null) =>
        new(Client, _secrets, _http, page =>
        {
            opened?.Add(page);
            var query = GoogleLoopbackAuthorizer.ParseQuery(page.Query.TrimStart('?'));
            var back = query["redirect_uri"] + "/?" + (comeBackWith ?? (q => $"state={Uri.EscapeDataString(q["state"])}&code=the-code&scope=x"))(query);
            _ = Task.Run(async () =>
            {
                using var browser = new HttpClient();

                // A stray request first, as a browser asking for an icon does.
                await browser.GetAsync(query["redirect_uri"] + "/favicon.ico");
                var answer = await browser.GetStringAsync(back);
                pages?.Add(answer);
            });
            return true;
        }, _log);

    private Dictionary<string, string> TokenRequest(int index) =>
        GoogleLoopbackAuthorizer.ParseQuery(_google.Requests.Where(r => r.Uri == GoogleLoopbackAuthorizer.TokenEndpoint).ElementAt(index).Body!);

    [Fact]
    public async Task SigningIn_OpensGooglesPage_WithPkce_AndKeepsTheRefreshTokenProtected()
    {
        var opened = new List<Uri>();
        var pages = new List<string>();
        var auth = Authorizer(opened: opened, pages: pages);
        Assert.True(auth.IsAvailable);
        Assert.False(auth.HasSignIn);

        await auth.SignInAsync();

        var page = Assert.Single(opened);
        Assert.Equal("accounts.google.com", page.Host);
        var asked = GoogleLoopbackAuthorizer.ParseQuery(page.Query.TrimStart('?'));
        Assert.Equal(Client.ClientId, asked["client_id"]);
        Assert.Equal(GoogleClient.DriveFileScope, asked["scope"]);
        Assert.Equal("S256", asked["code_challenge_method"]);
        Assert.Equal("code", asked["response_type"]);
        Assert.StartsWith("http://127.0.0.1:", asked["redirect_uri"], StringComparison.Ordinal);

        // The code goes back with the verifier whose hash was the challenge.
        var exchange = TokenRequest(0);
        Assert.Equal("authorization_code", exchange["grant_type"]);
        Assert.Equal("the-code", exchange["code"]);
        Assert.Equal(asked["redirect_uri"], exchange["redirect_uri"]);
        var challenge = Convert.ToBase64String(SHA256.HashData(Encoding.ASCII.GetBytes(exchange["code_verifier"]))).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        Assert.Equal(asked["code_challenge"], challenge);

        Assert.True(auth.HasSignIn);
        Assert.Equal("refresh-1", Encoding.UTF8.GetString(_secrets.Read(SecretStore.SignInName)!));
        var onDisk = await File.ReadAllBytesAsync(Path.Combine(_folder, SecretStore.SignInName + ".bin"));
        Assert.DoesNotContain("refresh-1", Encoding.Latin1.GetString(onDisk), StringComparison.Ordinal);
        Assert.DoesNotContain("refresh-1", _log.All, StringComparison.Ordinal);

        // The browser was told it can go back to Saldo.
        await Until(() => pages.Count == 1);
        Assert.Contains("You can close this tab", pages[0], StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheAccessToken_IsKeptForTheHour_AndRenewedWhenRefused()
    {
        var auth = Authorizer();
        await auth.SignInAsync();

        Assert.Equal("access-1", await auth.GetAccessTokenAsync(renew: false));
        Assert.Equal(1, _google.Requests.Count(r => r.Uri == GoogleLoopbackAuthorizer.TokenEndpoint));

        Assert.Equal("access-2", await auth.GetAccessTokenAsync(renew: true));
        var refresh = TokenRequest(1);
        Assert.Equal("refresh_token", refresh["grant_type"]);
        Assert.Equal("refresh-1", refresh["refresh_token"]);
        Assert.Equal(Client.ClientId, refresh["client_id"]);
    }

    [Fact]
    public async Task ASignInKept_WorksForTheNextStart_WithoutTheBrowser()
    {
        await Authorizer().SignInAsync();

        var nextStart = new GoogleLoopbackAuthorizer(Client, _secrets, _http, _ => throw new InvalidOperationException("No browser on a later start."), _log);

        Assert.True(nextStart.HasSignIn);
        Assert.Equal("access-2", await nextStart.GetAccessTokenAsync(renew: false));
    }

    [Fact]
    public async Task AWithdrawnSignIn_IsForgotten_AndSaysSignInAgain()
    {
        var auth = Authorizer();
        await auth.SignInAsync();
        _tokenStatus = HttpStatusCode.BadRequest;
        _tokenAnswer = _ => """{"error":"invalid_grant","error_description":"Token has been expired or revoked."}""";

        var ex = await Assert.ThrowsAsync<CloudStorageException>(() => auth.GetAccessTokenAsync(renew: true));

        Assert.Equal(CloudProblem.NotSignedIn, ex.Problem);
        Assert.False(auth.HasSignIn);
        Assert.Null(_secrets.Read(SecretStore.SignInName));
    }

    [Fact]
    public async Task NoConnection_IsOffline_AndTheSignInIsKept()
    {
        var auth = Authorizer();
        await auth.SignInAsync();
        _unreachable = true;

        var ex = await Assert.ThrowsAsync<CloudStorageException>(() => auth.GetAccessTokenAsync(renew: true));

        Assert.Equal(CloudProblem.Offline, ex.Problem);
        Assert.True(auth.HasSignIn);
    }

    [Fact]
    public async Task NoSignIn_IsNotSignedIn_WithoutAskingGoogle()
    {
        var ex = await Assert.ThrowsAsync<CloudStorageException>(() => Authorizer().GetAccessTokenAsync(renew: false));

        Assert.Equal(CloudProblem.NotSignedIn, ex.Problem);
        Assert.Empty(_google.Requests);
    }

    [Fact]
    public async Task TurningItDownOnGooglesPage_IsRefused_AndNothingIsKept()
    {
        var pages = new List<string>();
        var auth = Authorizer(q => $"state={Uri.EscapeDataString(q["state"])}&error=access_denied", pages: pages);

        var ex = await Assert.ThrowsAsync<CloudStorageException>(() => auth.SignInAsync());

        Assert.Equal(CloudProblem.Refused, ex.Problem);
        Assert.False(auth.HasSignIn);
        Assert.Empty(_google.Requests);
        await Until(() => pages.Count == 1);
        Assert.Contains("was not signed in", pages[0], StringComparison.Ordinal);
    }

    [Fact]
    public async Task UntickingDriveOnGooglesPage_IsRefused()
    {
        _tokenAnswer = _ => """{"access_token":"a","expires_in":3599,"refresh_token":"r","scope":"openid"}""";

        var ex = await Assert.ThrowsAsync<CloudStorageException>(() => Authorizer().SignInAsync());

        Assert.Equal(CloudProblem.Refused, ex.Problem);
    }

    [Fact]
    public async Task AnAnswerWithAnotherState_IsIgnored_UntilTheRightOneComes()
    {
        var auth = new GoogleLoopbackAuthorizer(Client, _secrets, _http, page =>
        {
            var query = GoogleLoopbackAuthorizer.ParseQuery(page.Query.TrimStart('?'));
            _ = Task.Run(async () =>
            {
                using var browser = new HttpClient();
                var forged = await browser.GetAsync(query["redirect_uri"] + "/?state=forged&code=evil");
                Assert.Equal(HttpStatusCode.NotFound, forged.StatusCode);
                await browser.GetAsync(query["redirect_uri"] + $"/?state={Uri.EscapeDataString(query["state"])}&code=the-code");
            });
            return true;
        }, _log);

        await auth.SignInAsync();

        Assert.Equal("the-code", TokenRequest(0)["code"]);
    }

    [Fact]
    public async Task ABrowserThatWontOpen_IsRefused()
    {
        var auth = new GoogleLoopbackAuthorizer(Client, _secrets, _http, _ => false, _log);

        Assert.Equal(CloudProblem.Refused, (await Assert.ThrowsAsync<CloudStorageException>(() => auth.SignInAsync())).Problem);
    }

    [Fact]
    public async Task Cancelling_StopsListening()
    {
        using var cancel = new CancellationTokenSource();
        var auth = new GoogleLoopbackAuthorizer(Client, _secrets, _http, _ =>
        {
            cancel.CancelAfter(50);
            return true;
        }, _log);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => auth.SignInAsync(cancel.Token));
        Assert.False(auth.HasSignIn);
    }

    [Fact]
    public async Task SigningOut_WithdrawsTheTokenAtGoogle_AndForgetsIt_EvenOffline()
    {
        var auth = Authorizer();
        await auth.SignInAsync();

        await auth.SignOutAsync();

        Assert.False(auth.HasSignIn);
        var revoke = Assert.Single(_google.Requests, r => r.Uri == GoogleLoopbackAuthorizer.RevokeEndpoint);
        Assert.Equal("refresh-1", GoogleLoopbackAuthorizer.ParseQuery(revoke.Body!)["token"]);

        await Authorizer().SignInAsync();
        _unreachable = true;
        var again = Authorizer();
        await again.SignOutAsync();
        Assert.False(again.HasSignIn);
    }

    [Fact]
    public void ABuildWithoutAClientId_HasNoGoogleDrive()
    {
        Assert.False(GoogleClient.None.IsConfigured);
        Assert.False(new GoogleLoopbackAuthorizer(GoogleClient.None, _secrets, _http, _ => true, _log).IsAvailable);
        Assert.False(GoogleClient.FromAssembly(typeof(GoogleSignInTests).Assembly).IsConfigured);
    }

    [Fact]
    public async Task TheConnector_SignsIn_AndNamesTheAccountByItsEmail()
    {
        var drive = new FakeDrive { ValidToken = "access-1" };
        using var driveHttp = new HttpClient(drive);
        var auth = Authorizer();
        var connector = new GoogleDriveConnector(auth, new GoogleDriveStorage(auth, driveHttp, _log));

        Assert.False(connector.IsSignedIn);
        Assert.Equal("someone@example.com", await connector.SignInAsync());
        Assert.True(connector.IsSignedIn);

        await connector.SignOutAsync();
        Assert.False(connector.IsSignedIn);
    }

    private static async Task Until(Func<bool> condition)
    {
        for (var i = 0; i < 200 && !condition(); i++)
        {
            await Task.Delay(10);
        }

        Assert.True(condition());
    }
}
