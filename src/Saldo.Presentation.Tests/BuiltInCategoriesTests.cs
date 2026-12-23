using Saldo.Core.Enums;
using Saldo.Core.Services;
using Saldo.Presentation.Localization;
using Saldo.Presentation.Services;
using Saldo.Presentation.Tests.TestSupport;
using Saldo.Presentation.ViewModels;

namespace Saldo.Presentation.Tests;

/// <summary>
/// The built-in Investment and Pension on first use: created once the first-time setup has
/// closed, in the language the user chose there, and never renamed on an existing ledger.
/// </summary>
public sealed class BuiltInCategoriesTests : ViewModelTest, IDisposable
{
    void IDisposable.Dispose()
    {
        Loc.SetLanguage("en");
        Dispose();
    }

    private async Task<(string Investment, string Pension)> BuiltInNamesAsync()
    {
        var portfolios = await Db.Categories.GetPortfolioCategoriesAsync();
        return (
            portfolios.Single(c => c.PortfolioCategory == PortfolioCategory.Investment).Name,
            portfolios.Single(c => c.PortfolioCategory == PortfolioCategory.Pension).Name);
    }

    private WelcomeViewModel Setup() =>
        new(Db.Settings, new FormatSettingsService(Db.Settings), Format, Db.Categories, Db.StartingBalance, Theme, Clock,
            new Guides(Db.Settings), new StartupState { IsFirstRun = true });

    [Theory]
    [InlineData("en", "Investment", "Pension")]
    [InlineData("nl", "Beleggen", "Pensioen")]
    [InlineData("id", "Investasi", "Pensiun")]
    public async Task ANewLedger_GetsThemInTheLanguageInUse(string language, string investment, string pension)
    {
        Loc.SetLanguage(language);

        await BuiltInCategories.EnsureAsync(Db.Categories);

        Assert.Equal((investment, pension), await BuiltInNamesAsync());
    }

    [Fact]
    public async Task TheFirstTimeSetup_CreatesThemInTheLanguageChosenThere()
    {
        // Windows speaks English; the user picks Indonesian, keeps the starter set and finishes.
        Loc.SetLanguage("en");
        var setup = Setup();
        setup.SelectedLanguage = Loc.Languages.Single(l => l.Tag == "id");
        await Until.TrueAsync(setup, () => setup.CanAddStarterCategories, "the setup offers the starter set");
        await setup.FinishCommand.ExecuteAsync(null);

        await BuiltInCategories.EnsureAsync(Db.Categories);

        Assert.Equal(("Investasi", "Pensiun"), await BuiltInNamesAsync());
        var names = (await Db.Categories.GetCategoryTreeAsync(includeArchived: true)).Select(c => c.Category.Name).ToList();
        Assert.DoesNotContain("Investment", names);
        Assert.Contains("Hiburan", names);
    }

    [Fact]
    public async Task ClosingTheSetupWithoutFinishing_StillUsesTheLanguagePickedThere()
    {
        Loc.SetLanguage("en");
        var setup = Setup();
        setup.SelectedLanguage = Loc.Languages.Single(l => l.Tag == "nl");

        // Closed with the window's ×: no Finish, and the app goes on in the language picked.
        await BuiltInCategories.EnsureAsync(Db.Categories);

        Assert.Equal(("Beleggen", "Pensioen"), await BuiltInNamesAsync());
    }

    [Fact]
    public async Task AnExistingLedger_KeepsItsNames_WhateverTheLanguage()
    {
        Loc.SetLanguage("en");
        await BuiltInCategories.EnsureAsync(Db.Categories);

        Loc.SetLanguage("id");
        await BuiltInCategories.EnsureAsync(Db.Categories);

        Assert.Equal(("Investment", "Pension"), await BuiltInNamesAsync());
    }
}
