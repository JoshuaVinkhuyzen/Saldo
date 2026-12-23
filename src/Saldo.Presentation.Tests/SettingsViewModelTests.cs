using Saldo.Core.Diagnostics;
using Saldo.Core.Formatting;
using Saldo.Core.Services;
using Saldo.Presentation.Localization;
using Saldo.Presentation.Messages;
using Saldo.Presentation.Services;
using Saldo.Presentation.Tests.TestSupport;
using Saldo.Presentation.ViewModels;

namespace Saldo.Presentation.Tests;

/// <summary>
/// Settings → General: the amount and date formats as a draft with a live preview that only Save
/// applies, the theme and the language (applied at once), and the backups, through the fakes.
/// </summary>
public sealed class SettingsViewModelTests : ViewModelTest, IDisposable
{
    void IDisposable.Dispose()
    {
        Loc.SetLanguage("en");
        Dispose();
    }

    private StartupState Startup { get; } = new();

    private async Task<SettingsViewModel> PageAsync()
    {
        var page = new SettingsViewModel(
            new FormatSettingsService(Db.Settings), Format, Db.Settings, Db.Backups, Dialogs, Platform, Theme,
            Db.Paths, Startup, NullLog.Instance, Clock, new CategoryManagementViewModel(Db.Categories));
        await page.ActivateAsync();
        return page;
    }

    // ---- amounts and dates ---------------------------------------------------------------------

    [Fact]
    public async Task TheDraft_StartsAsTheFormatsInUse_WithAPreview_AndNothingToSave()
    {
        var page = await PageAsync();

        Assert.Equal(FormatSettings.Default.CurrencySymbol, page.CurrencySymbol);
        Assert.Equal(",", page.DecimalSeparator);
        Assert.Equal(".", page.GroupSeparator);
        Assert.Equal(Format.FormatMoney(1234567.89m), page.MoneyPreview);
        Assert.Equal(Format.FormatMoney(-42.50m), page.NegativePreview);
        Assert.Equal(Format.FormatDate(Today), page.DatePreview);
        Assert.Null(page.ValidationMessage);
        Assert.False(page.CanSave);
        Assert.False(page.SaveCommand.CanExecute(null));
    }

    [Fact]
    public async Task ChangingTheDraft_ShowsAtOnceInThePreview_ButNowhereElse()
    {
        var page = await PageAsync();
        var heard = new Announcements();
        var before = Format.FormatMoney(1234567.89m);

        page.DecimalSeparator = ".";
        page.GroupSeparator = ",";
        page.SymbolBeforeAmount = false;
        page.DateFormat = "dd-MM-yyyy";

        Assert.Equal("1,234,567.89 €", page.MoneyPreview);
        Assert.Equal(Today.ToString("dd-MM-yyyy", System.Globalization.CultureInfo.InvariantCulture), page.DatePreview);
        Assert.True(page.CanSave);

        // Until Save, the rest of the app writes amounts as before, and stored settings are untouched.
        Assert.Equal(before, Format.FormatMoney(1234567.89m));
        Assert.Equal(FormatSettings.Default, await new FormatSettingsService(Db.Settings).LoadAsync());
        Assert.Empty(heard.Heard);
    }

    [Fact]
    public async Task Save_AppliesTheDraft_StoresIt_AndTellsEveryPage()
    {
        var page = await PageAsync();
        var heard = new Announcements();
        page.DecimalSeparator = ".";
        page.GroupSeparator = ",";

        await page.SaveCommand.ExecuteAsync(null);

        Assert.Equal("Saved. Every screen now uses these formats.", page.StatusMessage);
        Assert.Equal("€ 1,234.50", Format.FormatMoney(1234.50m));
        var stored = await new FormatSettingsService(Db.Settings).LoadAsync();
        Assert.Equal((".", ","), (stored.DecimalSeparator, stored.GroupSeparator));
        Assert.Equal([DataKind.Formats], heard.Heard);
        Assert.False(page.CanSave);
    }

