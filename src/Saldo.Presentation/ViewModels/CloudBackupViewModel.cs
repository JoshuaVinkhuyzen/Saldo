using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Saldo.Core.Cloud;
using Saldo.Core.Cloud.WebDav;
using Saldo.Core.Feedback;
using Saldo.Core.Formatting;
using Saldo.Core.Services;
using Saldo.Presentation.Localization;
using Saldo.Presentation.Services;

namespace Saldo.Presentation.ViewModels;

/// <summary>Which step of the cloud backup this device is at, for the card to show.</summary>
public enum CloudStep
{
    /// <summary>This build can't back up to the cloud (no Google client built in, or no AES-GCM).</summary>
    Unavailable,

    /// <summary>Not signed in.</summary>
    SignedOut,

    /// <summary>Waiting for the browser (or the phone's account picker).</summary>
    SigningIn,

    /// <summary>Signed in, but no passphrase on this device yet.</summary>
    NeedsPassphrase,

    /// <summary>Backing up once a day.</summary>
    Ready,
}

/// <summary>
/// Settings → Data → the cloud (0.5.0): sign in with a Google account, or connect the user's own
/// server (<see cref="ServerSignInViewModel"/>), choose a passphrase, and Saldo puts an encrypted copy
/// of the data in a "Saldo" folder there once a day.
/// Restore brings one back (on a new device, that is how the data arrives). A backup that does not
/// go through is said here, quietly; it never interrupts with a dialog. Since the Data tab, the
/// one Back up now and the one Restore are Settings' (<see cref="SettingsViewModel"/>), which
/// call <see cref="BackUpAsync"/> and list <see cref="Service"/>'s backups beside this device's.
/// </summary>
public partial class CloudBackupViewModel : ObservableObject
{
    private readonly CloudBackupService _cloud;
    private readonly IDialogService _dialogs;
    private readonly IPlatformService _platform;
    private readonly IValueFormatter _formatter;
    private readonly ISettingsService _settings;
    private readonly SynchronizationContext? _ui;
    private readonly OneDriveVote? _oneDrive;
    private CancellationTokenSource? _signIn;

    public CloudBackupViewModel(CloudBackupService cloud, IDialogService dialogs, IPlatformService platform, IValueFormatter formatter, ISettingsService settings, CloudSyncViewModel? sync = null, OneDriveVote? oneDrive = null)
    {
        _oneDrive = oneDrive;
        Sync = sync;
        _cloud = cloud;
        _dialogs = dialogs;
        _platform = platform;
        _formatter = formatter;
        _settings = settings;
        _ui = SynchronizationContext.Current;

        // The daily backup runs in the background; what it did shows here when it is done.
        _cloud.Changed += (_, _) => OnUi(Refresh);
        Loc.Changed += (_, _) => Refresh();
        Refresh();
    }

