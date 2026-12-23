using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Saldo.Core.Cloud;
using Saldo.Core.Cloud.WebDav;
using Saldo.Core.Tests.TestSupport;

namespace Saldo.Core.Tests;

/// <summary>The user's own server: the same contract as every storage, over real HTTP, and what only WebDAV has.</summary>
public sealed class WebDavStorageTests : CloudStorageContractTests, IAsyncLifetime
{
    private readonly FakeWebDavServer _server = new();
    private readonly string _keys = Path.Combine(Path.GetTempPath(), "SaldoWebDav_" + Guid.NewGuid());
    private readonly WebDavConnector _connector;

    public WebDavStorageTests() => _connector = new WebDavConnector(new SecretStore(_keys, new TestProtector()), new ListLog());

    protected override ICloudStorage Storage => _connector.Storage;

    public async Task InitializeAsync() =>
        await _connector.ConnectAsync(new ServerLogin(_server.Address, FakeWebDavServer.UserName, FakeWebDavServer.Password));

    public Task DisposeAsync()
    {
        _server.Dispose();
        Directory.Delete(_keys, recursive: true);
        return Task.CompletedTask;
    }

    private async Task<CloudProblem> ProblemOfAsync(Func<Task> work) => (await Assert.ThrowsAsync<CloudStorageException>(work)).Problem;

    [Fact]
    public async Task TheFiles_GoInASaldoFolder_WithNothingLeftBesideThem()
    {
        await Storage.WriteAsync("a.saldo", new MemoryStream([1]));

        Assert.Equal(["/dav/Saldo/a.saldo"], _server.Paths);
    }

    [Fact]
    public async Task NamesWithSpacesAndSigns_ComeBackAsTheyWere()
    {
        const string name = "Saldo backup + é #1 100%.saldo";
        await Storage.WriteAsync(name, new MemoryStream([1, 2]));

        Assert.Equal(name, Assert.Single(await Storage.ListAsync()).Name);
        await Storage.DeleteAsync(name);
        Assert.Empty(await Storage.ListAsync());
    }

    [Fact]
    public async Task AWriteThatFails_LeavesTheOldFileAsItWas()
    {
        await Storage.WriteAsync("a.saldo", new MemoryStream("old"u8.ToArray()));
        foreach (var failing in new[] { "PUT", "MOVE" })
        {
            _server.FailWith = method => method == failing ? HttpStatusCode.InternalServerError : null;
            Assert.Equal(CloudProblem.Offline, await ProblemOfAsync(() => Storage.WriteAsync("a.saldo", new MemoryStream("new"u8.ToArray()))));
        }

        _server.FailWith = null;
        using var back = new MemoryStream();
        await Storage.ReadAsync("a.saldo", back);
        Assert.Equal("old"u8.ToArray(), back.ToArray());
        Assert.Equal(["/dav/Saldo/a.saldo"], _server.Paths);
    }

    [Fact]
    public async Task AnUploadBrokenOffLongAgo_IsNotListed_AndIsClearedAway()
    {
        _server.Put("/dav/Saldo/old.saldo.partial", [1], DateTime.UtcNow.AddDays(-2));
        _server.Put("/dav/Saldo/busy.saldo.partial", [1], DateTime.UtcNow);

        Assert.Empty(await Storage.ListAsync());
        Assert.Equal(["/dav/Saldo/busy.saldo.partial"], _server.Paths);
    }

    [Fact]
    public async Task BehindAProxy_AFileIsStillPutInPlace()
    {
        _server.RefusesFullDestination = true;
        await Storage.WriteAsync("a.saldo", new MemoryStream([1]));

        Assert.Equal(["/dav/Saldo/a.saldo"], _server.Paths);
    }

    [Theory]
    [InlineData(HttpStatusCode.InsufficientStorage, CloudProblem.Full)]
    [InlineData(HttpStatusCode.Forbidden, CloudProblem.Refused)]
    [InlineData(HttpStatusCode.ServiceUnavailable, CloudProblem.Offline)]
    public async Task WhatTheServerAnswers_IsSaidAsWhatItMeans(HttpStatusCode answer, CloudProblem meaning)
    {
        _server.FailWith = _ => answer;

        Assert.Equal(meaning, await ProblemOfAsync(() => Storage.WriteAsync("a.saldo", new MemoryStream([1]))));
    }