    [Fact]
    public async Task AnUnsavedDraft_IsDroppedOnTheNextVisit()
    {
        var page = await PageAsync();
        page.CurrencySymbol = "$";
        Assert.True(page.CanSave);
        page.Deactivate();

        await page.ActivateAsync();

        Assert.Equal(FormatSettings.Default.CurrencySymbol, page.CurrencySymbol);
        Assert.False(page.CanSave);
    }

    [Theory]
    [InlineData("", ",", ".", "Enter a currency symbol.")]
    [InlineData("EURO€€", ",", ".", "Keep the currency symbol to five characters or fewer.")]
    [InlineData("E1", ",", ".", "The currency symbol can't contain digits.")]
    [InlineData("€", ",", ",", "The thousands separator can't be the same as the decimal separator.")]
    [InlineData("€", ";", ".", "The decimal separator must be a comma or a full stop.")]
    public async Task ADraftThatCannotBeUsed_IsSaidToBe_AndCannotBeSaved(string symbol, string decimalSeparator, string groupSeparator, string message)
    {
        var page = await PageAsync();
        var preview = page.MoneyPreview;

        page.CurrencySymbol = symbol;
        page.DecimalSeparator = decimalSeparator;
        page.GroupSeparator = groupSeparator;

        Assert.Equal(message, page.ValidationMessage);
        Assert.False(page.CanSave);
        Assert.False(page.SaveCommand.CanExecute(null));

        // The preview keeps the last combination that could be written.
        Assert.Equal(preview, page.MoneyPreview);
    }

    [Fact]
    public async Task ADateFormatNotOnTheList_IsRefused()
    {
        var page = await PageAsync();

        page.DateFormat = "yyyy/dd/MM HH";

        Assert.Equal("Choose one of the listed date formats.", page.ValidationMessage);
        Assert.False(page.CanSave);
    }

    [Fact]
    public async Task PuttingTheDraftBackAsItWas_LeavesNothingToSave()
    {
        var page = await PageAsync();

        page.CurrencySymbol = "$";
        page.CurrencySymbol = FormatSettings.Default.CurrencySymbol;

        Assert.False(page.CanSave);
    }

    [Fact]
    public async Task ResetToDefaults_FillsTheDraft_AndOnlySaveAppliesIt()
    {
        Format.Update(FormatSettings.Default with { CurrencySymbol = "$", SymbolBeforeAmount = false });
        var page = await PageAsync();
        Assert.Equal("$", page.CurrencySymbol);

        page.ResetToDefaultsCommand.Execute(null);

        Assert.Equal(FormatSettings.Default.CurrencySymbol, page.CurrencySymbol);
        Assert.True(page.SymbolBeforeAmount);
        Assert.True(page.CanSave);
        Assert.Equal("$", Format.Settings.CurrencySymbol);
    }

    [Fact]
    public async Task EveryDateFormatOnTheList_IsLabelledWithTodayInIt()
    {
        var page = await PageAsync();

        Assert.Equal(DateFormats.Supported.Count, page.DateFormatChoices.Count);
        Assert.Contains(page.DateFormatChoices, c => c.Label == $"2026-06-15   (yyyy-MM-dd)");
    }

    // ---- the look ------------------------------------------------------------------------------

    [Fact]
    public async Task PickingATheme_AppliesIt_AndRemembersIt()
    {
        var page = await PageAsync();

        page.SelectedTheme = page.ThemeChoices.Single(t => t.Theme == AppTheme.Midnight);

        Assert.Equal([AppTheme.Midnight], Theme.Applied);
        for (var waited = 0; waited < 50 && await Db.Settings.GetAsync(SettingKeys.Theme, string.Empty) != "Midnight"; waited++)
        {
            await Task.Delay(50);
        }

        Assert.Equal("Midnight", await Db.Settings.GetAsync(SettingKeys.Theme, string.Empty));
    }

    [Fact]
    public async Task ShowingTheThemeInUse_IsNotAChoice()
    {
        await PageAsync();

        Assert.Empty(Theme.Applied);
    }

