using Saldo.Core.Feedback;
using Saldo.Presentation.Localization;
using Saldo.Presentation.Messages;
using Saldo.Presentation.Services;
using Saldo.Core;
using Saldo.Core.Data;
using Saldo.Core.Diagnostics;
using Saldo.Core.Formatting;
using Saldo.Core.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;

namespace Saldo.Presentation.ViewModels;

/// <summary>
/// A choice in a settings dropdown: the stored value and what the user reads. The label follows
/// the language by itself, so the lists are never rebuilt — rebuilding them lost the selection.
/// </summary>
public sealed class SettingOption<T> : ObservableObject
{
    private readonly string _english;
    private readonly bool _translate;

    public SettingOption(T value, string label, bool translate = true)
    {
        Value = value;
        _english = label;
        _translate = translate;
        Loc.Changed += (_, _) => OnPropertyChanged(nameof(Label));
    }

    public T Value { get; }

    public string Label => _translate ? Loc.T(_english) : _english;

    // What a screen reader announces for the item.
    public override string ToString() => Label;
}

/// <summary>A language in the Settings drop-down, each named in its own words whatever Saldo speaks.</summary>
public sealed record LanguageOption(Language Language)
{
    public string Label => Language.Label;

    public override string ToString() => Label;
}

public enum SettingsTab
{
    General,
    Categories,

    /// <summary>Backups on this device and in Google Drive, export and import (0.5.0).</summary>
    Data,
    Help,
}

/// <summary>
/// Settings, in four tabs. <b>General</b>: the look (theme, language — both apply at once),
/// the screen, and amounts and dates (a draft with a live preview, applied on Save, so a
/// half-chosen combination never reaches the rest of the app). <b>Categories</b>: what used to be
/// its own page. <b>Data</b> (0.5.0): the backups on this device and in Google Drive, with one
/// Back up now and one Restore, then export and import. <b>Help</b>: Getting started, About, the
/// log, and what is still to come.
/// </summary>
public partial class SettingsViewModel : PageViewModel
{
    private static readonly decimal PreviewAmount = 1234567.89m;
    private static readonly decimal PreviewNegative = -42.50m;

    private readonly IFormatSettingsService _store;
    private readonly IValueFormatter _formatter;
    private readonly CurrencyChangeService? _currencyChange;
    private readonly ISettingsService _settings;
    private readonly IBackupService _backups;
    private readonly IDialogService _dialogs;
    private readonly IPlatformService _platform;
    private readonly IThemeService _themes;
    private readonly AppPathsOptions _paths;
    private readonly StartupState _startup;
    private readonly ILog _log;
    private readonly BugReporting? _reporter;
    private readonly IDateTimeProvider _clock;
    private bool _loadingDraft;
    private bool _loadingLook;

    /// <summary>Raised by Help → Getting started; the main window asks what to explain and shows it.</summary>
    public event EventHandler? GettingStartedRequested;

    public CategoryManagementViewModel Categories { get; }

    [ObservableProperty]
    private SettingsTab _tab = SettingsTab.General;

    // ---- the look -------------------------------------------------------------------------

    /// <summary>A fresh copy after a language change, so the cards' translated names are drawn again.</summary>
    [ObservableProperty]
    private IReadOnlyList<ThemeChoice> _themeChoices = WelcomeViewModel.Themes.ToList();

    public IReadOnlyList<LanguageOption> Languages { get; } =
        Loc.Languages.Select(l => new LanguageOption(l)).ToList();

    [ObservableProperty]
    private ThemeChoice _selectedTheme;

    [ObservableProperty]
    private LanguageOption _selectedLanguage;

    // ---- amounts and dates ------------------------------------------------------------------

    public IReadOnlyList<SettingOption<bool>> SymbolPositions { get; } =
    [
        new(true, "Before the amount"),
        new(false, "After the amount"),
    ];