    [Fact]
    public async Task APasswordChangedOnTheServer_IsNotSignedIn()
    {
        _server.Accepts = "another";

        Assert.Equal(CloudProblem.NotSignedIn, await ProblemOfAsync(() => Storage.ListAsync()));
    }

    /// <summary>Never an empty folder: sync and backup would act on it.</summary>
    [Fact]
    public async Task AHotelsSignInPage_IsNoConnection_NotAnEmptyFolder()
    {
        _server.IsCaptivePortal = true;

        Assert.Equal(CloudProblem.Offline, await ProblemOfAsync(() => Storage.ListAsync()));
        Assert.Equal(CloudProblem.Offline, await ProblemOfAsync(() => Storage.ReadAsync("a.saldo", new MemoryStream())));
        Assert.Equal(CloudProblem.Offline, await ProblemOfAsync(() => Storage.WriteAsync("a.saldo", new MemoryStream([1]))));
        Assert.Equal(CloudProblem.Offline, await ProblemOfAsync(() => Storage.DeleteAsync("a.saldo")));
    }

    [Fact]
    public async Task AServerThatIsOff_IsNoConnection()
    {
        _server.Dispose();

        Assert.Equal(CloudProblem.Offline, await ProblemOfAsync(() => Storage.ListAsync()));
    }
}

/// <summary>Connecting a server: finding its folder, saying what is wrong, and keeping the password safe.</summary>
public sealed class WebDavConnectorTests : IDisposable
{
    private readonly string _keys = Path.Combine(Path.GetTempPath(), "SaldoWebDav_" + Guid.NewGuid());
    private readonly ListLog _log = new();

    public void Dispose()
    {
        if (Directory.Exists(_keys))
        {
            Directory.Delete(_keys, recursive: true);
        }
    }

    private WebDavConnector NewConnector() => new(new SecretStore(_keys, new TestProtector(), _log), _log);

    private static ServerLogin Login(string address, string password = FakeWebDavServer.Password) => new(address, FakeWebDavServer.UserName, password);

    private async Task<ServerSignInException> FailsAsync(ServerLogin login)
    {
        var connector = NewConnector();
        var ex = await Assert.ThrowsAsync<ServerSignInException>(() => connector.ConnectAsync(login));
        Assert.False(connector.IsSignedIn);
        return ex;
    }

    [Theory]
    [InlineData("")]
    [InlineData("/index.php/apps/files/files?dir=/")]
    [InlineData("/apps/dashboard/")]
    [InlineData("/remote.php/dav/files/anna")]
    public async Task ANextcloud_IsFoundFromTheAddressInTheBrowser(string typed)
    {
        using var server = new FakeWebDavServer("/remote.php/dav/files/anna/");
        var connector = NewConnector();

        Assert.Equal($"anna @ localhost:{server.Port}", await connector.ConnectAsync(Login(server.Root + typed)));
        Assert.Equal(server.Address, connector.Account!.Address);
        Assert.Empty(server.Paths);
    }

    [Fact]
    public async Task TheSignIn_IsKept_ButNeverReadableOrInTheLog()
    {
        using var server = new FakeWebDavServer();
        await NewConnector().ConnectAsync(Login(server.Address));

        var again = NewConnector();
        Assert.True(again.IsSignedIn);
        Assert.Empty(await again.Storage.ListAsync());
        foreach (var file in Directory.GetFiles(_keys))
        {
            Assert.DoesNotContain("geheim", await File.ReadAllTextAsync(file), StringComparison.Ordinal);
        }

        Assert.DoesNotContain("geheim", _log.All, StringComparison.Ordinal);
        Assert.DoesNotContain("localhost", _log.All, StringComparison.Ordinal);

        await again.SignOutAsync();
        Assert.False(again.IsSignedIn);
        Assert.False(NewConnector().IsSignedIn);
    }