    [Fact]
    public async Task PickingALanguage_SetsTheFormattersLanguageFirst_ThenTheInterfaces()
    {
        var formatter = new RecordingFormatter(Format);
        var order = new List<string>();
        formatter.LanguageSet += tag => order.Add($"formatter {tag} while Loc is {Loc.Current.Tag}");
        var page = new SettingsViewModel(
            new FormatSettingsService(Db.Settings), formatter, Db.Settings, Db.Backups, Dialogs, Platform, Theme,
            Db.Paths, Startup, NullLog.Instance, Clock, new CategoryManagementViewModel(Db.Categories));
        await page.ActivateAsync();

        page.SelectedLanguage = page.Languages.Single(l => l.Language.Tag == "nl");

        // Views rewrite their dates when Loc announces the change: the month names must be ready.
        Assert.Equal(["formatter nl while Loc is en"], order);
        Assert.Equal("nl", Loc.Current.Tag);
        for (var waited = 0; waited < 50 && await Db.Settings.GetAsync(SettingKeys.Language, string.Empty) != "nl"; waited++)
        {
            await Task.Delay(50);
        }

        Assert.Equal("nl", await Db.Settings.GetAsync(SettingKeys.Language, string.Empty));
    }

    [Fact]
    public async Task EveryLanguage_CanBePicked()
    {
        var page = await PageAsync();
        Assert.Equal("en", page.SelectedLanguage.Language.Tag);

        foreach (var language in page.Languages)
        {
            page.SelectedLanguage = language;
            Assert.Equal(language.Language.Tag, Loc.Current.Tag);
        }
    }

    [Fact]
    public async Task AfterALanguageChange_ThePageSpeaksIt()
    {
        var page = await PageAsync();

        page.SelectedLanguage = page.Languages.Single(l => l.Language.Tag == "nl");

        Assert.Equal(Loc.F("Version {0}", Platform.Version), page.VersionText);
        Assert.Equal("nl", page.SelectedLanguage.Language.Tag);
        await Until.TrueAsync(page, () => page.BackupStatus == Loc.T("No backup has been made yet."), "the backup line in Dutch");
        Assert.NotEqual("No backup has been made yet.", page.BackupStatus);
    }

    // ---- backups -------------------------------------------------------------------------------

    [Fact]
    public async Task WithoutBackups_ThePageSaysSo()
    {
        var page = await PageAsync();

        Assert.Equal("No backup has been made yet.", page.BackupStatus);
        Assert.Null(page.BackupProblem);
    }

    [Fact]
    public async Task BackUpNow_MakesABackup_AndSaysWhenTheLatestWas()
    {
        var page = await PageAsync();

        await page.BackUpNowCommand.ExecuteAsync(null);

        Assert.Equal("Backed up.", page.BackupDone);
        Assert.StartsWith("Latest backup: ", page.BackupStatus, StringComparison.Ordinal);
        Assert.EndsWith("1 backup kept.", page.BackupStatus, StringComparison.Ordinal);
        Assert.Equal(BackupKind.Manual, Assert.Single(await Db.Backups.ListBackupsAsync()).Kind);
    }

    [Fact]
    public async Task ABackupThatFailedAtStartup_IsSaidHere_UntilOneIsMade()
    {
        Startup.Backup = StartupBackup.Failed;
        var page = await PageAsync();

        Assert.Equal("The backup could not be made when Saldo started. Check that there is room on the disk; the details are in the log.", page.BackupProblem);

        await page.BackUpNowCommand.ExecuteAsync(null);

        Assert.Null(page.BackupProblem);
    }

    [Fact]
    public async Task SaveACopy_SuggestsADatedName_AndSavesWhereThePickerSays()
    {
        await EntryAsync(await CategoryAsync("Food"), 10m);
        var page = await PageAsync();
        var destination = Path.Combine(Db.TempDirectory, "elsewhere.db");
        Platform.CopyDestinationToPick = destination;

        await page.SaveCopyCommand.ExecuteAsync(null);

        Assert.Equal(["Saldo 2026-06-15.db"], Platform.SuggestedCopyNames);
        Assert.True(File.Exists(destination));
        Assert.Equal("A copy was saved as elsewhere.db.", page.BackupDone);
    }

