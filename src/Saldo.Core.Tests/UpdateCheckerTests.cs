using System.Net;
using System.Text;
using Saldo.Core.Tests.TestSupport;
using Saldo.Core.Updates;

namespace Saldo.Core.Tests;

/// <summary>
/// The check for updates (0.5.0) against a fake handler: no test here reaches the network. What it
/// must get right is both ways of failing: a computer that is offline, and an answer that is not
/// a release, and that it asks for nothing but a version number.
/// </summary>
public sealed class UpdateCheckerTests
{
    private static readonly UpdateSource Source = UpdateSource.Default;

    private readonly UpdateLog _log = new();

    private UpdateChecker Checker(FakeHttpHandler handler, TimeSpan? timeout = null, UpdateSource? source = null) =>
        new(new HttpClient(handler), source ?? Source, _log, timeout);

    [Fact]
    public async Task ANewerRelease_IsAvailable_WithItsVersionAndPage()
    {
        var handler = FakeHttpHandler.Release("v0.6.0", "https://github.com/JoshuaVinkhuyzen/Saldo/releases/tag/v0.6.0");

        var result = await Checker(handler).CheckAsync("0.5.0");

        Assert.Equal(UpdateOutcome.Available, result.Outcome);
        Assert.Equal("0.6.0", result.LatestVersion);
        Assert.Equal("https://github.com/JoshuaVinkhuyzen/Saldo/releases/tag/v0.6.0", result.ReleasePage);
    }

    [Fact]
    public async Task TheSameVersion_IsUpToDate()
    {
        var result = await Checker(FakeHttpHandler.Release("v0.5.0")).CheckAsync("0.5.0");

        Assert.Equal(UpdateOutcome.UpToDate, result.Outcome);
        Assert.Null(result.LatestVersion);
        Assert.Null(result.ReleasePage);
    }

    [Fact]
    public async Task AnOlderRelease_IsUpToDate()
    {
        var result = await Checker(FakeHttpHandler.Release("v0.4.0")).CheckAsync("0.5.0");

        Assert.Equal(UpdateOutcome.UpToDate, result.Outcome);
    }

    [Fact]
    public async Task ZeroPointTen_IsNewerThanZeroPointNine()
    {
        var result = await Checker(FakeHttpHandler.Release("v0.10.0")).CheckAsync("0.9.0");

        Assert.Equal(UpdateOutcome.Available, result.Outcome);
        Assert.Equal("0.10.0", result.LatestVersion);
    }

