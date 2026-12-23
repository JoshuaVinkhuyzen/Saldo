using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Saldo.Core.Diagnostics;
using Saldo.Core.Services;
using Saldo.Core.Updates;
using Saldo.Presentation.Localization;
using Saldo.Presentation.Services;

namespace Saldo.Presentation.ViewModels;

/// <summary>
/// Looking for a newer Saldo (0.5.0), in two places that share this one object:
/// <list type="bullet">
/// <item>the <b>notice</b> over the shell: after the first page is up, <see cref="CheckOnStartAsync"/>
/// asks quietly and, only if a newer version is out, shows a small notice with Download and Later.
/// Offline, a bad answer, or the switch off: nothing shows and nothing waits, there is one line in the log.</item>
/// <item><b>Settings → Help</b>: the switch, and "Check for updates", which says what it found
/// whatever that was, "no connection" included.</item>
/// </list>
/// A copy that can't install anything itself (a phone, a loose exe) only points: Download opens the
/// release page in the browser. One set up by the Windows installer (<see cref="Installs"/>)
/// downloads the new version in the background instead, and the notice says it is ready; it is
/// installed at the next start, or at once with Restart now.
/// A copy a store installed (<see cref="IPlatformService.StoreUpdates"/>) makes no check at all: the store updates it.
/// </summary>
public sealed partial class UpdatesViewModel : ObservableObject
{
    private readonly IUpdateChecker _checker;
    private readonly ISettingsService _settings;
    private readonly IPlatformService _platform;
    private readonly ILog _log;
    private readonly IUpdateInstaller? _installer;

    // The check on start and one by hand must not download the same version at the same time.
    private readonly SemaphoreSlim _fetching = new(1, 1);

    private bool _loadingSwitch;
    private bool _checkedOnStart;

    // What the notice is about, and what the last check made by hand found; the texts are made from
    // these, so a change of language rewrites them.
    private string? _noticeVersion;
    private string? _noticePage;
    private UpdateCheckResult? _manual;
    private string? _couldNotOpen;

    // The version downloaded and waiting, and what a check by hand is downloading or failed to.
    private string? _ready;
    private string? _downloading;
    private string? _notDownloaded;

    public UpdatesViewModel(IUpdateChecker checker, ISettingsService settings, IPlatformService platform, ILog log, IUpdateInstaller? installer = null)
    {
        _installer = installer;
        _checker = checker;
        _settings = settings;
        _platform = platform;
        _log = log;
        Loc.Changed += (_, _) => RefreshTexts();
    }

    /// <summary>False when a store keeps this copy up to date: no check is made and Help has no Updates card.</summary>
    public bool ChecksForUpdates => !_platform.StoreUpdates;

    /// <summary>True where Saldo installs new versions itself; the texts and buttons follow it.</summary>
    public bool Installs => _installer?.CanInstall == true;

    /// <summary>True where Saldo only says where the new version is.</summary>
    public bool OnlyPoints => !Installs;

    // ---- the switch ----------------------------------------------------------------------------

    /// <summary>"Check for updates when Saldo starts": on by default, remembered as soon as it is changed.</summary>
    [ObservableProperty]
    private bool _checkOnStart = true;

    partial void OnCheckOnStartChanged(bool value)
    {
        if (!_loadingSwitch)
        {
            _ = RememberSwitchAsync(value);
        }
    }

    private async Task RememberSwitchAsync(bool value)
    {
        try
        {
            await _settings.SetAsync(SettingKeys.CheckForUpdates, value);
        }
        catch (Exception ex)
        {
            Errors.Note("A setting could not be saved.", ex);
        }
    }

    /// <summary>Settings calls this when it is opened: the switch as stored, and no answer left over from last time.</summary>
    public async Task LoadAsync()
    {
        _manual = null;
        _couldNotOpen = null;
        _notDownloaded = null;
        CanDownload = false;
        CanRestart = false;
        RefreshTexts();

        var stored = await _settings.GetAsync(SettingKeys.CheckForUpdates, true);
        _loadingSwitch = true;
        try
        {
            CheckOnStart = stored;
        }
        finally
        {
            _loadingSwitch = false;
        }
    }

