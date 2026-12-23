using System.Net;
using System.Text.Json;
using Saldo.Core.Diagnostics;
using Saldo.Core.Feedback;
using Saldo.Core.Tests.TestSupport;

namespace Saldo.Core.Tests;

/// <summary>
/// Report a bug from inside Saldo (0.6.0): the report goes to Saldo's relay as JSON, and one
/// written offline is kept in the data folder's Reports and sent later. Nothing reaches the network.
/// </summary>
public sealed class BugReportSendingTests : IDisposable
{
    private static readonly Uri Relay = new("https://relay.example/");
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "saldo-tests-reports", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    private static BugReport Report(string title = "Crash", IReadOnlyList<string>? log = null) =>
        new(title, "It closed.", "Open Analytics", "", ["Saldo 0.6.0", "Windows"], log);

    private static FakeHttpHandler Issue(int number) =>
        FakeHttpHandler.Replying($$"""{"number":{{number}},"url":"https://github.com/JoshuaVinkhuyzen/Saldo/issues/{{number}}"}""", HttpStatusCode.Created);

    /// <summary>Answers like <paramref name="inner"/>, noting each request's body first (it is gone once sent).</summary>
    private static FakeHttpHandler Noting(List<string> bodies, Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> inner) =>
        new(async (request, ct) =>
        {
            bodies.Add(await request.Content!.ReadAsStringAsync(ct));
            return await inner(request, ct);
        });

    private static BugReportSender Sender(FakeHttpHandler http) => new(new HttpClient(http), Relay, NullLog.Instance);

    private string[] Kept() => Directory.Exists(_folder) ? Directory.GetFiles(_folder) : [];

    [Fact]
    public async Task Send_PostsTheTitleAndBody_AsSaldo_AndReadsTheIssue()
    {
        var http = Issue(12);
        string? sent = null;
        var capture = new FakeHttpHandler(async (request, ct) =>
        {
            sent = await request.Content!.ReadAsStringAsync(ct);
            return await new HttpMessageInvoker(http).SendAsync(request, ct);
        });

        var result = await Sender(capture).SendAsync(OutgoingReport.From(Report()), "0.6.0");

        Assert.Equal(SendOutcome.Sent, result.Outcome);
        Assert.Equal(12, result.Number);
        Assert.Equal("https://github.com/JoshuaVinkhuyzen/Saldo/issues/12", result.Link!.AbsoluteUri);
        var request = Assert.Single(capture.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("https://relay.example/report", request.RequestUri!.AbsoluteUri);
        Assert.Equal("Saldo/0.6.0", request.Headers.UserAgent.ToString());
        using var json = JsonDocument.Parse(sent!);
        Assert.Equal("Crash", json.RootElement.GetProperty("title").GetString());
        Assert.Contains("It closed.", json.RootElement.GetProperty("body").GetString());
        Assert.Contains("- Saldo 0.6.0", json.RootElement.GetProperty("body").GetString());
    }

    [Fact]
    public async Task ALinkThatIsNotGitHub_IsNotOffered()
    {
        var http = FakeHttpHandler.Replying("""{"number":3,"url":"https://evil.example/x"}""", HttpStatusCode.Created);

        var result = await Sender(http).SendAsync(OutgoingReport.From(Report()), "0.6.0");

        Assert.Equal(SendOutcome.Sent, result.Outcome);
        Assert.Null(result.Link);
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests, SendOutcome.Busy)]
    [InlineData(HttpStatusCode.BadGateway, SendOutcome.Failed)]
    [InlineData(HttpStatusCode.Forbidden, SendOutcome.Failed)]
    public async Task AnAnswerThatIsNotAnIssue_SaysWhy(HttpStatusCode status, SendOutcome expected)
    {
        var result = await Sender(FakeHttpHandler.Replying("{}", status)).SendAsync(OutgoingReport.From(Report()), "0.6.0");
        Assert.Equal(expected, result.Outcome);
    }

    [Fact]
    public async Task Offline_IsNoConnection_AndAHangIsToo()
    {
        Assert.Equal(SendOutcome.NoConnection, (await Sender(FakeHttpHandler.Offline()).SendAsync(OutgoingReport.From(Report()), "0.6.0")).Outcome);

        var hanging = new BugReportSender(new HttpClient(FakeHttpHandler.Hanging()), Relay, NullLog.Instance, TimeSpan.FromMilliseconds(50));
        Assert.Equal(SendOutcome.NoConnection, (await hanging.SendAsync(OutgoingReport.From(Report()), "0.6.0")).Outcome);
    }