    [Theory]
    [InlineData("not json at all")]
    [InlineData("")]
    [InlineData("{\"tag_name\": ")]
    [InlineData("[]")]
    [InlineData("\"v0.6.0\"")]
    [InlineData("null")]
    public async Task AnAnswerThatIsNotAReleaseObject_IsAFailure_NotACrash(string body)
    {
        var result = await Checker(FakeHttpHandler.Replying(body)).CheckAsync("0.5.0");

        Assert.Equal(UpdateOutcome.Failed, result.Outcome);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"html_url\":\"https://github.com/x/y\"}")]
    [InlineData("{\"tag_name\":null}")]
    [InlineData("{\"tag_name\":6}")]
    [InlineData("{\"tag_name\":\"nightly\"}")]
    [InlineData("{\"tag_name\":\"v0.6.0-beta\"}")]
    public async Task AReleaseWithNoUsableTag_IsAFailure(string body)
    {
        var result = await Checker(FakeHttpHandler.Replying(body)).CheckAsync("0.5.0");

        Assert.Equal(UpdateOutcome.Failed, result.Outcome);
    }

    [Theory]
    [InlineData("{\"tag_name\":\"v9.0.0\",\"draft\":true}")]
    [InlineData("{\"tag_name\":\"v9.0.0\",\"prerelease\":true}")]
    public async Task ADraftOrAPreRelease_DoesNotCount(string body)
    {
        var result = await Checker(FakeHttpHandler.Replying(body)).CheckAsync("0.5.0");

        Assert.NotEqual(UpdateOutcome.Available, result.Outcome);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData((HttpStatusCode)429)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task AnErrorStatus_IsAFailure_NotNoConnection(HttpStatusCode status)
    {
        var result = await Checker(FakeHttpHandler.Replying("{\"message\":\"nope\"}", status)).CheckAsync("0.5.0");

        Assert.Equal(UpdateOutcome.Failed, result.Outcome);
    }

    [Fact]
    public async Task NoConnection_IsSaidAsNoConnection()
    {
        var result = await Checker(FakeHttpHandler.Offline()).CheckAsync("0.5.0");

        Assert.Equal(UpdateOutcome.NoConnection, result.Outcome);
        Assert.Contains(_log.Lines, line => line.StartsWith("info: Update check: no connection"));
    }

    [Fact]
    public async Task AConnectionThatHangs_TimesOut_AsNoConnection()
    {
        var checker = Checker(FakeHttpHandler.Hanging(), timeout: TimeSpan.FromMilliseconds(150));
        var watch = System.Diagnostics.Stopwatch.StartNew();

        var result = await checker.CheckAsync("0.5.0");

        Assert.Equal(UpdateOutcome.NoConnection, result.Outcome);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), "a hanging connection must be given up on");
    }

    [Fact]
    public void TheDefaultWait_IsAFewSeconds()
    {
        Assert.InRange(UpdateChecker.DefaultTimeout.TotalSeconds, 2, 10);
    }

    [Fact]
    public async Task WhenTheCallerGivesUp_TheCancellationReachesIt()
    {
        using var cancel = new CancellationTokenSource();
        var checker = Checker(FakeHttpHandler.Hanging());

        var pending = checker.CheckAsync("0.5.0", cancel.Token);
        cancel.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
    }

    [Fact]
    public async Task AnAnswerFarLongerThanAReleaseIsNotRead()
    {
        var huge = "{\"tag_name\":\"v9.0.0\",\"pad\":\"" + new string('x', 700 * 1024) + "\"}";

        var result = await Checker(FakeHttpHandler.Replying(huge)).CheckAsync("0.5.0");

        Assert.Equal(UpdateOutcome.Failed, result.Outcome);
    }

    [Fact]
    public async Task ItAsksForTheLatestRelease_WithAPlainGet_AndSaysNothingAboutTheUser()
    {
        var handler = FakeHttpHandler.Release("v0.6.0");

        await Checker(handler).CheckAsync("0.5.0");

        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.Equal(Source.LatestRelease, request.RequestUri);
        Assert.Null(request.Content);
        Assert.Equal("Saldo/0.5.0", request.Headers.UserAgent.ToString());
        Assert.Null(request.Headers.Authorization);
        Assert.False(request.Headers.Contains("Cookie"));
        Assert.False(request.Headers.Contains("Referer"));

        // Every header there is: the three that name the client and what it accepts, nothing else.
        var names = request.Headers.Select(h => h.Key).Order().ToList();
        Assert.Equal(["Accept", "User-Agent"], names);
    }

    [Fact]
    public async Task APageThatIsNotHttps_IsReplacedByTheReleasesPage()
    {
        var handler = FakeHttpHandler.Release("v0.6.0", "http://example.com/phish");

        var result = await Checker(handler).CheckAsync("0.5.0");

        Assert.Equal(UpdateOutcome.Available, result.Outcome);
        Assert.Equal(Source.ReleasesPage.AbsoluteUri, result.ReleasePage);
    }

    [Fact]
    public async Task AMissingPage_FallsBackToTheReleasesPage()
    {
        var result = await Checker(FakeHttpHandler.Replying("{\"tag_name\":\"v0.6.0\"}")).CheckAsync("0.5.0");

        Assert.Equal(UpdateOutcome.Available, result.Outcome);
        Assert.Equal(Source.ReleasesPage.AbsoluteUri, result.ReleasePage);
    }

    [Fact]
    public async Task AStandInOnThisComputer_MayBeAnHttpPage()
    {
        var source = new UpdateSource(new Uri("http://localhost:5999/latest"), new Uri("http://localhost:5999/"));
        var handler = FakeHttpHandler.Release("v0.6.0", "http://localhost:5999/release");

        var result = await Checker(handler, source: source).CheckAsync("0.5.0");

        Assert.Equal("http://localhost:5999/release", result.ReleasePage);
    }

    [Fact]
    public async Task AVersionItCannotCompare_IsAFailure_AndAsksNothing()
    {
        var handler = FakeHttpHandler.Release("v0.6.0");

        var result = await Checker(handler).CheckAsync("?");

        Assert.Equal(UpdateOutcome.Failed, result.Outcome);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task EveryOutcome_LeavesALineInTheLog()
    {
        await Checker(FakeHttpHandler.Release("v0.6.0")).CheckAsync("0.5.0");
        await Checker(FakeHttpHandler.Release("v0.5.0")).CheckAsync("0.5.0");
        await Checker(FakeHttpHandler.Replying("x")).CheckAsync("0.5.0");

        Assert.Equal(3, _log.Lines.Count(line => line.Contains("Update check")));
    }

    [Fact]
    public async Task TheBodyIsReadAsUtf8()
    {
        var handler = new FakeHttpHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(Encoding.UTF8.GetBytes("{\"tag_name\":\"v0.6.0\",\"name\":\"Saldo 0.6.0 — één\"}")),
        }));

        var result = await Checker(handler).CheckAsync("0.5.0");

        Assert.Equal(UpdateOutcome.Available, result.Outcome);
    }
}