    [Fact]
    public async Task BackingOutOfTheCopyPicker_SavesNothing()
    {
        var page = await PageAsync();

        await page.SaveCopyCommand.ExecuteAsync(null);

        Assert.Single(Platform.SuggestedCopyNames);
        Assert.Null(page.BackupDone);
        Assert.Null(page.BackupProblem);
    }

    [Fact]
    public async Task RestoreABackup_OpensTheDialog_AndRestartsOnlyWhenSomethingWasRestored()
    {
        var page = await PageAsync();

        await page.RestoreBackupCommand.ExecuteAsync(null);

        Assert.IsType<RestoreBackupViewModel>(Assert.Single(Dialogs.Shown));
        Assert.Equal(0, Platform.Restarts);
    }

    [Fact]
    public async Task OpenTheBackupsFolder_OpensIt()
    {
        var page = await PageAsync();

        page.OpenBackupsFolderCommand.Execute(null);

        Assert.Equal([Db.Paths.BackupsDirectory], Platform.OpenedFolders);
        Assert.Equal(Db.Paths.BackupsDirectory, page.BackupsFolder);
    }

    // ---- help ----------------------------------------------------------------------------------

    [Fact]
    public async Task Help_ShowsAboutAndTheStubs_AndAsksForGettingStarted()
    {
        var page = await PageAsync();
        var gettingStarted = 0;
        page.GettingStartedRequested += (_, _) => gettingStarted++;

        await page.ShowAboutCommand.ExecuteAsync(null);
        await page.ShowComingSoonCommand.ExecuteAsync("Updates");
        page.ShowGettingStartedCommand.Execute(null);

        Assert.Equal(["About Saldo", "Coming later"], Dialogs.Messages.Select(m => m.Title));
        Assert.StartsWith("Saldo 0.0.0-test", Dialogs.Messages[0].Message, StringComparison.Ordinal);
        Assert.Equal(1, gettingStarted);
        Assert.Equal("Version 0.0.0-test", page.VersionText);
    }

    [Fact]
    public async Task TheCategoriesTab_IsLoadedWithThePage()
    {
        await CategoryAsync("Food");

        var page = await PageAsync();

        Assert.Equal("Food", Assert.Single(page.Categories.Categories).Name);
    }

    /// <summary>The real formatter, noting when its language is set.</summary>
    private sealed class RecordingFormatter(IValueFormatter inner) : IValueFormatter
    {
        public event Action<string>? LanguageSet;

        public FormatSettings Settings => inner.Settings;

        public void SetLanguage(string cultureTag)
        {
            LanguageSet?.Invoke(cultureTag);
            inner.SetLanguage(cultureTag);
        }

        public void Update(FormatSettings settings) => inner.Update(settings);

        public string FormatMoney(decimal amount) => inner.FormatMoney(amount);

        public string FormatMoneyIn(decimal amount, string currencyCode) => inner.FormatMoneyIn(amount, currencyCode);

        public string FormatSignedMoney(decimal amount) => inner.FormatSignedMoney(amount);

        public string FormatNumber(decimal value, int decimals) => inner.FormatNumber(value, decimals);

        public string FormatAmountForEditing(decimal amount) => inner.FormatAmountForEditing(amount);

        public string FormatWholeMoney(decimal amount) => inner.FormatWholeMoney(amount);

        public string FormatShare(double fraction) => inner.FormatShare(fraction);

        public string FormatDate(DateOnly date) => inner.FormatDate(date);

        public string FormatLongDate(DateOnly date) => inner.FormatLongDate(date);

        public string FormatMonth(DateOnly date) => inner.FormatMonth(date);

        public string FormatMediumDate(DateOnly date) => inner.FormatMediumDate(date);

        public string FormatDateRange(DateOnly from, DateOnly to) => inner.FormatDateRange(from, to);

        public bool TryParseAmount(string? text, out decimal amount) => inner.TryParseAmount(text, out amount);

        public bool TryParseNumber(string? text, out decimal value) => inner.TryParseNumber(text, out value);

        public bool TryParseDate(string? text, out DateOnly date) => inner.TryParseDate(text, out date);
    }
}