    public IReadOnlyList<SettingOption<string>> DecimalSeparators { get; } =
    [
        new(",", "Comma  ( , )"),
        new(".", "Full stop  ( . )"),
    ];

    public IReadOnlyList<SettingOption<string>> GroupSeparators { get; } =
    [
        new(".", "Full stop  ( . )"),
        new(",", "Comma  ( , )"),
        new(" ", "Space"),
        new("'", "Apostrophe  ( ' )"),
        new(string.Empty, "None"),
    ];

    /// <summary>Each format labelled with today's date in it, which reads faster than the pattern.</summary>
    public IReadOnlyList<SettingOption<string>> DateFormatChoices { get; }

    /// <summary>Every day a region starts its week on (<see cref="Weeks.FirstDays"/>), most used first.</summary>
    public IReadOnlyList<SettingOption<DayOfWeek>> FirstDayChoices { get; } =
    [
        new(DayOfWeek.Monday, "Monday"),
        new(DayOfWeek.Sunday, "Sunday"),
        new(DayOfWeek.Saturday, "Saturday"),
        new(DayOfWeek.Friday, "Friday"),
    ];

    [ObservableProperty]
    private string _currencySymbol = string.Empty;

    [ObservableProperty]
    private string _currencyCode = string.Empty;

    [ObservableProperty]
    private bool _symbolBeforeAmount;

    [ObservableProperty]
    private bool _spaceBetweenSymbolAndAmount;

    [ObservableProperty]
    private string _decimalSeparator = string.Empty;

    [ObservableProperty]
    private string _groupSeparator = string.Empty;

    [ObservableProperty]
    private string _dateFormat = string.Empty;

    [ObservableProperty]
    private DayOfWeek _firstDayOfWeek;

    [ObservableProperty]
    private string _moneyPreview = string.Empty;

    [ObservableProperty]
    private string _negativePreview = string.Empty;

    [ObservableProperty]
    private string _datePreview = string.Empty;

    /// <summary>This week as the draft would have it: "This week: 15 – 21 November 2026" from a Sunday.</summary>
    [ObservableProperty]
    private string _weekPreview = string.Empty;

    /// <summary>Why the draft can't be saved, or null when it can.</summary>
    [ObservableProperty]
    private string? _validationMessage;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private bool _canSave;

    [ObservableProperty]
    private string? _statusMessage;

    // ---- backups --------------------------------------------------------------------------

    /// <summary>When the newest backup was made, in words; or that there is none yet.</summary>
    [ObservableProperty]
    private string _backupStatus = string.Empty;

    /// <summary>Set when a backup or a copy could not be made, here or when Saldo started.</summary>
    [ObservableProperty]
    private string? _backupProblem;

    /// <summary>What "Back up now" or "Save a copy" just did.</summary>
    [ObservableProperty]
    private string? _backupDone;

    public string BackupsFolder => _paths.BackupsDirectory;

    public string VersionText => Loc.F("Version {0}", _platform.Version);

