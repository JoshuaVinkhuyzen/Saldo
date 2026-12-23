using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Saldo.Core.Diagnostics;

namespace Saldo.Core.Feedback;

/// <summary>How sending a report went.</summary>
public enum SendOutcome
{
    /// <summary>The report is an issue on GitHub now.</summary>
    Sent,

    /// <summary>No answer, or no route: the person is offline.</summary>
    NoConnection,

    /// <summary>Too many reports from here just now (the relay's rate limit).</summary>
    Busy,

    /// <summary>Anything else: the relay or GitHub said no. The details are in the log.</summary>
    Failed,

    /// <summary>Not sent now (offline, or busy), but kept on this device to go by itself later (<see cref="BugReporting"/>).</summary>
    Queued,
}

/// <summary>What goes to the relay: the issue's title and body, as GitHub will show them.</summary>
public sealed record OutgoingReport(
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("body")] string Body)
{
    /// <summary>A report as it goes: <see cref="IssueLink.Title"/> and <see cref="BugReportSender.Body"/>.</summary>
    public static OutgoingReport From(BugReport report) => new(IssueLink.Title(report), BugReportSender.Body(report));
}

/// <param name="Outcome">How it went.</param>
/// <param name="Number">The issue's number, when sent.</param>
/// <param name="Link">The issue's page, when sent and it is an https address on GitHub.</param>
public sealed record SendResult(SendOutcome Outcome, int? Number = null, Uri? Link = null);

/// <summary>Sends a bug report from inside Saldo (0.6.0, Joshua's choice on 2026-12-07).</summary>
public interface IBugReportSender
{
    Task<SendResult> SendAsync(OutgoingReport report, string version, CancellationToken ct = default);
}

/// <summary>
/// Where reports sent from inside Saldo go: Saldo's own relay, a Cloudflare Worker that holds the
/// GitHub token and files the issue (relay/bug-reports). The token is never in the app, since
/// anyone could take it out of the exe or the APK.
/// </summary>
public static class ReportRelay
{
    /// <summary>
    /// The relay's address (relay/bug-reports/README.md; deployed by Joshua on 2026-12-09). Null
    /// would leave the dialog offering only "Open on GitHub". Versions out there keep sending here,
    /// so keep this address alive.
    /// </summary>
    public const string? Address = "https://saldo-bug-reports.saldo-ledger-app.workers.dev/";

    /// <summary>Points the reports somewhere else: a stand-in on this computer, or a relay deployed under another name.</summary>
    public const string OverrideVariable = "SALDO_REPORT_URL";

    /// <summary>The address to send to, or null when there is none: <see cref="OverrideVariable"/> first, if it is http or https.</summary>
    public static Uri? FromEnvironment()
    {
        foreach (var text in new[] { Environment.GetEnvironmentVariable(OverrideVariable), Address })
        {
            if (Uri.TryCreate(text, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https")
            {
                return uri;
            }
        }

        return null;
    }
}

/// <summary>
/// Posts a <see cref="BugReport"/> to the relay as JSON (a title and the issue's body, as
/// <see cref="IssueLink.Body"/> writes it) and reads back the issue's number and page. One
/// request; the log is the only one to learn why one failed.
/// </summary>
public sealed class BugReportSender : IBugReportSender
{
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(20);

    /// <summary>What the relay takes: GitHub's limit on an issue's body, with room for its own line.</summary>
    public const int MaxBody = 60000;

    private readonly HttpClient _http;
    private readonly Uri _relay;
    private readonly ILog _log;
    private readonly TimeSpan _timeout;

    public BugReportSender(HttpClient http, Uri relay, ILog log, TimeSpan? timeout = null)
    {
        _http = http;
        _relay = relay;
        _log = log;
        _timeout = timeout ?? DefaultTimeout;
    }

    /// <summary>The address reports go to: the relay's <c>/report</c>.</summary>
    public Uri Endpoint => new(_relay, "report");

    public async Task<SendResult> SendAsync(OutgoingReport report, string version, CancellationToken ct = default)
    {
        await Background.Hop();
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(_timeout);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, Endpoint)
            {
                Content = JsonContent.Create(report),
            };
            request.Headers.UserAgent.Add(new ProductInfoHeaderValue("Saldo", Safe(version)));

            using var response = await _http.SendAsync(request, limit.Token);
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                _log.Info("Bug report: the relay is busy (429).");
                return new SendResult(SendOutcome.Busy);
            }

            if (!response.IsSuccessStatusCode)
            {
                _log.Info($"Bug report: the relay answered {(int)response.StatusCode}.");
                return new SendResult(SendOutcome.Failed);
            }

            var answer = await response.Content.ReadFromJsonAsync<Answer>(limit.Token);
            var link = Uri.TryCreate(answer?.Url, UriKind.Absolute, out var uri) && uri.Scheme == "https" && uri.Host == "github.com"
                ? uri
                : null;
            _log.Info($"Bug report: sent as issue {answer?.Number}.");
            return new SendResult(SendOutcome.Sent, answer?.Number, link);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            _log.Info("Bug report: no answer in time.");
            return new SendResult(SendOutcome.NoConnection);
        }
        catch (HttpRequestException ex)
        {
            _log.Info($"Bug report: no connection ({ex.GetType().Name}).");
            return new SendResult(SendOutcome.NoConnection);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or IOException)
        {
            _log.Error("Bug report: the relay's answer could not be read.", ex);
            return new SendResult(SendOutcome.Failed);
        }
    }

    /// <summary>The issue's body, the log cut from its oldest line first to stay within <see cref="MaxBody"/>.</summary>
    public static string Body(BugReport report)
    {
        var log = report.LogTail?.ToList();
        var fields = new[] { report.WhatHappened.Trim(), report.Steps.Trim(), report.Expected.Trim() };
        while (true)
        {
            var body = IssueLink.Body(fields, report.About, log);
            if (body.Length <= MaxBody)
            {
                return body;
            }

            if (log is { Count: > 0 })
            {
                log.RemoveAt(0);
                continue;
            }

            return body[..MaxBody];
        }
    }

    // A version such as "0.6.0-test" is a valid product version; anything stranger is left as "unknown".
    internal static string Safe(string version) =>
        version.Length > 0 && version.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '+') ? version : "unknown";

    private sealed record Answer(
        [property: JsonPropertyName("number")] int? Number,
        [property: JsonPropertyName("url")] string? Url);
}
