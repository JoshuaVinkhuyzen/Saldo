using System.Text.Json;
using Saldo.Core.Diagnostics;

namespace Saldo.Core.Feedback;

/// <summary>
/// Sends bug reports from inside Saldo, and keeps the ones that can't go yet (Joshua, 2026-12-07:
/// Saldo works offline, so a report written offline waits on the device and goes by itself later).
/// <list type="bullet">
/// <item>Offline, or the relay busy: the report is written to the <c>Reports</c> folder in the data
/// folder, one JSON file each, and <see cref="SendPendingAsync"/> sends it at the next start or
/// when Saldo comes back to the front.</item>
/// <item>The folder is apart from the ledger: not in the database, never exported, synced or backed
/// up, and nothing in it is read by anything but this class.</item>
/// <item>A report still not sent after <see cref="KeepFor"/> is dropped, with a line in the log.</item>
/// </list>
/// </summary>
public sealed class BugReporting
{
    public static readonly TimeSpan KeepFor = TimeSpan.FromDays(30);

    /// <summary>The folder's name inside the data folder.</summary>
    public const string FolderName = "Reports";

    private readonly IBugReportSender _sender;
    private readonly string _folder;
    private readonly ILog _log;
    private readonly Func<DateTime> _utcNow;
    private readonly SemaphoreSlim _sending = new(1, 1);

    public BugReporting(IBugReportSender sender, string folder, ILog log, Func<DateTime>? utcNow = null)
    {
        _sender = sender;
        _folder = folder;
        _log = log;
        _utcNow = utcNow ?? (() => DateTime.UtcNow);
    }

    /// <summary>How many reports wait to be sent.</summary>
    public int PendingCount => Pending().Count;

    /// <summary>
    /// Sends the report now, or keeps it for later when there is no connection (or the relay is
    /// busy): then the outcome is <see cref="SendOutcome.Queued"/>. A refusal is not kept: the
    /// dialog offers GitHub's page instead.
    /// </summary>
    public async Task<SendResult> SendAsync(BugReport report, string version, CancellationToken ct = default)
    {
        await Background.Hop();
        var outgoing = OutgoingReport.From(report);
        var result = await _sender.SendAsync(outgoing, version, ct);
        if (result.Outcome is SendOutcome.NoConnection or SendOutcome.Busy)
        {
            Keep(outgoing);
            return new SendResult(SendOutcome.Queued);
        }

        if (result.Outcome == SendOutcome.Sent)
        {
            // A connection now: whatever waited can go too.
            _ = SendPendingAsync(version, ct);
        }

        return result;
    }

    /// <summary>
    /// Sends what waits, oldest first, and stops at the first that can't go. Never throws: it runs
    /// at start-up and must never get in the way. Returns how many went.
    /// </summary>
    public async Task<int> SendPendingAsync(string version, CancellationToken ct = default)
    {
        await Background.Hop();
        if (!await _sending.WaitAsync(0, ct))
        {
            return 0; // already at it
        }

        var sent = 0;
        try
        {
            foreach (var file in Pending())
            {
                if (_utcNow() - SavedAt(file) > KeepFor)
                {
                    File.Delete(file);
                    _log.Info($"Bug report: dropped one not sent within {KeepFor.Days} days.");
                    continue;
                }

                OutgoingReport? report;
                try
                {
                    report = JsonSerializer.Deserialize<OutgoingReport>(await File.ReadAllBytesAsync(file, ct));
                }
                catch (JsonException)
                {
                    report = null;
                }

                if (report is null || string.IsNullOrWhiteSpace(report.Title))
                {
                    File.Delete(file);
                    _log.Error("Bug report: a kept report could not be read, and was dropped.");
                    continue;
                }

                var result = await _sender.SendAsync(report, version, ct);
                if (result.Outcome != SendOutcome.Sent)
                {
                    break; // offline, busy or refused: try again another time
                }

                File.Delete(file);
                sent++;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Error("Bug report: the kept reports could not be sent.", ex);
        }
        finally
        {
            _sending.Release();
        }

        return sent;
    }

    private void Keep(OutgoingReport report)
    {
        Directory.CreateDirectory(_folder);
        var name = $"report_{_utcNow():yyyyMMdd'T'HHmmss}_{Guid.NewGuid():N}.json";
        var path = Path.Combine(_folder, name);

        // Written whole, then moved into place, so a half-written file is never sent.
        File.WriteAllBytes(path + ".tmp", JsonSerializer.SerializeToUtf8Bytes(report));
        File.Move(path + ".tmp", path);
        _log.Info("Bug report: no connection; kept to send later.");
    }

    // The time is in the name, so a copied or touched file keeps its age.
    private static DateTime SavedAt(string file)
    {
        var parts = Path.GetFileNameWithoutExtension(file).Split('_');
        return parts.Length == 3 && DateTime.TryParseExact(parts[1], "yyyyMMdd'T'HHmmss", System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var saved)
            ? saved
            : File.GetLastWriteTimeUtc(file);
    }

    private List<string> Pending() =>
        Directory.Exists(_folder)
            ? Directory.GetFiles(_folder, "report_*.json").Order(StringComparer.Ordinal).ToList()
            : [];
}
