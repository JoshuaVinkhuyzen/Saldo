using System.Net.Http.Headers;
using Saldo.Core.Diagnostics;
using Saldo.Core.Services;

namespace Saldo.Core.Rates;

/// <summary>
/// The European Central Bank's reference rates: official, free to reuse when the source is named,
/// and without a key. Saldo downloads <b>the whole public table</b>, the same file everyone gets, and
/// looks the rate up here. So the request says nothing about the ledger: not the currency, the day or
/// the amount. The file is kept in the data folder's <c>Rates</c>, so past days work offline; it is
/// no part of the database, a backup, an export or sync.
/// </summary>
public sealed class EcbExchangeRates : IExchangeRates
{
    public const string FolderName = "Rates";

    /// <summary>Every day since 1999, about 600 KB zipped.</summary>
    public static readonly Uri DefaultAddress = new("https://www.ecb.europa.eu/stats/eurofxref/eurofxref-hist.zip");

    /// <summary>Points the download somewhere else, a stand-in on this computer for instance.</summary>
    public const string OverrideVariable = "SALDO_RATES_URL";

    /// <summary>The bank publishes once a working day, so a table fetched this recently is not fetched again.</summary>
    public static readonly TimeSpan RefreshAfter = TimeSpan.FromHours(3);

    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(20);

    private const int MaxDownloadBytes = 8 * 1024 * 1024;

    private readonly HttpClient _http;
    private readonly Uri _address;
    private readonly string _file;
    private readonly IDateTimeProvider _clock;
    private readonly ILog _log;
    private readonly TimeSpan _timeout;

    // One at a time: a second question while the table is coming in waits for it.
    private readonly SemaphoreSlim _gate = new(1, 1);

    public EcbExchangeRates(HttpClient http, Uri address, string folder, IDateTimeProvider clock, ILog log, TimeSpan? timeout = null)
    {
        _http = http;
        _address = address;
        _file = Path.Combine(folder, "eurofxref-hist.zip");
        _clock = clock;
        _log = log;
        _timeout = timeout ?? DefaultTimeout;
    }

    public static Uri AddressFromEnvironment() =>
        Uri.TryCreate(Environment.GetEnvironmentVariable(OverrideVariable), UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https"
            ? uri
            : DefaultAddress;

    public async Task<IReadOnlyDictionary<RateQuestion, RateResult>> GetManyAsync(string to, IReadOnlyCollection<RateQuestion> questions, CancellationToken ct = default)
    {
        await Background.Hop();
        var codes = questions.Select(q => q.From).Append(to).ToList();

        // A day still to come has no rate yet: the newest there is stands in for it.
        DateOnly Wanted(RateQuestion q) => q.Date > _clock.Today ? _clock.Today : q.Date;
        var last = questions.Count == 0 ? _clock.Today : questions.Max(Wanted);

        await _gate.WaitAsync(ct);
        try
        {
            var table = LoadKept(codes);
            var fetched = true;
            if (table is null || (last > table.Newest && !IsFresh()))
            {
                fetched = await DownloadAsync(ct);
                table = LoadKept(codes);
            }

            if (table is null)
            {
                return All(RateOutcome.NoConnection);
            }

            return questions.Distinct().ToDictionary(q => q, q =>
            {
                // Offline with an older table: its last day is the best there is, and is said to be old.
                var wanted = Wanted(q);
                var isOld = !fetched && wanted > table.Newest;
                return table.Find(q.From, to, isOld ? table.Newest : wanted) is { } rate
                    ? new RateResult(RateOutcome.Found, rate.Rate, rate.Date, isOld)
                    : new RateResult(RateOutcome.NotPublished);
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Error("Exchange rates: the table could not be read.", ex);
            return All(RateOutcome.NoConnection);
        }
        finally
        {
            _gate.Release();
        }

        Dictionary<RateQuestion, RateResult> All(RateOutcome outcome) => questions.Distinct().ToDictionary(q => q, _ => new RateResult(outcome));
    }

    private bool IsFresh() => DateTime.UtcNow - File.GetLastWriteTimeUtc(_file) is var age && age >= TimeSpan.Zero && age < RefreshAfter;

    /// <summary>The table kept here; null when there is none, or it is damaged.</summary>
    private RateTable? LoadKept(IEnumerable<string> codes)
    {
        if (!File.Exists(_file))
        {
            return null;
        }

        try
        {
            return RateTable.Load(_file, codes);
        }
        catch (InvalidDataException ex)
        {
            _log.Error("Exchange rates: the kept table is damaged and will be fetched again.", ex);
            return null;
        }
    }

    /// <summary>Fetches the table and puts it in place of the kept one, only once it has been read through. False when that failed.</summary>
    private async Task<bool> DownloadAsync(CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(_timeout);
        var incoming = _file + ".new";
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, _address);
            request.Headers.UserAgent.Add(new ProductInfoHeaderValue("Saldo", null));
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, limit.Token);
            if (!response.IsSuccessStatusCode)
            {
                _log.Info($"Exchange rates: the answer was {(int)response.StatusCode}.");
                return false;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            await using (var stream = await response.Content.ReadAsStreamAsync(limit.Token))
            await using (var file = File.Create(incoming))
            {
                var chunk = new byte[16 * 1024];
                int read;
                while ((read = await stream.ReadAsync(chunk, limit.Token)) > 0)
                {
                    await file.WriteAsync(chunk.AsMemory(0, read), limit.Token);
                    if (file.Length > MaxDownloadBytes)
                    {
                        throw new InvalidDataException("The answer is too long to be the table of rates.");
                    }
                }
            }

            var newest = RateTable.Load(incoming, []).Newest;
            File.Move(incoming, _file, overwrite: true);
            _log.Info($"Exchange rates: fetched, up to {newest:yyyy-MM-dd}.");
            return true;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            _log.Info("Exchange rates: no answer in time.");
            return false;
        }
        catch (HttpRequestException ex)
        {
            _log.Info($"Exchange rates: no connection ({ex.GetType().Name}).");
            return false;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            _log.Error("Exchange rates: the answer could not be used.", ex);
            return false;
        }
        finally
        {
            RemoveQuietly(incoming);
        }
    }

    private static void RemoveQuietly(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Left behind, it is overwritten by the next download.
        }
    }
}