    [Fact]
    public void ALongLog_IsCutFromItsOldestLine_ToFitGitHub()
    {
        var log = Enumerable.Range(1, 2000).Select(i => $"line {i:D4} " + new string('x', 60)).ToList();

        var body = BugReportSender.Body(Report(log: log));

        Assert.True(body.Length <= BugReportSender.MaxBody);
        Assert.Contains("line 2000", body);
        Assert.DoesNotContain("line 0001", body);
    }

    [Fact]
    public async Task Offline_TheReportIsKept_AndGoesLater()
    {
        var online = false;
        var bodies = new List<string>();
        var http = Noting(bodies, (request, ct) => online
            ? new HttpMessageInvoker(Issue(7)).SendAsync(request, ct)
            : throw new HttpRequestException("No such host is known."));
        var reports = new BugReporting(Sender(http), _folder, NullLog.Instance);

        var result = await reports.SendAsync(Report("Offline crash"), "0.6.0");

        Assert.Equal(SendOutcome.Queued, result.Outcome);
        var file = Assert.Single(Kept());
        Assert.Contains("Offline crash", File.ReadAllText(file));
        Assert.Equal(0, await reports.SendPendingAsync("0.6.0")); // still offline: it stays
        Assert.Single(Kept());

        online = true;
        Assert.Equal(1, await reports.SendPendingAsync("0.6.0"));
        Assert.Empty(Kept());
        Assert.Contains("Offline crash", bodies[^1]);
    }

    [Fact]
    public async Task ARefusal_IsNotKept()
    {
        var reports = new BugReporting(Sender(FakeHttpHandler.Replying("{}", HttpStatusCode.BadGateway)), _folder, NullLog.Instance);

        var result = await reports.SendAsync(Report(), "0.6.0");

        Assert.Equal(SendOutcome.Failed, result.Outcome);
        Assert.Empty(Kept());
    }

    [Fact]
    public async Task AKeptReport_ThatTheRelayRefuses_StaysForAnotherTry()
    {
        var reports = new BugReporting(Sender(FakeHttpHandler.Offline()), _folder, NullLog.Instance);
        await reports.SendAsync(Report(), "0.6.0");

        var refusing = new BugReporting(Sender(FakeHttpHandler.Replying("{}", HttpStatusCode.BadGateway)), _folder, NullLog.Instance);
        Assert.Equal(0, await refusing.SendPendingAsync("0.6.0"));
        Assert.Single(Kept());
    }

    [Fact]
    public async Task AReportNotSentWithin30Days_IsDropped()
    {
        var now = new DateTime(2026, 12, 7, 12, 0, 0, DateTimeKind.Utc);
        var reports = new BugReporting(Sender(FakeHttpHandler.Offline()), _folder, NullLog.Instance, () => now);
        await reports.SendAsync(Report(), "0.6.0");

        var http = Issue(1);
        var later = new BugReporting(Sender(http), _folder, NullLog.Instance, () => now.AddDays(31));
        Assert.Equal(0, await later.SendPendingAsync("0.6.0"));
        Assert.Empty(Kept());
        Assert.Empty(http.Requests);
    }

    [Fact]
    public async Task KeptReports_GoOldestFirst()
    {
        var now = new DateTime(2026, 12, 7, 12, 0, 0, DateTimeKind.Utc);
        var offline = new BugReporting(Sender(FakeHttpHandler.Offline()), _folder, NullLog.Instance, () => now);
        await offline.SendAsync(Report("First"), "0.6.0");
        now = now.AddMinutes(5);
        await offline.SendAsync(Report("Second"), "0.6.0");

        var bodies = new List<string>();
        var http = Noting(bodies, (request, ct) => new HttpMessageInvoker(Issue(1)).SendAsync(request, ct));
        Assert.Equal(2, await new BugReporting(Sender(http), _folder, NullLog.Instance, () => now).SendPendingAsync("0.6.0"));
        Assert.Contains("First", bodies[0]);
        Assert.Contains("Second", bodies[1]);
    }

    [Fact]
    public void TheRelay_IsJoshuasWorker_OverHttps()
    {
        var relay = new Uri(ReportRelay.Address!);
        Assert.Equal("https", relay.Scheme);
        Assert.Equal("https://saldo-bug-reports.saldo-ledger-app.workers.dev/report", new BugReportSender(new HttpClient(), relay, NullLog.Instance).Endpoint.AbsoluteUri);
    }
}