    public SettingsViewModel(
        IFormatSettingsService store,
        IValueFormatter formatter,
        ISettingsService settings,
        IBackupService backups,
        IDialogService dialogs,
        IPlatformService platform,
        IThemeService themes,
        AppPathsOptions paths,
        StartupState startup,
        ILog log,
        IDateTimeProvider clock,
        CategoryManagementViewModel categories,
        UpdatesViewModel? updates = null,
        DataTransfer? transfer = null,
        CloudBackupViewModel? cloud = null,
        BugReporting? reporter = null,
        CurrencyChangeService? currencyChange = null)
        : base(clock)
    {
        _currencyChange = currencyChange;
        _reporter = reporter;
        Updates = updates;
        _transfer = transfer;
        _store = store;
        _formatter = formatter;
        _settings = settings;
        _backups = backups;
        _dialogs = dialogs;
        _platform = platform;
        _themes = themes;
        _paths = paths;
        _startup = startup;
        _log = log;
        _clock = clock;
        Categories = categories;
        Cloud = cloud;
        if (cloud is not null)
        {
            // The choice of where Back up now goes comes and goes with the connection.
            cloud.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(CloudBackupViewModel.IsReady))
                {
                    OnPropertyChanged(nameof(OffersDestination));
                }
            };
        }

        _selectedTheme = ThemeChoices.First(t => t.Theme == themes.Current);
        _selectedLanguage = Languages.First(l => l.Language == Loc.Current);

        var today = clock.Today;
        DateFormatChoices = DateFormats.Supported
            .Select(pattern => new SettingOption<string>(
                pattern,
                $"{today.ToString(pattern, System.Globalization.CultureInfo.InvariantCulture)}   ({pattern})",
                translate: false))
            .ToList();

        LoadDraft(formatter.Settings);
        Loc.Changed += (_, _) => OnLanguageChanged();
    }

    /// <summary>The guide explains the General tab: someone already on another one is left alone.</summary>
    public override bool HasGuideSubject => Tab == SettingsTab.General;

    /// <summary>Settings starts afresh on every visit: an unsaved draft is dropped.</summary>
    protected override bool AlwaysReload => true;

    // What is shown here does not come from entries or valuations; the Categories tab looks after itself.
    protected override bool Concerns(DataKind kind) => false;

    /// <summary>Called on navigation: drop an unsaved draft and show what is actually in use.</summary>
    public override async Task LoadAsync()
    {
        StatusMessage = null;
        BackupDone = null;
        DataDone = DataProblem = null;
        LoadDraft(_formatter.Settings);
        ShowLook();

        try
        {
            await ShowRotationAsync();
            await ShowUpdatesAsync();
            await ShowBackupsAsync();
            await ShowDestinationAsync();
            await ShowImportsAsync();
            await ShowCloudAsync();
            await Categories.LoadAsync();
        }
        catch (Exception ex)
        {
            BackupProblem = Errors.Describe(ex);
        }
    }

    /// <summary>Puts the theme and the language that are in use into their controls, without that counting as a choice.</summary>
    private void ShowLook()
    {
        _loadingLook = true;
        try
        {
            SelectedTheme = ThemeChoices.First(t => t.Theme == _themes.Current);
            SelectedLanguage = Languages.First(l => l.Language == Loc.Current);
        }
        finally
        {
            _loadingLook = false;
        }
    }

    partial void OnSelectedThemeChanged(ThemeChoice value)
    {
        if (_loadingLook || value.Theme == _themes.Current)
        {
            return;
        }

        _themes.Apply(value.Theme);
        Remember(SettingKeys.Theme, value.Theme.ToString());
    }

    partial void OnSelectedLanguageChanged(LanguageOption value)
    {
        if (_loadingLook || value.Language == Loc.Current)
        {
            return;
        }

        // Month names first: views rewrite their dates when Loc announces the change.
        _formatter.SetLanguage(value.Language.Tag);
        Loc.SetLanguage(value.Language.Tag);
        Remember(SettingKeys.Language, value.Language.Tag);
    }

    private async void Remember(string key, string value)
    {
        try
        {
            await _settings.SetAsync(key, value);
        }
        catch (Exception ex)
        {
            Errors.Note("A setting could not be saved.", ex);
        }
    }

    private void OnLanguageChanged()
    {
        // The theme cards carry translated names: hand the list out again so they are redrawn,
        // and put the selection back, which a new list would otherwise lose.
        _loadingLook = true;
        try
        {
            ThemeChoices = WelcomeViewModel.Themes.ToList();
            SelectedTheme = ThemeChoices.First(t => t.Theme == _themes.Current);
        }
        finally
        {
            _loadingLook = false;
        }

        // The language list is not rebuilt, so the drop-down keeps its selection; saying so once more
        // makes sure it shows it.
        ShowLook();
        OnPropertyChanged(nameof(SelectedLanguage));
        OnPropertyChanged(nameof(VersionText));
        DraftChanged();
        _ = RefreshWordsAsync();
    }

    /// <summary>The lines on this page that are written out in words, in the new language.</summary>
    private async Task RefreshWordsAsync()
    {
        try
        {
            await ShowBackupsAsync();
            await ShowCloudAsync();

            // The Categories tab writes "15 entries" and the like itself.
            await Categories.LoadAsync();
        }
        catch (Exception ex)
        {
            Errors.Note("Settings could not be refreshed after a language change.", ex);
        }
    }

    partial void OnCurrencySymbolChanged(string value) => DraftChanged();

    partial void OnCurrencyCodeChanged(string value) => DraftChanged();

    partial void OnSymbolBeforeAmountChanged(bool value) => DraftChanged();

    partial void OnSpaceBetweenSymbolAndAmountChanged(bool value) => DraftChanged();

    partial void OnDecimalSeparatorChanged(string value) => DraftChanged();

    partial void OnGroupSeparatorChanged(string value) => DraftChanged();

    partial void OnDateFormatChanged(string value) => DraftChanged();

    partial void OnFirstDayOfWeekChanged(DayOfWeek value) => DraftChanged();

    private FormatSettings Draft => new()
    {
        CurrencySymbol = CurrencySymbol.Trim(),
        CurrencyCode = CurrencyCode,
        SymbolBeforeAmount = SymbolBeforeAmount,
        SpaceBetweenSymbolAndAmount = SpaceBetweenSymbolAndAmount,
        DecimalSeparator = DecimalSeparator,
        GroupSeparator = GroupSeparator,
        DateFormat = DateFormat,
        FirstDayOfWeek = FirstDayOfWeek,
    };

    private void LoadDraft(FormatSettings settings)
    {
        _loadingDraft = true;
        try
        {
            CurrencySymbol = settings.CurrencySymbol;
            CurrencyCode = settings.CurrencyCode;
            SymbolBeforeAmount = settings.SymbolBeforeAmount;
            SpaceBetweenSymbolAndAmount = settings.SpaceBetweenSymbolAndAmount;
            DecimalSeparator = settings.DecimalSeparator;
            GroupSeparator = settings.GroupSeparator;
            DateFormat = settings.DateFormat;
            FirstDayOfWeek = settings.FirstDayOfWeek;
        }
        finally
        {
            _loadingDraft = false;
        }

        DraftChanged();
    }

    private void DraftChanged()
    {
        if (_loadingDraft)
        {
            return;
        }

        var draft = Draft;
        var problem = FormatSettingsService.Validate(draft);
        ValidationMessage = problem is null ? null : Loc.T(problem);

        if (problem is null)
        {
            var preview = new ValueFormatter(draft);
            MoneyPreview = preview.FormatMoney(PreviewAmount);
            NegativePreview = preview.FormatMoney(PreviewNegative);
            DatePreview = preview.FormatDate(_clock.Today);

            // Written out in the interface language, as every page writes it.
            preview.SetLanguage(Loc.Current.Tag);
            var (from, to) = Weeks.Of(_clock.Today, draft.FirstDayOfWeek);
            WeekPreview = Loc.F("This week: {0}", preview.FormatDateRange(from, to));
        }

        CanSave = problem is null && draft != _formatter.Settings;
        if (CanSave)
        {
            StatusMessage = null;
        }
    }

    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task SaveAsync()
    {
        try
        {
            var draft = Draft;
            if (await ChangeCurrencyAsync(draft) is not { } converted)
            {
                return;
            }

            await _store.SaveAsync(draft);
            _formatter.Update(draft);

            // Every page has amounts and dates written out: they reload when they are next shown.
            WeakReferenceMessenger.Default.Send(new DataChangedMessage(DataKind.Formats));

            // Converted amounts are other amounts: sync and every page treat them as changed.
            if (converted)
            {
                WeakReferenceMessenger.Default.Send(new DataChangedMessage(DataKind.Entries));
                WeakReferenceMessenger.Default.Send(new DataChangedMessage(DataKind.Valuations));
            }

            StatusMessage = converted
                ? Loc.F("Saved. Your amounts are now in {0}.", draft.CurrencyCode)
                : Loc.T("Saved. Every screen now uses these formats.");
            DraftChanged();
        }
        catch (Exception ex)
        {
            ValidationMessage = Errors.Describe(ex);
        }
    }

    /// <summary>
    /// Another main currency, with amounts in the old one: asks whether to convert them. True when
    /// they were converted, false when there was nothing to convert (or only the symbol changes),
    /// null when the user thought better of it.
    /// </summary>
    private async Task<bool?> ChangeCurrencyAsync(FormatSettings draft)
    {
        if (_currencyChange is null
            || _formatter.Settings.ListedCurrency is not { } from
            || draft.ListedCurrency is not { } to
            || from == to
            || !await _currencyChange.HasAmountsAsync())
        {
            return false;
        }

        var question = new CurrencyChangeViewModel(from.Code, to.Code);
        if (!await _dialogs.ShowAsync(question))
        {
            return null;
        }

        if (question.Choice != CurrencyChangeChoice.Convert)
        {
            return false;
        }

        ValidationMessage = null;
        StatusMessage = Loc.T("Converting your amounts…");
        try
        {
            await _currencyChange.ConvertAsync(from.Code, to.Code);
        }
        catch
        {
            StatusMessage = null;
            throw;
        }

        return true;
    }

    /// <summary>Puts the defaults in the draft; nothing changes until Save.</summary>
    [RelayCommand]
    private void ResetToDefaults()
    {
        StatusMessage = null;
        LoadDraft(FormatSettings.Default);
    }

    // ---- backups --------------------------------------------------------------------------------

    private async Task ShowBackupsAsync()
    {
        var backups = await _backups.ListBackupsAsync();
        var newest = backups.FirstOrDefault(b => b.Kind != BackupKind.Damaged);
        if (newest is null)
        {
            BackupStatus = Loc.T("No backup has been made yet.");
        }
        else
        {
            var local = newest.CreatedUtc.ToLocalTime();
            BackupStatus = Loc.F(
                "Latest backup: {0}, {1}. {2} kept.",
                _formatter.FormatMediumDate(DateOnly.FromDateTime(local)),
                local.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture),
                Loc.Plural(backups.Count(b => b.Kind != BackupKind.Damaged), "{0} backup", "{0} backups"));
        }

        // A backup that could not be made when Saldo started does not stop it from starting,
        // so this is where it is said.
        BackupProblem = _startup.Backup == StartupBackup.Failed
            ? Loc.T("The backup could not be made when Saldo started. Check that there is room on the disk; the details are in the log.")
            : null;
    }

    /// <summary>"Saldo 2026-11-21.db": what a copy of the data is called, saved or shared.</summary>
    private string CopyName() => $"Saldo {Stamp()}.db";

    private string Stamp() => _clock.Today.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>A copy of the data in a place of the user's choosing: a USB stick, a cloud folder.</summary>
    [RelayCommand]
    private async Task SaveCopyAsync()
    {
        BackupProblem = BackupDone = null;
        try
        {
            if (await _platform.SaveCopyAsync(CopyName(), path => _backups.SaveCopyAsync(path)) is { } savedAs)
            {
                BackupDone = Loc.F("A copy was saved as {0}.", savedAs);
            }
        }
        catch (Exception ex)
        {
            BackupProblem = Errors.Describe(ex);
        }
    }

    /// <summary>A phone: the data and the log are shared, not shown in a folder (<see cref="IPlatformService.SharesFiles"/>).</summary>
    public bool SharesFiles => _platform.SharesFiles;

    public bool OpensFolders => !_platform.SharesFiles;

    /// <summary>Help lists the keyboard shortcuts only where there is a keyboard (<see cref="IPlatformService.HasKeyboard"/>).</summary>
    public bool HasKeyboard => _platform.HasKeyboard;

    /// <summary>A phone: a fresh copy of the data, handed on through the share sheet (mail, a chat, Drive).</summary>
    [RelayCommand]
    private async Task ShareCopyAsync()
    {
        BackupProblem = BackupDone = null;
        try
        {
            await _platform.ShareFileAsync(CopyName(), "application/octet-stream", path => _backups.SaveCopyAsync(path));
        }
        catch (Exception ex)
        {
            BackupProblem = Errors.Describe(ex);
        }
    }

    [RelayCommand]
    private void OpenBackupsFolder() => _platform.OpenFolder(_paths.BackupsDirectory);

    // ---- help -----------------------------------------------------------------------------------

    [RelayCommand]
    private void ShowGettingStarted() => GettingStartedRequested?.Invoke(this, EventArgs.Empty);

    [RelayCommand]
    private Task ShowAboutAsync() => _dialogs.ShowMessageAsync(
        Loc.T("About Saldo"),
        Loc.F("Saldo {0}\n\nYour income and spending across every account together, an emergency fund figure and your investments, in one place.\n\nYour data is stored on this device only, with a backup made on the first start of each day.", _platform.Version)
        + "\n\n" + Loc.T("Saldo is free software by Joshua van Saarloos Vinkhuyzen, built with Claude Code, under the GNU General Public License 3.0. It comes without any warranty. See Licences for the full text."));

    /// <summary>Saldo's own licence and those of its font and libraries (<see cref="LicencesViewModel"/>).</summary>
    [RelayCommand]
    private Task ShowLicencesAsync() => _dialogs.ShowAsync(new LicencesViewModel());

    /// <summary>Help shows Privacy policy once the page has an address (<see cref="Website.PrivacyPolicy"/>).</summary>
    public bool HasPrivacyPolicy => Website.PrivacyPolicy is not null;

    /// <summary>The privacy policy, in the browser. Google asks for a link to it inside the app.</summary>
    [RelayCommand]
    private Task OpenPrivacyPolicyAsync() =>
        Website.PrivacyPolicy is not { } page || _platform.OpenUrl(page)
            ? Task.CompletedTask
            : _dialogs.ShowMessageAsync(Loc.T("Privacy policy"), Loc.F("The browser could not be opened. The page is {0}", page));

    /// <summary>Where Saldo writes down what went wrong: the file to send along with a bug report.</summary>
    /// <summary>
    /// A phone: the log, handed on through the share sheet so it can go with a bug report. The
    /// one before it (<c>saldo.log.1</c>, kept once the log grows past half a megabyte) goes first
    /// in the same file, so what led up to a fault is not cut off.
    /// </summary>
    [RelayCommand]
    private async Task ShareLogAsync()
    {
        try
        {
            await _platform.ShareFileAsync($"Saldo log {Stamp()}.txt", "text/plain", path => WriteLogAsync(_log.FilePath, path));
        }
        catch (Exception ex)
        {
            await _dialogs.ShowMessageAsync(Loc.T("Share the log"), Errors.Describe(ex));
        }
    }

    /// <summary>The log and the one before it, older first, into one file.</summary>
    public static async Task WriteLogAsync(string logPath, string destination)
    {
        await using var target = File.Create(destination);
        foreach (var part in new[] { logPath + ".1", logPath })
        {
            if (!File.Exists(part))
            {
                continue;
            }

            // The log may be written to while it is read.
            await using var source = new FileStream(part, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            await source.CopyToAsync(target);
        }
    }

    [RelayCommand]
    private void OpenLogFolder() => _platform.OpenFolder(System.IO.Path.GetDirectoryName(_log.FilePath) ?? _paths.DataDirectory);

    [RelayCommand]
    private Task ShowComingSoonAsync(string feature) => _dialogs.ShowMessageAsync(
        Loc.T("Coming later"),
        Loc.F("{0} isn't built yet. It is on the list.", Loc.T(feature)));
}
