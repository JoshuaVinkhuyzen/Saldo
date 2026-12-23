using Saldo.Core.Enums;
using Saldo.Core.Formatting;
using Saldo.Core.Services;
using Saldo.Presentation.Localization;
using Saldo.Presentation.Messages;
using Saldo.Presentation.Services;
using Saldo.Presentation.Tests.TestSupport;
using Saldo.Presentation.ViewModels;

namespace Saldo.Presentation.Tests;

/// <summary>
/// The first-time setup: six steps, the language and look applied as they are picked, and
/// everything saved together when it is finished or skipped.
/// </summary>
public sealed class WelcomeViewModelTests : ViewModelTest, IDisposable
{
    void IDisposable.Dispose()
    {
        Loc.SetLanguage("en");
        Dispose();
    }

    private Guides Guides { get; set; } = null!;

    private StartupState Startup { get; } = new() { IsFirstRun = true };

    private async Task<WelcomeViewModel> SetupAsync()
    {
        Loc.SetLanguage("en");
        Guides = new Guides(Db.Settings);
        await Guides.LoadAsync();

        // It looks at the categories by itself, a moment after it opens: a test that needs the
        // answer waits for it.
        return new WelcomeViewModel(Db.Settings, new FormatSettingsService(Db.Settings), Format, Db.Categories, Db.StartingBalance, Theme, Clock, Guides, Startup);
    }

    private static Func<bool?> WatchClosing(WelcomeViewModel setup)
    {
        bool? closedWith = null;
        setup.RequestClose += (_, done) => closedWith = done;
        return () => closedWith;
    }

    [Fact]
    public async Task TheSteps_RunFromOneToSix_AndStopAtEitherEnd()
    {
        var setup = await SetupAsync();

        Assert.True(setup.IsFirstStep);
        Assert.Equal("Step 1 of 6", setup.StepText);
        setup.BackCommand.Execute(null);
        Assert.Equal(0, setup.Step);

        for (var i = 0; i < 10; i++)
        {
            setup.NextCommand.Execute(null);
        }

        Assert.Equal(5, setup.Step);
        Assert.True(setup.IsLastStep);
        Assert.Equal("Step 6 of 6", setup.StepText);
    }

    [Fact]
    public async Task ATheme_AppliesAsItIsPicked()
    {
        var setup = await SetupAsync();

        setup.SelectedTheme = WelcomeViewModel.Themes.Single(t => t.Theme == AppTheme.Dark);

        Assert.Equal([AppTheme.Dark], Theme.Applied);
    }

