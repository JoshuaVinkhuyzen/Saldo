using System.IO.Compression;
using System.Net;
using Saldo.Core.Rates;
using Saldo.Core.Tests.TestSupport;

namespace Saldo.Core.Tests;

/// <summary>
/// The European Central Bank's rates against a fake handler and a small table in the bank's own
/// shape: which day's rate is used, what happens offline, and that asking gives nothing away.
/// </summary>
public sealed class ExchangeRatesTests : IDisposable
{
    // Newest first with a comma at each line's end, as the bank writes it. 13 and 14 June 2026 are a weekend.
    private const string Table = """
        Date,USD,JPY,GBP,RUB,IDR,
        2026-06-15,1.1000,180.00,0.8600,N/A,19000.00,
        2026-06-12,1.2500,175.00,0.8000,N/A,20000.00,
        2026-06-11,1.2000,174.00,0.8100,N/A,19900.00,
        2022-03-01,1.1162,128.25,0.83563,117.2010,16018.00,
        """;

    private static readonly DateOnly Today = new(2026, 6, 15);

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "SaldoRates_" + Guid.NewGuid());
    private readonly FakeDateTimeProvider _clock = new(Today);
    private readonly UpdateLog _log = new();

    private string Kept => Path.Combine(_folder, "eurofxref-hist.zip");

    private IExchangeRates Rates(FakeHttpHandler handler, TimeSpan? timeout = null) =>
        new EcbExchangeRates(new HttpClient(handler), EcbExchangeRates.DefaultAddress, _folder, _clock, _log, timeout);

    private static byte[] Zip(string csv)
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        using (var writer = new StreamWriter(zip.CreateEntry("eurofxref-hist.csv").Open()))
        {
            writer.Write(csv);
        }

        return buffer.ToArray();
    }

    private static FakeHttpHandler Serving(string csv = Table) =>
        new((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Zip(csv)) }));

    private void Keep(string csv, TimeSpan age)
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllBytes(Kept, Zip(csv));
        File.SetLastWriteTimeUtc(Kept, DateTime.UtcNow - age);
    }

    [Theory]
    [InlineData("USD", "EUR", 0.8)]
    [InlineData("EUR", "USD", 1.25)]
    [InlineData("GBP", "USD", 1.5625)]
    [InlineData("EUR", "EUR", 1)]
    public async Task ARate_IsWorkedOutThroughTheEuro(string from, string to, double expected)
    {
        var result = await Rates(Serving()).GetAsync(from, to, new DateOnly(2026, 6, 12));

        Assert.Equal(new RateResult(RateOutcome.Found, (decimal)expected, new DateOnly(2026, 6, 12)), result);
    }

    [Fact]
    public async Task AWeekend_TakesTheFridayBefore()
    {
        var result = await Rates(Serving()).GetAsync("USD", "EUR", new DateOnly(2026, 6, 14));

        Assert.Equal(new DateOnly(2026, 6, 12), result.Date);
        Assert.False(result.IsOld);
    }

    [Fact]
    public async Task ADayToCome_TakesTheNewest()
    {
        var result = await Rates(Serving()).GetAsync("USD", "EUR", Today.AddYears(1));

        Assert.Equal(Today, result.Date);
    }

    [Theory]
    [InlineData("RUB", 2026)]
    [InlineData("SRD", 2026)]
    [InlineData("USD", 1998)]
    public async Task NoRateForThatDay_IsSaid_NotGuessedFromYearsBefore(string code, int year)
    {
        var result = await Rates(Serving()).GetAsync(code, "EUR", new DateOnly(year, 6, 15));

        Assert.Equal(RateOutcome.NotPublished, result.Outcome);
    }

    [Fact]
    public async Task TheRequest_SaysNothingAboutTheLedger()
    {
        var handler = Serving();

        await Rates(handler).GetAsync("GBP", "EUR", new DateOnly(2026, 6, 11));

        var request = Assert.Single(handler.Requests);
        Assert.Equal(EcbExchangeRates.DefaultAddress, request.RequestUri);
        Assert.Equal("Saldo", request.Headers.UserAgent.ToString());
        Assert.Null(request.Content);
    }

    [Fact]
    public async Task APastDay_NeedsNoConnectionOnceTheTableIsHere()
    {
        Keep(Table, TimeSpan.FromDays(30));
        var handler = FakeHttpHandler.Offline();

        var result = await Rates(handler).GetAsync("USD", "EUR", new DateOnly(2026, 6, 12));

        Assert.Equal(0.8m, result.Rate);
        Assert.False(result.IsOld);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task ATableFetchedJustNow_IsNotFetchedAgain_AndAnOlderOneIs()
    {
        _clock.Today = Today.AddDays(1);
        Keep(Table, TimeSpan.FromMinutes(10));
        var handler = Serving();

        await Rates(handler).GetAsync("USD", "EUR", _clock.Today);
        Assert.Empty(handler.Requests);

        Keep(Table, TimeSpan.FromHours(4));
        await Rates(handler).GetAsync("USD", "EUR", _clock.Today);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task OfflineForWeeks_TheNewestKeptIsUsed_AndSaidToBeOld()
    {
        _clock.Today = Today.AddDays(40);
        Keep(Table, TimeSpan.FromDays(40));

        var result = await Rates(FakeHttpHandler.Offline()).GetAsync("USD", "EUR", _clock.Today);

        Assert.Equal(RateOutcome.Found, result.Outcome);
        Assert.Equal(Today, result.Date);
        Assert.True(result.IsOld);
    }

    [Fact]
    public async Task OfflineWithNothingKept_SaysSo()
    {
        var result = await Rates(FakeHttpHandler.Offline()).GetAsync("USD", "EUR", Today);

        Assert.Equal(RateOutcome.NoConnection, result.Outcome);
    }

    [Fact]
    public async Task NoAnswerInTime_IsNoConnection()
    {
        var result = await Rates(FakeHttpHandler.Hanging(), TimeSpan.FromMilliseconds(50)).GetAsync("USD", "EUR", Today);

        Assert.Equal(RateOutcome.NoConnection, result.Outcome);
    }

    [Fact]
    public async Task AnAnswerThatIsNotTheTable_LeavesTheKeptOneAlone()
    {
        _clock.Today = Today.AddDays(2);
        Keep(Table, TimeSpan.FromDays(1));

        var page = await Rates(FakeHttpHandler.Replying("<html>Sign in to the hotel's wifi</html>")).GetAsync("USD", "EUR", _clock.Today);
        var otherZip = await Rates(Serving("a,b\n1,2")).GetAsync("USD", "EUR", _clock.Today);

        Assert.All([page, otherZip], r => Assert.Equal((RateOutcome.Found, Today), (r.Outcome, r.Date)));
        Assert.Equal([Kept], Directory.GetFiles(_folder));
    }

    [Fact]
    public async Task ADamagedKeptTable_IsFetchedAgain()
    {
        Directory.CreateDirectory(_folder);
        await File.WriteAllTextAsync(Kept, "half a download");

        var result = await Rates(Serving()).GetAsync("USD", "EUR", new DateOnly(2026, 6, 12));

        Assert.Equal(0.8m, result.Rate);
    }

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }
}