    [Fact]
    public async Task WhatStandsInTheWay_IsToldApart()
    {
        using var server = new FakeWebDavServer();
        Assert.Equal(ServerProblem.Address, (await FailsAsync(Login("ht!tp:// x"))).Problem);
        Assert.Equal(ServerProblem.NotSecure, (await FailsAsync(Login("http://cloud.example.com"))).Problem);
        Assert.Equal(ServerProblem.WrongLogin, (await FailsAsync(Login(server.Address, "wrong"))).Problem);
        Assert.Equal(ServerProblem.NotWebDav, (await FailsAsync(Login(server.Root + "/elsewhere"))).Problem);

        server.FailWith = method => method == "PUT" ? HttpStatusCode.Forbidden : null;
        Assert.Equal(ServerProblem.CannotSave, (await FailsAsync(Login(server.Address))).Problem);
        server.FailWith = method => method == "PUT" ? HttpStatusCode.InsufficientStorage : null;
        Assert.Equal(ServerProblem.Full, (await FailsAsync(Login(server.Address))).Problem);

        server.Dispose();
        Assert.Equal(ServerProblem.Unreachable, (await FailsAsync(Login(server.Address))).Problem);
    }

    [Fact]
    public async Task AFailedNewSignIn_LeavesTheOneBeforeInUse()
    {
        using var server = new FakeWebDavServer();
        var connector = NewConnector();
        await connector.ConnectAsync(Login(server.Address));

        await Assert.ThrowsAsync<ServerSignInException>(() => connector.ConnectAsync(Login(server.Address, "wrong")));

        Assert.Empty(await connector.Storage.ListAsync());
    }

    /// <summary>A home server's own certificate: refused, with its fingerprint; accepted once that very one is trusted.</summary>
    [Fact]
    public async Task ACertificateOfTheServersOwn_IsAcceptedOnlyWhenItsFingerprintIsTrusted()
    {
        using var trusted = NewCertificate();
        using var other = NewCertificate();
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var address = $"https://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/";
        var shown = trusted;
        _ = Task.Run(async () =>
        {
            while (true)
            {
                using var client = await listener.AcceptTcpClientAsync();
                try
                {
                    await using var tls = new SslStream(client.GetStream());
                    await tls.AuthenticateAsServerAsync(shown);
                    _ = await tls.ReadAsync(new byte[4096]);
                    await tls.WriteAsync("HTTP/1.1 401 Unauthorized\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"u8.ToArray());
                }
                catch (Exception ex) when (ex is IOException or System.Security.Authentication.AuthenticationException)
                {
                    // The caller turned the certificate down.
                }
            }
        });

        var refused = await FailsAsync(Login(address));
        Assert.Equal(ServerProblem.Certificate, refused.Problem);
        Assert.Equal(string.Join(':', SHA256.HashData(trusted.RawData).Select(b => b.ToString("X2"))), refused.Certificate);

        // Trusted: the connection is made, and the (wrong) password is what is talked about.
        Assert.Equal(ServerProblem.WrongLogin, (await FailsAsync(Login(address) with { TrustedCertificate = refused.Certificate })).Problem);

        // Another certificate in its place is not that one.
        shown = other;
        Assert.Equal(ServerProblem.Certificate, (await FailsAsync(Login(address) with { TrustedCertificate = refused.Certificate })).Problem);
    }

    [Theory]
    [InlineData("cloud.example.com", "https://cloud.example.com/")]
    [InlineData("  https://nas.local:5006/home ", "https://nas.local:5006/home/")]
    [InlineData("davs://me:secret@cloud.example.com/dav?x=1#y", "https://cloud.example.com/dav/")]
    [InlineData("ftp://cloud.example.com", null)]
    [InlineData("", null)]
    public void AnAddress_IsReadLeniently(string typed, string? read) => Assert.Equal(read, ServerAddress.Parse(typed)?.AbsoluteUri);

    [Theory]
    [InlineData("http://192.168.1.10/", true)]
    [InlineData("http://172.20.0.1/", true)]
    [InlineData("http://100.100.1.1/", true)]
    [InlineData("http://[fd00::1]/", true)]
    [InlineData("http://nas/", true)]
    [InlineData("http://nas.fritz.box/", true)]
    [InlineData("http://8.8.8.8/", false)]
    [InlineData("http://172.32.0.1/", false)]
    [InlineData("http://[2001:db8::1]/", false)]
    [InlineData("http://local.example.com/", false)]
    public void OnlyAHomeNetwork_CountsAsHome(string address, bool home) => Assert.Equal(home, ServerAddress.IsAtHome(new Uri(address)));

    private static X509Certificate2 NewCertificate()
    {
        using var key = RSA.Create(2048);
        using var made = new CertificateRequest("CN=nas.local", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)
            .CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(1));

        // Windows' TLS needs the key as a file would give it.
        return X509CertificateLoader.LoadPkcs12(made.Export(X509ContentType.Pkcs12), null);
    }
}