    [Fact]
    public async Task ALanguage_AppliesAsItIsPicked()
    {
        var setup = await SetupAsync();

        setup.SelectedLanguage = Loc.Languages.Single(l => l.Tag == "nl");
        Assert.Equal("nl", Loc.Current.Tag);
        Assert.Equal(Loc.F("Step {0} of {1}", 1, 6), setup.StepText);
        Assert.Contains(Loc.T("Groceries"), setup.StarterNames, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheCurrency_IsPreviewedAsItIsTyped()
    {
        var setup = await SetupAsync();

        setup.CurrencySymbol = "$";

        Assert.Equal(new ValueFormatter(FormatSettings.Default with { CurrencySymbol = "$" }).FormatMoney(1234.56m), setup.MoneyPreview);
        Assert.Equal(Format.FormatDate(Today), setup.DatePreview);
    }

    [Fact]
    public async Task Finish_SavesEveryChoiceTogether_AndCloses()
    {
        var setup = await SetupAsync();
        var closedWith = WatchClosing(setup);
        var heard = new Announcements();
        setup.SelectedTheme = WelcomeViewModel.Themes.Single(t => t.Theme == AppTheme.Midnight);
        setup.CurrencySymbol = "$";
        setup.CurrencyCode = "USD";
        setup.WantsGoogleDrive = true;
        setup.ShowGuides = false;

        await setup.FinishCommand.ExecuteAsync(null);

        Assert.True(closedWith());
        Assert.Equal("Midnight", await Db.Settings.GetAsync(SettingKeys.Theme, string.Empty));
        Assert.Equal("en", await Db.Settings.GetAsync(SettingKeys.Language, string.Empty));
        Assert.True(await Db.Settings.GetAsync(SettingKeys.GoogleDriveWanted, false));
        Assert.False(await Db.Settings.GetAsync(SettingKeys.GuidesEnabled, true));
        Assert.True(await Db.Settings.GetAsync(SettingKeys.SetupCompleted, false));
        Assert.False(Startup.IsFirstRun);

        var stored = await new FormatSettingsService(Db.Settings).LoadStoredAsync();
        Assert.Equal(("$", "USD"), (stored?.CurrencySymbol, stored?.CurrencyCode));
        Assert.Equal("$", Format.Settings.CurrencySymbol);
        Assert.Contains(DataKind.Formats, heard.Heard);
        Assert.Contains(DataKind.Categories, heard.Heard);
    }

    [Fact]
    public async Task OnAFirstRun_TheFormatsFromWindowsAreStored_EvenUnchanged()
    {
        var setup = await SetupAsync();

        await setup.FinishCommand.ExecuteAsync(null);

        Assert.Equal(FormatSettings.Default, await new FormatSettingsService(Db.Settings).LoadStoredAsync());
    }

    [Fact]
    public async Task AnUnusableCurrencySymbol_IsNotStored_AndTheSetupStillCloses()
    {
        var setup = await SetupAsync();
        var closedWith = WatchClosing(setup);
        setup.CurrencySymbol = "12";

        await setup.FinishCommand.ExecuteAsync(null);

        Assert.True(closedWith());
        Assert.Null(await new FormatSettingsService(Db.Settings).LoadStoredAsync());
        Assert.Equal(FormatSettings.Default.CurrencySymbol, Format.Settings.CurrencySymbol);
    }

    [Fact]
    public async Task ANewLedger_IsOfferedTheStarterCategories_AndGetsThem()
    {
        var setup = await SetupAsync();
        await Until.TrueAsync(setup, () => setup.CanAddStarterCategories, "the starter set offered");

        await setup.FinishCommand.ExecuteAsync(null);

        var names = (await Db.Categories.GetCategoryTreeAsync()).Select(c => c.Category.Name).ToList();
        Assert.Contains("Groceries", names);
        Assert.Contains("Salary", names);
        var home = (await Db.Categories.GetCategoryTreeAsync()).Single(c => c.Category.Name == "Home");
        Assert.Equal(["Energy and water", "Internet and phone", "Rent or mortgage"], home.Subcategories.Select(s => s.Subcategory.Name));
    }

    [Fact]
    public async Task TheStarterCategories_CanBeDeclined()
    {
        var setup = await SetupAsync();
        await Until.TrueAsync(setup, () => setup.CanAddStarterCategories, "the starter set offered");
        setup.AddStarterCategories = false;

        await setup.FinishCommand.ExecuteAsync(null);

        Assert.Empty(await Db.Categories.GetCategoryTreeAsync());
    }

    [Fact]
    public async Task EscOrBack_GoesBackAStep_AndNeverLeavesANewLedgersSetup()
    {
        var setup = await SetupAsync();
        setup.NextCommand.Execute(null);
        setup.NextCommand.Execute(null);

        Assert.False(setup.OnDismiss());
        Assert.Equal(1, setup.Step);
        Assert.False(setup.OnDismiss());
        Assert.Equal(0, setup.Step);
        Assert.False(setup.OnDismiss());
    }

    [Fact]
    public async Task EscOrBack_LeavesASetupRunAgain_FromItsFirstStep()
    {
        await Db.Settings.SetAsync(SettingKeys.SetupCompleted, true);
        var setup = await SetupAsync();

        await Until.TrueAsync(setup, setup.OnDismiss, "the setup known to be finished before");

        setup.NextCommand.Execute(null);
        Assert.False(setup.OnDismiss());
        Assert.Equal(0, setup.Step);
    }

    [Fact]
    public async Task ALedgerWithCategoriesOfItsOwn_IsNotOfferedTheStarterSet()
    {
        await CategoryAsync("Mine");

        var setup = await SetupAsync();
        await setup.FinishCommand.ExecuteAsync(null);

        Assert.False(setup.CanAddStarterCategories);
        Assert.Equal(["Mine"], (await Db.Categories.GetCategoryTreeAsync()).Select(c => c.Category.Name));
    }

    [Fact]
    public async Task ALedgerWithOnlyTheBuiltIns_IsStillOfferedTheStarterSet()
    {
        await Db.Categories.EnsureFixedCategoriesAsync();

        var setup = await SetupAsync();

        await Until.TrueAsync(setup, () => setup.CanAddStarterCategories, "the starter set offered");
    }

    [Fact]
    public async Task RunAgain_TheBuiltInsTakeTheChosenLanguage_IfTheyStillCarryANameSaldoGaveThem()
    {
        var builtIns = await Db.Categories.EnsureFixedCategoriesAsync();
        var pension = builtIns.Single(c => c.PortfolioCategory == PortfolioCategory.Pension);
        await Db.Categories.UpdateCategoryAsync(pension.Id, "My retirement");
        Startup.IsFirstRun = false;
        var setup = await SetupAsync();
        setup.SelectedLanguage = Loc.Languages.Single(l => l.Tag == "nl");

        await setup.FinishCommand.ExecuteAsync(null);

        var names = (await Db.Categories.GetPortfolioCategoriesAsync()).ToDictionary(c => c.PortfolioCategory, c => c.Name);
        Assert.Equal("Beleggen", names[PortfolioCategory.Investment]);
        Assert.Equal("My retirement", names[PortfolioCategory.Pension]);
        Assert.Equal("nl", await Db.Settings.GetAsync(SettingKeys.Language, string.Empty));
    }

    [Fact]
    public async Task ShowingTheGuides_IsOnUnlessTurnedOff()
    {
        var setup = await SetupAsync();

        Assert.True(setup.ShowGuides);
        await setup.FinishCommand.ExecuteAsync(null);

        Assert.True(Guides.Enabled);
        Assert.True(await Db.Settings.GetAsync(SettingKeys.GuidesEnabled, false));
    }

    [Fact]
    public async Task GoogleDrive_IsNoThanksUntilAskedFor()
    {
        var setup = await SetupAsync();

        Assert.True(setup.DeclinesGoogleDrive);
        setup.DeclinesGoogleDrive = false;
        Assert.True(setup.WantsGoogleDrive);
    }
}