    // ---- on start: the notice ------------------------------------------------------------------

    /// <summary>True while the notice is up.</summary>
    [ObservableProperty]
    private bool _isNoticeVisible;

    /// <summary>"Saldo 0.6.0 is available", or "is ready" once this copy has downloaded it.</summary>
    public string NoticeTitle => _noticeVersion is null ? string.Empty
        : _ready is not null ? Loc.F("Saldo {0} is ready", _noticeVersion)
        : Loc.F("Saldo {0} is available", _noticeVersion);

    /// <summary>"You have version 0.5.0."</summary>
    public string NoticeDetail => _ready is not null
        ? Loc.T("It is installed the next time you start Saldo.")
        : _couldNotOpen is { } page
        ? Loc.F("The browser could not be opened. The page is {0}", page)
        : Loc.F("You have version {0}.", _platform.Version);

    /// <summary>
    /// Asks once, after the first page is showing. Silent by design: it returns without a word
    /// whatever happens, and the only trace is a line in the log. With the switch off it sends nothing at all.
    /// </summary>
    public async Task CheckOnStartAsync()
    {
        if (_checkedOnStart || !ChecksForUpdates)
        {
            return;
        }

        _checkedOnStart = true;
        try
        {
            if (!await _settings.GetAsync(SettingKeys.CheckForUpdates, true))
            {
                _log.Info("Update check: switched off, so nothing was asked.");
                return;
            }

            if (Installs)
            {
                await FetchOnStartAsync();
                return;
            }

            var result = await _checker.CheckAsync(_platform.Version);
            if (result.Outcome != UpdateOutcome.Available || result.LatestVersion is null || result.ReleasePage is null)
            {
                return;
            }

            if (await _settings.GetAsync(SettingKeys.SkippedUpdate) == result.LatestVersion)
            {
                _log.Info($"Update check: {result.LatestVersion} is available, and was skipped.");
                return;
            }

            _noticeVersion = result.LatestVersion;
            _noticePage = result.ReleasePage;
            _couldNotOpen = null;
            OnPropertyChanged(nameof(NoticeTitle));
            OnPropertyChanged(nameof(NoticeDetail));
            IsNoticeVisible = true;
        }
        catch (Exception ex)
        {
            _log.Error("Update check on start failed.", ex);
        }
    }

    /// <summary>
    /// The installed copy's check on start: the new version is downloaded first, and only then does
    /// the notice show. There is no skipping a version here; a failed download is silent and tried
    /// again at the next start.
    /// </summary>
    private async Task FetchOnStartAsync()
    {
        await FetchAsync();
        if (_ready is null)
        {
            return;
        }

        _noticeVersion = _ready;
        OnPropertyChanged(nameof(NoticeTitle));
        OnPropertyChanged(nameof(NoticeDetail));
        IsNoticeVisible = true;
    }

    /// <summary>Asks, and downloads what is newer. <see cref="_ready"/> is set once a version is waiting.</summary>
    private async Task<UpdateCheckResult> FetchAsync(Action<string>? downloading = null)
    {
        await _fetching.WaitAsync();
        try
        {
            if (_ready is not null)
            {
                return new UpdateCheckResult(UpdateOutcome.Available, _ready);
            }

            var found = await _installer!.CheckAsync();
            if (found is { Outcome: UpdateOutcome.Available, LatestVersion: { } version })
            {
                downloading?.Invoke(version);
                if (await _installer.DownloadAsync())
                {
                    _ready = version;
                }
            }

            return found;
        }
        finally
        {
            _fetching.Release();
        }
    }

    /// <summary>"Restart now": Saldo closes, the new version takes its place, and it starts again.</summary>
    [RelayCommand]
    private void InstallNow() => _installer?.InstallAndRestart();

    /// <summary>The notice's Download: the release page in the browser, and the notice has done its work.</summary>
    [RelayCommand]
    private void Download()
    {
        if (_noticePage is not null && OpenPage(_noticePage))
        {
            IsNoticeVisible = false;
        }
        else
        {
            OnPropertyChanged(nameof(NoticeDetail));
        }
    }

