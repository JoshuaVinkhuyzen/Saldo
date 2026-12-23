using System.Net.Http.Headers;
using System.Text.Json;
using Saldo.Core.Diagnostics;

namespace Saldo.Core.Updates;

/// <summary>
/// Reads the latest release from <see cref="UpdateSource"/>: one unauthenticated GET, which says
/// who is asking only as "Saldo/version". The answer is the tag ("v0.6.0") and the release's
/// page; nothing else is looked at. GitHub's "latest" leaves out drafts and pre-releases.
/// </summary>
public sealed class UpdateChecker : IUpdateChecker
{
    /// <summary>Longer than this and the answer is not waited for: a check must never hold anything up.</summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(6);

    /// <summary>A release's JSON is a few kilobytes; this is far more than it needs.</summary>
    private const int MaxAnswerBytes = 512 * 1024;

    private readonly HttpClient _http;
    private readonly UpdateSource _source;
    private readonly ILog _log;
    private readonly TimeSpan _timeout;

    public UpdateChecker(HttpClient http, UpdateSource source, ILog log, TimeSpan? timeout = null)
    {
        _http = http;
        _source = source;
        _log = log;
        _timeout = timeout ?? DefaultTimeout;
    }

    public async Task<UpdateCheckResult> CheckAsync(string currentVersion, CancellationToken ct = default)
    {
        if (!ReleaseVersion.TryParse(currentVersion, out var current))
        {
            _log.Error($"Update check: this version, \"{currentVersion}\", is not one Saldo can compare.");
            return new UpdateCheckResult(UpdateOutcome.Failed);
        }

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(_timeout);

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, _source.LatestRelease);
            request.Headers.UserAgent.Add(new ProductInfoHeaderValue("Saldo", ReleaseVersion.Format(current)));
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));

            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, limit.Token);
            if (!response.IsSuccessStatusCode)
            {
                // 404 is "no release published yet"; 403 and 429 are GitHub's rate limit.
                _log.Info($"Update check: the answer was {(int)response.StatusCode}.");
                return new UpdateCheckResult(UpdateOutcome.Failed);
            }

            var body = await ReadLimitedAsync(response, limit.Token);
            return Interpret(body, current);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            _log.Info("Update check: no answer in time.");
            return new UpdateCheckResult(UpdateOutcome.NoConnection);
        }
        catch (HttpRequestException ex)
        {
            _log.Info($"Update check: no connection ({ex.GetType().Name}).");
            return new UpdateCheckResult(UpdateOutcome.NoConnection);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or IOException or InvalidDataException)
        {
            _log.Error("Update check: the answer could not be read.", ex);
            return new UpdateCheckResult(UpdateOutcome.Failed);
        }
    }

    private UpdateCheckResult Interpret(byte[] body, Version current)
    {
        using var document = JsonDocument.Parse(body);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            _log.Error("Update check: the answer was not a release.");
            return new UpdateCheckResult(UpdateOutcome.Failed);
        }

        if (Flag(root, "draft") || Flag(root, "prerelease"))
        {
            _log.Info("Update check: the answer was a draft or pre-release, which does not count.");
            return new UpdateCheckResult(UpdateOutcome.Failed);
        }

        var tag = root.TryGetProperty("tag_name", out var tagElement) && tagElement.ValueKind == JsonValueKind.String
            ? tagElement.GetString()
            : null;
        if (!ReleaseVersion.TryParse(tag, out var latest))
        {
            _log.Error("Update check: the release has no tag Saldo can read as a version.");
            return new UpdateCheckResult(UpdateOutcome.Failed);
        }

        if (latest <= current)
        {
            _log.Info($"Update check: {ReleaseVersion.Format(current)} is the newest.");
            return new UpdateCheckResult(UpdateOutcome.UpToDate);
        }

        var page = _source.ReleasesPage;
        if (root.TryGetProperty("html_url", out var url)
            && url.ValueKind == JsonValueKind.String
            && Uri.TryCreate(url.GetString(), UriKind.Absolute, out var link)
            && _source.IsSafeToOpen(link))
        {
            page = link;
        }

        _log.Info($"Update check: {ReleaseVersion.Format(latest)} is available.");
        return new UpdateCheckResult(UpdateOutcome.Available, ReleaseVersion.Format(latest), page.AbsoluteUri);
    }

    private static bool Flag(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;

    /// <summary>The body, read up to <see cref="MaxAnswerBytes"/>; a longer one is not a release.</summary>
    private static async Task<byte[]> ReadLimitedAsync(HttpResponseMessage response, CancellationToken ct)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        int read;
        while ((read = await stream.ReadAsync(chunk, ct)) > 0)
        {
            buffer.Write(chunk, 0, read);
            if (buffer.Length > MaxAnswerBytes)
            {
                throw new InvalidDataException("The answer is too long to be a release.");
            }
        }

        return buffer.ToArray();
    }
}