    /// <summary>Sync between devices, shown in the card once the backup is set up (0.5.0).</summary>
    public CloudSyncViewModel? Sync { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSignedOut), nameof(OffersSignIn), nameof(OffersServer), nameof(OffersOneDriveVote), nameof(ShowsOneDriveVote), nameof(IsSigningIn), nameof(NeedsPassphrase), nameof(IsReady), nameof(IsConnected))]
    private CloudStep _step;

    public bool IsSignedOut => Step == CloudStep.SignedOut;

    /// <summary>Signing in with Google (or the test folder) is offered: signed out, in a build that has it.</summary>
    public bool OffersSignIn => IsSignedOut && _cloud.OffersSignIn;

    /// <summary>Connecting a server of the user's own is offered.</summary>
    public bool OffersServer => IsSignedOut && _cloud.Server is not null;

    /// <summary>OneDrive isn't built; asking for it is offered beside the clouds that are, until this Saldo has.</summary>
    public bool OffersOneDriveVote => ShowsOneDriveVote && !HasVotedForOneDrive;

    /// <summary>The line about OneDrive shows: what asking does, or that it was asked.</summary>
    public bool ShowsOneDriveVote => IsSignedOut && _oneDrive is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OffersOneDriveVote), nameof(OneDriveText))]
    private bool _hasVotedForOneDrive;

    /// <summary>Why the vote didn't go; null when nothing went wrong.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OneDriveText))]
    private string? _oneDriveProblem;

    public string OneDriveText => HasVotedForOneDrive
        ? Loc.T("You asked for OneDrive. Your vote is counted.")
        : OneDriveProblem
            ?? Loc.T("OneDrive isn't possible yet. If you ask for it, Saldo sends one anonymous vote, to count how many people want it.");

    public bool IsSigningIn => Step == CloudStep.SigningIn;

    public bool NeedsPassphrase => Step == CloudStep.NeedsPassphrase;

    public bool IsReady => Step == CloudStep.Ready;

    public bool IsConnected => Step is CloudStep.NeedsPassphrase or CloudStep.Ready;

    /// <summary>The test folder stands in for Google Drive (SALDO_CLOUD_FOLDER).</summary>
    public bool IsTestFolder => _cloud.ConnectorId == FolderCloudConnector.ConnectorId;

    /// <summary>The user's own server is in use.</summary>
    public bool IsServer => _cloud.ConnectorId == WebDavConnector.ConnectorId;

    public string Title => IsServer ? Loc.T("Your own server")
        : IsTestFolder ? Loc.T("Test folder, in place of Google Drive")
        : OffersServer ? Loc.T("In your own cloud")
        : "Google Drive";

    /// <summary>What the cloud is called in a choice or a list: "Google Drive", "Your own server", or "Test folder".</summary>
    public string ShortName => IsServer ? Loc.T("Your own server") : IsTestFolder ? Loc.T("Test folder") : "Google Drive";

    /// <summary>The service itself, for the one restore list that shows this device's backups and the cloud's.</summary>
    public CloudBackupService Service => _cloud;

    public string Explanation => IsServer
        ? Loc.T("Saldo puts an encrypted copy of your data in a \"Saldo\" folder on your own server, once a day. It is locked with a passphrase only you know.")
        : OffersServer
        ? Loc.T("Saldo can put an encrypted copy of your data in your own Google Drive or on your own server, once a day, and keep your devices in step. It is locked with a passphrase only you know, so nobody else can read it.")
        : Loc.T("Saldo puts an encrypted copy of your data in a \"Saldo\" folder in your own Google Drive, once a day. It is locked with a passphrase only you know, so Google can't read it, and nor can anyone else.");

    public string SignInText => IsTestFolder ? Loc.T("Use the test folder") : Loc.T("Sign in with Google");

    /// <summary>Where this device stands, in a sentence or two.</summary>
    [ObservableProperty]
    private string _statusText = string.Empty;

    /// <summary>What stopped the last backup, said quietly; null when nothing did.</summary>
    [ObservableProperty]
    private string? _issueText;

    /// <summary>The issue needs the user (sign in again, type the new passphrase); offline needs nothing.</summary>
    [ObservableProperty]
    private bool _issueNeedsAction;

    /// <summary>What a button just did.</summary>
    [ObservableProperty]
    private string? _doneText;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(BackUpNowCommand), nameof(RestoreCommand), nameof(ChangePassphraseCommand), nameof(SignOutCommand), nameof(SetUpPassphraseCommand), nameof(SignInCommand), nameof(ConnectServerCommand))]
    private bool _isBusy;

    [ObservableProperty]
    private string? _busyText;

    private bool NotBusy() => !IsBusy;

    /// <summary>Reads where things stand again. Settings calls it on every visit.</summary>
    public async Task LoadAsync()
    {
        DoneText = null;
        Refresh();
        if (Sync is not null)
        {
            await Sync.LoadAsync();
        }

        OneDriveProblem = null;
        HasVotedForOneDrive = _oneDrive is not null && await _oneDrive.HasVotedAsync();

        if (Step == CloudStep.SignedOut && await _settings.GetAsync(SettingKeys.GoogleDriveWanted, false))
        {
            StatusText = Loc.T("Not connected. You asked for this in the setup: sign in to start.");
        }
    }

    private void Refresh()
    {
        var status = _cloud.Status;
        Step = !status.IsAvailable ? CloudStep.Unavailable
            : _signIn is not null ? CloudStep.SigningIn
            : !status.IsConnected ? CloudStep.SignedOut
            : !status.HasPassphrase ? CloudStep.NeedsPassphrase
            : CloudStep.Ready;

        StatusText = Step switch
        {
            CloudStep.Unavailable => Loc.T("Google Drive isn't set up in this build of Saldo."),
            CloudStep.SignedOut => Loc.T("Not connected."),
            CloudStep.SigningIn => IsTestFolder ? Loc.T("Connecting…") : Loc.T("Finish signing in to Google in your browser, then come back here."),
            CloudStep.NeedsPassphrase => Loc.F("Signed in as {0}. One step left: a passphrase to lock your backups with.", status.Account),
            _ => Loc.F("Signed in as {0}.", status.Account) + " " + LastBackup(status),
        };

        (IssueText, IssueNeedsAction) = status.Issue switch
        {
            CloudIssue.Offline when IsServer => (Loc.T("The last backup didn't go up: your server couldn't be reached. Saldo tries again later."), false),
            CloudIssue.Offline => (Loc.T("The last backup didn't go up: no connection. Saldo tries again later."), false),
            CloudIssue.NotSignedIn when IsServer => (Loc.T("Your server no longer accepts the password. Connect it again to carry on."), true),
            CloudIssue.Untrusted => (CloudWords.Describe(CloudProblem.Untrusted), true),
            CloudIssue.NotSignedIn => (Loc.T("Google no longer lets Saldo in: the sign-in ran out or was withdrawn. Sign in again to carry on."), true),
            CloudIssue.Full => (Loc.T("Your cloud storage is full, so the last backup didn't go up."), false),
            CloudIssue.PassphraseChanged => (Loc.T("The passphrase was changed on another device. Type the new one here to carry on backing up."), true),
            CloudIssue.Failed => (Loc.T("The last backup to the cloud didn't work. The details are in the log."), false),
            _ => ((string?)null, false),
        };

        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(ShortName));
        OnPropertyChanged(nameof(Explanation));
        OnPropertyChanged(nameof(SignInText));
        OnPropertyChanged(nameof(FixIssueText));
        OnPropertyChanged(nameof(OneDriveText));
    }

    private string LastBackup(CloudStatus status)
    {
        if (status.LastBackupUtc is not { } last)
        {
            return Loc.T("This device hasn't backed up to the cloud yet.");
        }

        var local = last.ToLocalTime();
        var when = $"{_formatter.FormatMediumDate(DateOnly.FromDateTime(local))}, {local.ToString("HH:mm", CultureInfo.InvariantCulture)}";
        return status.BackupsKept is { } kept
            ? Loc.F("Latest backup in the cloud: {0}. {1} kept.", when, Loc.Plural(kept, "{0} backup", "{0} backups"))
            : Loc.F("Latest backup in the cloud: {0}.", when);
    }

    // ---- signing in -------------------------------------------------------------------------------

    /// <summary>Signs in, then goes straight on to the passphrase: one flow, as the user sees it.</summary>
    [RelayCommand(CanExecute = nameof(NotBusy))]
    private async Task SignInAsync()
    {
        DoneText = null;
        using var signIn = new CancellationTokenSource();
        _signIn = signIn;
        Refresh();
        string? failed = null;
        try
        {
            await _cloud.SignInAsync(signIn.Token);
        }
        catch (OperationCanceledException)
        {
            // Cancelled: back where it was.
        }
        catch (CloudStorageException ex)
        {
            failed = ex.Problem == CloudProblem.Offline
                ? CloudWords.Describe(ex.Problem)
                : Loc.T("Saldo was not signed in. Try again, and allow Saldo its folder in your Drive when asked.");
        }
        catch (Exception ex)
        {
            failed = Errors.Describe(ex);
        }
        finally
        {
            _signIn = null;
            Refresh();
        }

        if (failed is not null)
        {
            IssueText = failed;
            IssueNeedsAction = false;
            return;
        }

        if (Step == CloudStep.NeedsPassphrase)
        {
            await SetUpPassphraseAsync();
        }
    }

    /// <summary>The user's own server: the dialog connects it, then the passphrase follows, as after Google's sign-in.</summary>
    [RelayCommand(CanExecute = nameof(NotBusy))]
    private async Task ConnectServerAsync()
    {
        DoneText = null;
        var connected = await _dialogs.ShowAsync(new ServerSignInViewModel(_cloud));
        Refresh();
        if (connected && Step == CloudStep.NeedsPassphrase)
        {
            await SetUpPassphraseAsync();
        }
    }

    /// <summary>"Ask for OneDrive": sends this Saldo's one vote (Joshua, 2026-12-22).</summary>
    [RelayCommand]
    private async Task AskForOneDriveAsync()
    {
        if (_oneDrive is null || HasVotedForOneDrive)
        {
            return;
        }

        OneDriveProblem = null;
        try
        {
            var outcome = await _oneDrive.SendAsync(_platform.Version);
            HasVotedForOneDrive = outcome == SendOutcome.Sent;
            OneDriveProblem = outcome switch
            {
                SendOutcome.Sent => null,
                SendOutcome.NoConnection => Loc.T("Your vote was not sent: there is no connection. Try again when you are online."),
                _ => Loc.T("Your vote could not be sent just now. Try again later."),
            };
        }
        catch (Exception ex)
        {
            OneDriveProblem = Errors.Describe(ex);
        }
    }

    [RelayCommand]
    private void CancelSignIn() => _signIn?.Cancel();

    /// <summary>
    /// The passphrase step: choose one when the cloud has nothing of Saldo's yet, or type the one
    /// the backups there were made with. A first backup follows at once.
    /// </summary>
    [RelayCommand(CanExecute = nameof(NotBusy))]
    private async Task SetUpPassphraseAsync()
    {
        DoneText = null;
        PassphraseSetup setup;
        IsBusy = true;
        BusyText = Loc.T("Looking in your cloud folder…");
        try
        {
            setup = await _cloud.FindPassphraseSetupAsync();
        }
        catch (CloudStorageException ex)
        {
            IssueText = CloudWords.Describe(ex.Problem);
            return;
        }
        finally
        {
            IsBusy = false;
            BusyText = null;
        }

        var dialog = new CloudPassphraseViewModel(_cloud, setup == PassphraseSetup.New ? PassphraseMode.New : PassphraseMode.Existing);
        if (!await _dialogs.ShowAsync(dialog))
        {
            return;
        }

        Refresh();
        if (setup == PassphraseSetup.New)
        {
            await BackUpNowAsync();
            if (Sync is not null)
            {
                await Sync.JoinAsync();
            }
        }
        else if (Sync is null || !await Sync.JoinAsync())
        {
            // The cloud has backups already: on a new device this is how the data arrives, so
            // the list is offered straight away (and nothing is uploaded over it first). With
            // other devices syncing there, sync brings the data instead.
            await RestoreAsync();
        }
    }

    [RelayCommand(CanExecute = nameof(NotBusy))]
    private async Task SignOutAsync()
    {
        if (!await _dialogs.ConfirmAsync(
            IsServer ? Loc.T("Stop using your own server?") : IsTestFolder ? Loc.T("Stop using the test folder?") : Loc.T("Sign out of Google Drive?"),
            Loc.T("Saldo stops backing up to the cloud and forgets the passphrase on this device. The backups already there stay, and your data on this device is not touched."),
            Loc.T("Sign out")))
        {
            return;
        }

        IsBusy = true;
        try
        {
            await _cloud.SignOutAsync();
            DoneText = Loc.T("Signed out.");
        }
        catch (Exception ex)
        {
            IssueText = Errors.Describe(ex);
        }
        finally
        {
            IsBusy = false;
            Refresh();
        }
    }

    // ---- backing up and restoring ---------------------------------------------------------------

    /// <summary>The first backup after a passphrase is set or typed. Settings' Back up now uses <see cref="BackUpAsync"/>.</summary>
    [RelayCommand(CanExecute = nameof(NotBusy))]
    private async Task BackUpNowAsync()
    {
        DoneText = null;
        var outcome = await BackUpAsync();
        DoneText = outcome == CloudBackupOutcome.Uploaded ? Loc.T("Backed up to the cloud.") : null;
    }

    /// <summary>
    /// One backup to the cloud now, whether or not anything changed, with the busy line shown
    /// meanwhile. Never throws: a failure is in <see cref="IssueText"/> afterwards (and the outcome).
    /// </summary>
    public async Task<CloudBackupOutcome> BackUpAsync()
    {
        DoneText = null;
        IsBusy = true;
        BusyText = Loc.T("Backing up to the cloud…");
        try
        {
            return await _cloud.BackUpAsync(force: true);
        }
        finally
        {
            IsBusy = false;
            BusyText = null;
            Refresh();
        }
    }

    /// <summary>Why the last backup to the cloud didn't go through, as the end of "Not backed up to Google Drive…".</summary>
    public string DescribeFailure() => _cloud.Status.Issue switch
    {
        CloudIssue.Offline => Loc.F("Not backed up to {0}: there is no connection. Try again when you are online.", ShortName),
        CloudIssue.Full => Loc.F("Not backed up to {0}: your cloud storage is full.", ShortName),
        CloudIssue.NotSignedIn => Loc.F("Not backed up to {0}: sign in again first.", ShortName),
        CloudIssue.PassphraseChanged => Loc.F("Not backed up to {0}: the passphrase was changed on another device. Type the new one first.", ShortName),
        _ => Loc.F("Not backed up to {0}. The details are in the log.", ShortName),
    };

    [RelayCommand(CanExecute = nameof(NotBusy))]
    private async Task RestoreAsync()
    {
        DoneText = null;
        var dialog = new CloudRestoreViewModel(_cloud, _formatter);
        if (await _dialogs.ShowAsync(dialog) && dialog.Restored)
        {
            // The restored data is only safe to open from a clean start.
            _platform.Restart();
        }
    }

    [RelayCommand(CanExecute = nameof(NotBusy))]
    private async Task ChangePassphraseAsync()
    {
        DoneText = null;

        // Changed elsewhere: what is needed here is the new one, typed, not another change.
        var mode = _cloud.Status.Issue == CloudIssue.PassphraseChanged ? PassphraseMode.Existing : PassphraseMode.Change;
        if (await _dialogs.ShowAsync(new CloudPassphraseViewModel(_cloud, mode)))
        {
            Refresh();
            DoneText = mode == PassphraseMode.Change ? Loc.T("The passphrase was changed.") : null;
            if (mode == PassphraseMode.Existing)
            {
                await BackUpNowAsync();
            }
        }
    }

    /// <summary>What the issue line's button does: sign in again, or type the passphrase changed elsewhere.</summary>
    [RelayCommand(CanExecute = nameof(NotBusy))]
    private Task FixIssueAsync() => _cloud.Status.Issue switch
    {
        CloudIssue.NotSignedIn or CloudIssue.Untrusted when IsServer => ConnectServerAsync(),
        CloudIssue.NotSignedIn => SignInAsync(),
        CloudIssue.PassphraseChanged => ChangePassphraseAsync(),
        _ => Task.CompletedTask,
    };

    public string FixIssueText => IsServer && _cloud.Status.Issue is CloudIssue.NotSignedIn or CloudIssue.Untrusted ? Loc.T("Connect again…")
        : _cloud.Status.Issue == CloudIssue.NotSignedIn ? Loc.T("Sign in again") : Loc.T("Type the new passphrase…");

    partial void OnIssueNeedsActionChanged(bool value) => OnPropertyChanged(nameof(FixIssueText));

    private void OnUi(Action action)
    {
        if (_ui is null || SynchronizationContext.Current == _ui)
        {
            action();
        }
        else
        {
            _ui.Post(_ => action(), null);
        }
    }
}
