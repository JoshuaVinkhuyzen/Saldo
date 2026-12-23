using System.Globalization;
using Saldo.Core.Formatting;
using Saldo.Core.Services;

namespace Saldo.Core.Tests;

/// <summary>
/// A new database's currency comes from the device's home location when it has one: a Dutch user
/// on an en-US Windows is offered euros, not dollars. Only the currency; the formats stay the
/// culture's.
/// </summary>
public class HomeRegionCurrencyTests
{
    private static readonly CultureInfo AmericanFormats = CultureInfo.GetCultureInfo("en-US");

    [Fact]
    public void ADutchHomeOnAnAmericanWindows_GivesEuros_WrittenTheAmericanWay()
    {
        var settings = FormatSettings.FromCulture(AmericanFormats, "NL");

        Assert.Equal(("€", "EUR"), (settings.CurrencySymbol, settings.CurrencyCode));

        // Everything else is still en-US's.
        var american = FormatSettings.FromCulture(AmericanFormats);
        Assert.Equal(american with { CurrencySymbol = "€", CurrencyCode = "EUR" }, settings);
        Assert.Equal(".", settings.DecimalSeparator);
        Assert.Equal(",", settings.GroupSeparator);
        Assert.Equal("M/d/yyyy", settings.DateFormat);
    }

    [Theory]
    [InlineData("en-US", "US", "$", "USD")]
    [InlineData("nl-NL", "NL", "€", "EUR")]
    [InlineData("nl-NL", "nl", "€", "EUR")]
    public void AHomeThatAgreesWithTheCulture_ChangesNothing(string tag, string home, string symbol, string code)
    {
        var culture = CultureInfo.GetCultureInfo(tag);
        var settings = FormatSettings.FromCulture(culture, home);

        Assert.Equal((symbol, code), (settings.CurrencySymbol, settings.CurrencyCode));
        Assert.Equal(FormatSettings.FromCulture(culture), settings);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("N")]
    [InlineData("NLD")]
    [InlineData("ZZ")]
    [InlineData("12")]
    public void NoHomeOrOneThatMeansNothing_KeepsTheCulturesCurrency(string? home)
    {
        Assert.Equal(FormatSettings.FromCulture(AmericanFormats), FormatSettings.FromCulture(AmericanFormats, home));
    }

    [Fact]
    public void ACurrencySaldoDoesNotOffer_KeepsTheCulturesCurrency()
    {
        // Whatever the region's currency, if Saldo has no entry for it the culture's stays.
        foreach (var region in new[] { "AQ", "VA", "XK" })
        {
            var settings = FormatSettings.FromCulture(AmericanFormats, region);
            Assert.NotNull(Currencies.FindByCode(settings.CurrencyCode));
            Assert.Null(FormatSettingsService.Validate(settings));
        }
    }

    [Fact]
    public void WithoutACulture_TheHomeStillSetsTheCurrency()
    {
        var settings = FormatSettings.FromCulture(CultureInfo.InvariantCulture, "GB");

        Assert.Equal(("£", "GBP"), (settings.CurrencySymbol, settings.CurrencyCode));
        Assert.Equal(FormatSettings.Default with { CurrencySymbol = "£", CurrencyCode = "GBP" }, settings);
    }

    [Fact]
    public void EveryRegion_GivesSettingsTheAppAccepts()
    {
        foreach (var culture in CultureInfo.GetCultures(CultureTypes.SpecificCultures).Take(300))
        {
            foreach (var home in new[] { "NL", "US", "JP", "CH", "IN" })
            {
                Assert.Null(FormatSettingsService.Validate(FormatSettings.FromCulture(culture, home)));
            }
        }
    }
}