    /// <summary>"Later": the notice goes away until Saldo is started again.</summary>
    [RelayCommand]
    private void Later() => IsNoticeVisible = false;

    /// <summary>"Skip this version": not told about this one again; a newer one is still announced.</summary>
    [RelayCommand]
    private async Task SkipVersionAsync()
    {
        IsNoticeVisible = false;
        if (_noticeVersion is null)
        {
            return;
        }

        try
        {
            await _settings.SetAsync(SettingKeys.SkippedUpdate, _noticeVersion);
        }
        catch (Exception ex)
        {
            Errors.Note("A setting could not be saved.", ex);
        }
    }

    // ---- by hand: Settings → Help ----------------------------------------------------------------

    /// <summary>What the last check by hand found, in words; null before one was made.</summary>
    [ObservableProperty]
    private string? _status;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CheckNowCommand))]
    private bool _isChecking;

    /// <summary>A newer version was found by hand: Help shows Download.</summary>
    [ObservableProperty]
    private bool _canDownload;

    /// <summary>A newer version is downloaded and waiting: Help shows Restart now.</summary>
    [ObservableProperty]
    private bool _canRestart;

    /// <summary>The check made on purpose: it says what it found, every outcome, and ignores a skipped version.</summary>
    [RelayCommand(CanExecute = nameof(CanCheckNow))]
    private async Task CheckNowAsync()
    {
        IsChecking = true;
        _manual = null;
        _couldNotOpen = null;
        _notDownloaded = null;
        CanDownload = false;
        CanRestart = false;
        Status = Loc.T("Checking…");
        try
        {
            if (Installs)
            {
                _manual = await FetchAsync(version =>
                {
                    _downloading = version;
                    Status = Loc.F("Downloading Saldo {0}…", version);
                });
                _notDownloaded = _ready is null ? _downloading : null;
            }
            else
            {
                _manual = await _checker.CheckAsync(_platform.Version);
            }
        }
        catch (Exception ex)
        {
            _log.Error("Update check by hand failed.", ex);
            _manual = new UpdateCheckResult(UpdateOutcome.Failed);
        }
        finally
        {
            IsChecking = false;
            _downloading = null;
        }

        CanDownload = OnlyPoints && _manual.Outcome == UpdateOutcome.Available;
        CanRestart = _ready is not null;
        RefreshTexts();
    }

    private bool CanCheckNow() => !IsChecking;

    /// <summary>Help's Download, for the version the check by hand found.</summary>
    [RelayCommand]
    private void DownloadFound()
    {
        if (_manual?.ReleasePage is { } page && !OpenPage(page))
        {
            RefreshTexts();
        }
    }

    private bool OpenPage(string page)
    {
        _couldNotOpen = null;
        if (_platform.OpenUrl(page))
        {
            return true;
        }

        _log.Error("The release page could not be opened in a browser.");
        _couldNotOpen = page;
        return false;
    }

    /// <summary>Writes the texts again: a new answer, or a new language.</summary>
    private void RefreshTexts()
    {
        OnPropertyChanged(nameof(NoticeTitle));
        OnPropertyChanged(nameof(NoticeDetail));
        if (IsChecking)
        {
            return;
        }

        Status = _manual switch
        {
            null => null,
            _ when _ready is { } ready => Loc.F("Saldo {0} is ready. It is installed the next time you start Saldo.", ready),
            _ when _notDownloaded is { } version => Loc.F("Saldo {0} is available, but could not be downloaded just now. Try again later.", version),
            _ when _couldNotOpen is { } page => Loc.F("The browser could not be opened. The page is {0}", page),
            { Outcome: UpdateOutcome.UpToDate } => Loc.F("Saldo is up to date. You have version {0}.", _platform.Version),
            { Outcome: UpdateOutcome.Available } found => Loc.F("Saldo {0} is available. You have version {1}.", found.LatestVersion ?? "?", _platform.Version),
            { Outcome: UpdateOutcome.NoConnection } => Loc.T("Could not reach the internet to check. Try again when you are online."),
            _ => Loc.T("Could not check for updates just now. The details are in the log."),
        };
    }
}
