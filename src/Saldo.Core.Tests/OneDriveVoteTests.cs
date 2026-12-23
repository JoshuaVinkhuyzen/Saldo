using System.Net;
using Saldo.Core.Diagnostics;
using Saldo.Core.Feedback;
using Saldo.Core.Services;
using Saldo.Core.Tests.TestSupport;
using Saldo.Core.Transfer;

namespace Saldo.Core.Tests;

/// <summary>"Ask for OneDrive": one anonymous vote per Saldo, sent with the same number however often it is tried.</summary>
public sealed class OneDriveVoteTests : IDisposable
{
    private static readonly Uri Relay = new("https://relay.example/");

    private readonly SqliteTestDatabase _db = new();
    private readonly List<string> _bodies = [];

    public void Dispose() => _db.Dispose();

    private OneDriveVote Vote(HttpStatusCode status) => new(
        new HttpClient(new FakeHttpHandler(async (request, ct) =>
        {
            Assert.Equal("https://relay.example/vote", request.RequestUri!.AbsoluteUri);
            Assert.Equal("Saldo/0.7.0", request.Headers.UserAgent.ToString());
            _bodies.Add(await request.Content!.ReadAsStringAsync(ct));
            return new HttpResponseMessage(status);
        })),
        Relay, _db.Settings, NullLog.Instance);

    [Fact]
    public async Task AVoteIsSentOnce_AndRemembered()
    {
        var vote = Vote(HttpStatusCode.OK);
        Assert.False(await vote.HasVotedAsync());

        Assert.Equal(SendOutcome.Sent, await vote.SendAsync("0.7.0"));
        Assert.Equal(SendOutcome.Sent, await vote.SendAsync("0.7.0"));

        Assert.True(await vote.HasVotedAsync());
        var id = await _db.Settings.GetAsync(SettingKeys.OneDriveVoteId);
        Assert.Equal($$"""{"feature":"onedrive","id":"{{id}}"}""", Assert.Single(_bodies));
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests, SendOutcome.Busy)]
    [InlineData(HttpStatusCode.NotFound, SendOutcome.Failed)]
    public async Task ARefusedVote_CanBeTriedAgain_WithTheSameNumber(HttpStatusCode status, SendOutcome expected)
    {
        Assert.Equal(expected, await Vote(status).SendAsync("0.7.0"));
        Assert.False(await Vote(status).HasVotedAsync());

        Assert.Equal(SendOutcome.Sent, await Vote(HttpStatusCode.OK).SendAsync("0.7.0"));
        Assert.Equal(2, _bodies.Count);
        Assert.Equal(_bodies[0], _bodies[1]);
    }

    [Fact]
    public async Task Offline_OrNoAnswer_IsNoConnection()
    {
        var offline = new OneDriveVote(new HttpClient(FakeHttpHandler.Offline()), Relay, _db.Settings, NullLog.Instance);
        Assert.Equal(SendOutcome.NoConnection, await offline.SendAsync("0.7.0"));

        var hanging = new OneDriveVote(new HttpClient(FakeHttpHandler.Hanging()), Relay, _db.Settings, NullLog.Instance, TimeSpan.FromMilliseconds(50));
        Assert.Equal(SendOutcome.NoConnection, await hanging.SendAsync("0.7.0"));
        Assert.False(await hanging.HasVotedAsync());
    }

    [Fact]
    public void TheVote_StaysOnThisDevice()
    {
        Assert.False(SaldoExport.SettingIsCarried(SettingKeys.OneDriveVoteId));
        Assert.False(SaldoExport.SettingIsCarried(SettingKeys.OneDriveVoted));
    }
}
