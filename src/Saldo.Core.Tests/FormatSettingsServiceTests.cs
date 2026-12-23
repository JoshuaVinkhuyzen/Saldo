using System.Globalization;
using Saldo.Core.Formatting;
using Saldo.Core.Services;
using Saldo.Core.Tests.TestSupport;

namespace Saldo.Core.Tests;

public class FormatSettingsServiceTests : IDisposable
{
    private readonly SqliteTestDatabase _db = new();
    private readonly SettingsService _settings;
    private readonly FormatSettingsService _sut;

    public FormatSettingsServiceTests()
    {
        _settings = _db.Settings;
        _sut = new FormatSettingsService(_settings);
    }

    public void Dispose()
    {
        _db.Dispose();
        GC.SuppressFinalize(this);
    }

    [Fact]
    public async Task LoadAsync_WithNothingStored_ReturnsDefaults()
    {
        Assert.Equal(FormatSettings.Default, await _sut.LoadAsync());

        // ...and says so, so a new database can start from the device's region instead.
        Assert.Null(await _sut.LoadStoredAsync());
    }

    [Theory]
    [InlineData("nl-NL", "€", "EUR", ",", ".", "dd-MM-yyyy", true, true)]
    [InlineData("en-US", "$", "USD", ".", ",", "M/d/yyyy", true, false)]
    [InlineData("en-GB", "£", "GBP", ".", ",", "dd/MM/yyyy", true, false)]
    [InlineData("de-DE", "€", "EUR", ",", ".", "dd.MM.yyyy", false, true)]
    [InlineData("sv-SE", "kr", "SEK", ",", " ", "yyyy-MM-dd", false, true)]
    [InlineData("ja-JP", "¥", "JPY", ".", ",", "yyyy/MM/dd", true, false)]
    public void FromCulture_StartsFromTheRegion(
        string tag, string symbol, string code, string dec, string group, string date, bool symbolFirst, bool space)
    {
        var settings = FormatSettings.FromCulture(CultureInfo.GetCultureInfo(tag));

        Assert.Equal(
            (symbol, code, dec, group, date, symbolFirst, space),
            (settings.CurrencySymbol, settings.CurrencyCode, settings.DecimalSeparator, settings.GroupSeparator,
                settings.DateFormat, settings.SymbolBeforeAmount, settings.SpaceBetweenSymbolAndAmount));

        // Whatever a region gives must be something the app accepts.
        Assert.Null(FormatSettingsService.Validate(settings));
    }

    [Fact]
    public void FromCulture_WithoutARegion_KeepsTheDefaults()
    {
        Assert.Equal(FormatSettings.Default, FormatSettings.FromCulture(CultureInfo.InvariantCulture));
        Assert.Equal(FormatSettings.Default, FormatSettings.FromCulture(CultureInfo.GetCultureInfo("en")));
    }

    [Fact]
    public void EveryInstalledRegion_GivesUsableSettings()
    {
        foreach (var culture in CultureInfo.GetCultures(CultureTypes.SpecificCultures))
        {
            Assert.Null(FormatSettingsService.Validate(FormatSettings.FromCulture(culture)));
        }
    }

    [Theory]
    [InlineData("d-M-yyyy", "dd-MM-yyyy")]
    [InlineData("dd/MM/yyyy", "dd/MM/yyyy")]
    [InlineData("d/M/yy", "dd/MM/yyyy")]
    [InlineData("M/d/yyyy", "M/d/yyyy")]
    [InlineData("yyyy. MM. dd.", "yyyy-MM-dd")]
    [InlineData("", "yyyy-MM-dd")]
    public void Nearest_PicksTheSupportedFormatWithTheSameOrder(string regionPattern, string expected)
    {
        Assert.Equal(expected, DateFormats.Nearest(regionPattern));
    }

    [Fact]
    public async Task SaveAsync_ThenLoadAsync_RoundTripsEveryPart()
    {
        var custom = new FormatSettings
        {
            CurrencySymbol = "$",
            SymbolBeforeAmount = false,
            SpaceBetweenSymbolAndAmount = false,
            DecimalSeparator = ".",
            GroupSeparator = ",",
            DateFormat = "M/d/yyyy",
        };

        await _sut.SaveAsync(custom);

        Assert.Equal(custom, await _sut.LoadAsync());
    }

    [Fact]
    public async Task SaveAsync_EmptyGroupSeparator_IsKeptAsNoGrouping()
    {
        await _sut.SaveAsync(FormatSettings.Default with { GroupSeparator = string.Empty });

        Assert.Equal(string.Empty, (await _sut.LoadAsync()).GroupSeparator);
    }

    [Fact]
    public async Task SaveAsync_StoresOneKeyPerPart()
    {
        await _sut.SaveAsync(FormatSettings.Default with { CurrencySymbol = "£" });

        Assert.Equal("£", await _settings.GetAsync(SettingKeys.CurrencySymbol));
        Assert.Equal("yyyy-MM-dd", await _settings.GetAsync(SettingKeys.DateFormat));
    }

    [Theory]
    [InlineData("", ",", ".", "yyyy-MM-dd")]          // no symbol
    [InlineData("€", ",", ",", "yyyy-MM-dd")]         // group equals decimal
    [InlineData("€", ";", ".", "yyyy-MM-dd")]         // odd decimal separator
    [InlineData("€", ",", "..", "yyyy-MM-dd")]        // two-character group
    [InlineData("€", ",", ".", "yyyy-dd-MM")]         // unsupported date pattern
    [InlineData("€1", ",", ".", "yyyy-MM-dd")]        // digit in symbol
    public async Task SaveAsync_InvalidSettings_ThrowsAndStoresNothing(string symbol, string dec, string group, string date)
    {
        var bad = new FormatSettings
        {
            CurrencySymbol = symbol,
            DecimalSeparator = dec,
            GroupSeparator = group,
            DateFormat = date,
        };

        await Assert.ThrowsAsync<UserErrorException>(() => _sut.SaveAsync(bad));
        Assert.Null(await _settings.GetAsync(SettingKeys.CurrencySymbol));
    }

    [Fact]
    public async Task SetManyAsync_StoresEverythingTogether_AndReadsItBackByPrefix()
    {
        await _settings.SetManyAsync(new Dictionary<string, string>
        {
            ["Investments.ExpectedRate"] = "6.5",
            ["Investments.ProjectionYears"] = "12",
            ["Other.Thing"] = "x",
        });
        await _settings.SetManyAsync(new Dictionary<string, string> { ["Investments.ProjectionYears"] = "20" });

        var stored = await _settings.GetAllAsync("Investments.");

        Assert.Equal(2, stored.Count);
        Assert.Equal("20", stored["Investments.ProjectionYears"]);
        Assert.Equal(6.5m, await _settings.GetAsync("Investments.ExpectedRate", 0m));
    }

    [Fact]
    public async Task LoadAsync_WithCorruptStoredValues_FallsBackToDefaults()
    {
        await _settings.SetAsync(SettingKeys.DecimalSeparator, ".");
        await _settings.SetAsync(SettingKeys.GroupSeparator, ".");

        Assert.Equal(FormatSettings.Default, await _sut.LoadAsync());
    }
}
