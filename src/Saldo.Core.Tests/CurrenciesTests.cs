using Saldo.Core.Formatting;

namespace Saldo.Core.Tests;

public class CurrenciesTests
{
    [Theory]
    [InlineData("euro", "EUR")]
    [InlineData("Euro", "EUR")]
    [InlineData("rupia", "IDR")]
    [InlineData("rupiah", "IDR")]
    [InlineData("indonesia", "IDR")]
    [InlineData("IDR", "IDR")]
    [InlineData("zloty", "PLN")]
    [InlineData("pond", "GBP")]
    public void Search_FindsByNameCodeCountryAndOtherSpellings(string text, string code)
    {
        Assert.Contains(Currencies.Search(text), c => c.Code == code);
    }

    [Theory]
    [InlineData("rupia", "IDR")]
    [InlineData("euro", "EUR")]
    [InlineData("dollar", "USD")]
    [InlineData("INR", "INR")]
    public void Search_PutsTheBestMatchFirst(string text, string code)
    {
        Assert.Equal(code, Currencies.Search(text)[0].Code);
    }

    [Fact]
    public void Search_NeedsEveryWord_AndEmptyTextReturnsAll()
    {
        Assert.Equal(["IDR"], Currencies.Search("rupia indonesia").Select(c => c.Code));
        Assert.Equal(Currencies.All.Count, Currencies.Search("  ").Count);
        Assert.Empty(Currencies.Search("no such money"));
    }

    [Fact]
    public void FindBySymbol_PrefersTheMoreUsedCurrency()
    {
        Assert.Equal("USD", Currencies.FindBySymbol("$")!.Code);
        Assert.Equal("EUR", Currencies.FindBySymbol("€")!.Code);
        Assert.Null(Currencies.FindBySymbol("XYZ"));
    }

    [Fact]
    public void Codes_AreUnique()
    {
        Assert.Equal(Currencies.All.Count, Currencies.All.Select(c => c.Code).Distinct().Count());
    }
}
