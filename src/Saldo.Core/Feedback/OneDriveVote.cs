using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Saldo.Core.Diagnostics;
using Saldo.Core.Services;

namespace Saldo.Core.Feedback;

/// <summary>
/// "Ask for OneDrive" (Joshua, 2026-12-22): one anonymous vote to Saldo's relay
/// (relay/bug-reports), so Joshua can see how many people want OneDrive before building it.
/// <list type="bullet">
/// <item><b>One vote per Saldo.</b> A random number is made at the first try and kept in the
/// settings before anything is sent. The relay counts a number once, so a vote whose answer got
/// lost can be sent again without counting twice.</item>
/// <item><b>Nothing else goes</b>: the number, what is asked for, and Saldo's version in the
/// User-Agent. The number is used for nothing else, never synced and never exported.</item>
/// </list>
/// </summary>
public sealed class OneDriveVote
{
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(20);

    private readonly HttpClient _http;
    private readonly Uri _relay;
    private readonly ISettingsService _settings;
    private readonly ILog _log;
    private readonly TimeSpan _timeout;

    public OneDriveVote(HttpClient http, Uri relay, ISettingsService settings, ILog log, TimeSpan? timeout = null)
    {
        _http = http;
        _relay = relay;
        _settings = settings;
        _log = log;
        _timeout = timeout ?? DefaultTimeout;
    }

    /// <summary>The address votes go to: the relay's <c>/vote</c>.</summary>
    public Uri Endpoint => new(_relay, "vote");

    /// <summary>Whether this Saldo's vote was counted.</summary>
    public Task<bool> HasVotedAsync(CancellationToken ct = default) =>
        _settings.GetAsync(SettingKeys.OneDriveVoted, false, ct);

    /// <summary>Sends the vote, once: after it was counted this answers <see cref="SendOutcome.Sent"/> without a request.</summary>
    public async Task<SendOutcome> SendAsync(string version, CancellationToken ct = default)
    {
        await Background.Hop();
        if (await HasVotedAsync(ct))
        {
            return SendOutcome.Sent;
        }

        if (!Guid.TryParse(await _settings.GetAsync(SettingKeys.OneDriveVoteId, ct), out var id))
        {
            id = Guid.NewGuid();
            await _settings.SetAsync(SettingKeys.OneDriveVoteId, id.ToString("D"), ct);
        }

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(_timeout);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, Endpoint)
            {
                Content = JsonContent.Create(new Vote("onedrive", id.ToString("D"))),
            };
            request.Headers.UserAgent.Add(new ProductInfoHeaderValue("Saldo", BugReportSender.Safe(version)));

            using var response = await _http.SendAsync(request, limit.Token);
            if (!response.IsSuccessStatusCode)
            {
                _log.Info($"Vote for OneDrive: the relay answered {(int)response.StatusCode}.");
                return response.StatusCode == HttpStatusCode.TooManyRequests ? SendOutcome.Busy : SendOutcome.Failed;
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            _log.Info("Vote for OneDrive: no answer in time.");
            return SendOutcome.NoConnection;
        }
        catch (HttpRequestException ex)
        {
            _log.Info($"Vote for OneDrive: no connection ({ex.GetType().Name}).");
            return SendOutcome.NoConnection;
        }

        await _settings.SetAsync(SettingKeys.OneDriveVoted, true, ct);
        _log.Info("Vote for OneDrive: counted.");
        return SendOutcome.Sent;
    }

    private sealed record Vote(
        [property: JsonPropertyName("feature")] string Feature,
        [property: JsonPropertyName("id")] string Id);
}
