using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Saldo.Core.Cloud;
using Saldo.Core.Cloud.Sync;
using Saldo.Core.Formatting;
using Saldo.Presentation.Localization;
using Saldo.Presentation.Services;

namespace Saldo.Presentation.ViewModels;

/// <summary>
/// Sync between devices, as a small block in the cloud card (0.5.0): when it last synced, with
/// which devices, Sync now, the conflicts it kept, and — the first time a device with data meets a
/// cloud with data — the choice of how to join. Sync itself runs on its own (<see cref="CloudSyncTimer"/>).
/// Two things show outside Settings (0.6.0, feedback-2026-11-27): that choice, asked over the page
/// as soon as sync finds it is needed (<see cref="AskHowToJoinAsync"/>), and a small indicator in the
/// shell while a sync runs or sync needs the user.
/// </summary>
public partial class CloudSyncViewModel : ObservableObject
{
    private readonly SyncService _sync;
    private readonly IDialogService _dialogs;
    private readonly IValueFormatter _formatter;
    private readonly SynchronizationContext? _ui;

    public CloudSyncViewModel(SyncService sync, IDialogService dialogs, IValueFormatter formatter, CloudBackupService? cloud = null)
    {
        _sync = sync;
        _dialogs = dialogs;
        _formatter = formatter;
        _ui = SynchronizationContext.Current;
        _sync.Changed += (_, _) => OnUi(() =>
        {
            Refresh();
            _ = AskIfNeededAsync();
        });

        // Signing in and setting the passphrase are the backup's: they make sync ready.
        if (cloud is not null)
        {
            cloud.Changed += (_, _) => OnUi(Refresh);
        }

        Loc.Changed += (_, _) => Refresh();
        Refresh();
    }

    /// <summary>Sync can run: the cloud is connected and the passphrase is on this device.</summary>
    [ObservableProperty]
    private bool _isReady;

    [ObservableProperty]
    private string _statusText = string.Empty;

    /// <summary>What stopped the last sync, said quietly; null when nothing did.</summary>
    [ObservableProperty]
    private string? _issueText;

    [ObservableProperty]
    private string? _devicesText;

    [ObservableProperty]
    private string? _conflictsText;

    /// <summary>Anything kept aside and not dismissed, open or put back: the list can be opened.</summary>
    [ObservableProperty]
    private bool _hasConflicts;

    /// <summary>This device and the cloud both hold data: the user chooses how to join.</summary>
    [ObservableProperty]
    private bool _needsChoice;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SyncNowCommand), nameof(MergeCommand), nameof(ReplaceCommand))]
    private bool _isBusy;

    private bool NotBusy() => !IsBusy;

    // ---- outside Settings (0.6.0) -------------------------------------------------------------

    /// <summary>A sync is running now: the shell's indicator says so.</summary>
    [ObservableProperty]
    private bool _isSyncing;

    /// <summary>Sync is stopped until the user does something: choose how to join, or fix what Settings says.</summary>
    [ObservableProperty]
    private bool _needsAttention;

    /// <summary>The indicator is shown: while syncing, or while sync needs the user.</summary>
    [ObservableProperty]
    private bool _showsIndicator;

    /// <summary>"Syncing…", "Sync is waiting for you", "Sync stopped".</summary>
    [ObservableProperty]
    private string _indicatorText = string.Empty;

    /// <summary>Raised when the indicator is tapped and the answer is in Settings → Data.</summary>
    public event EventHandler? SettingsRequested;

    // The question is asked over the page once a run; after Decide later it waits for the
    // indicator, Settings, or the next start.
    private bool _askedThisRun;
    private bool _asking;

    public string ChoiceText => Loc.T("This device and your cloud folder both hold data. Choose how this device joins:");

    public string MergeExplanation => Loc.T("Merge both: everything on this device and everything in the cloud, together. Where the same thing was changed on both, the later change is kept and the other is kept aside, so you can put it back.");

    public string ReplaceExplanation => Loc.T("Use the cloud's data: this device's data is replaced by what is in the cloud. What is on this device now is kept as a backup here, and never goes to the cloud.");

    /// <summary>Reads where things stand again. Settings calls it on every visit.</summary>
    public async Task LoadAsync()
    {
        await _sync.CountConflictsAsync();
        Refresh();
    }

    private void Refresh()
    {
        var status = _sync.Status;
        IsReady = status.IsReady;
        NeedsChoice = status.NeedsChoice;
        IsSyncing = _sync.IsSyncing;
        NeedsAttention = status.NeedsChoice || status.Issue is SyncIssue.NotSignedIn or SyncIssue.Full
            or SyncIssue.PassphraseChanged or SyncIssue.NewerVersion or SyncIssue.BackupFailed;
        ShowsIndicator = IsSyncing || NeedsAttention || _syncedNotices > 0;
        IndicatorText = IsSyncing ? Loc.T("Syncing…")
            : status.NeedsChoice ? Loc.T("Sync is waiting for you")
            : NeedsAttention ? Loc.T("Sync stopped")
            : _syncedNotices > 0 ? Loc.T("Synced")
            : string.Empty;

        StatusText = _sync.IsSyncing ? Loc.T("Syncing…")
            : status.LastSyncUtc is { } last ? Loc.F("Last synced: {0}.", When(last))
            : Loc.T("This device hasn't synced yet.");

        IssueText = status.Issue switch
        {
            SyncIssue.Offline => Loc.T("The last sync didn't go through: no connection. Saldo tries again later."),
            SyncIssue.NotSignedIn => Loc.T("Sync stopped: Saldo is no longer signed in. Sign in again to carry on."),
            SyncIssue.Full => Loc.T("Sync stopped: your cloud storage is full."),
            SyncIssue.PassphraseChanged => Loc.T("Sync stopped: the passphrase was changed on another device. Type the new one here; nothing on this device changes until then."),
            SyncIssue.NewerVersion => Loc.T("Sync stopped: another device runs a newer Saldo. Update Saldo here to carry on."),
            SyncIssue.BackupFailed => Loc.T("Sync didn't start: the backup made before the first sync didn't pass its check. Nothing was changed."),
            SyncIssue.Untrusted => CloudWords.Describe(CloudProblem.Untrusted),
            SyncIssue.Failed => Loc.T("The last sync didn't work. The details are in the log."),
            _ => status.DevicesOnOtherPassphrase > 0
                ? Loc.T("Another device still has the old passphrase; its changes come in once it is given the new one.")
                : null,
        };

        DevicesText = status.OtherDevices.Count == 0 ? null : Loc.F("In step with: {0}.", string.Join(", ", status.OtherDevices));
        HasConflicts = status.KeptConflicts > 0;
        ConflictsText = status.OpenConflicts == 0
            ? null
            : Loc.Plural(status.OpenConflicts, "{0} change was kept aside by sync.", "{0} changes were kept aside by sync.");
        OnPropertyChanged(nameof(ChoiceText));
        OnPropertyChanged(nameof(MergeExplanation));
        OnPropertyChanged(nameof(ReplaceExplanation));
    }

    private string When(DateTime utc)
    {
        var local = utc.ToLocalTime();
        return $"{_formatter.FormatMediumDate(DateOnly.FromDateTime(local))}, {local.ToString("HH:mm", CultureInfo.InvariantCulture)}";
    }

    [RelayCommand(CanExecute = nameof(NotBusy))]
    private Task SyncNowAsync() => RunAsync(null);

    [RelayCommand(CanExecute = nameof(NotBusy))]
    private Task MergeAsync() => RunAsync(JoinChoice.Merge);

    [RelayCommand(CanExecute = nameof(NotBusy))]
    private async Task ReplaceAsync()
    {
        if (await _dialogs.ConfirmAsync(
            Loc.T("Use the cloud's data on this device?"),
            Loc.T("What is on this device now is replaced by what is in the cloud. A backup of it is made first, which you can restore under Backups."),
            Loc.T("Use the cloud's data")))
        {
            await RunAsync(JoinChoice.Replace);
        }
    }

    /// <summary>
    /// The first sync, straight after the passphrase is typed on a device joining a cloud with data
    /// in it. True when sync brought the data here, or asks how to join; false when there is no
    /// other device to sync with (a backup is the way then).
    /// </summary>
    public async Task<bool> JoinAsync()
    {
        var result = await RunAsync(null);
        if (result.Outcome == SyncOutcome.NeedsChoice)
        {
            // Both sides hold data: asked now, while the user is setting sync up (0.6.0).
            await AskHowToJoinAsync();
        }

        return result.Outcome == SyncOutcome.NeedsChoice || result.Changes.Any || _sync.Status.OtherDevices.Count > 0;
    }

    private async Task<SyncResult> RunAsync(JoinChoice? choice)
    {
        IsBusy = true;
        try
        {
            return await _sync.SyncAsync(choice);
        }
        finally
        {
            IsBusy = false;
            Refresh();
        }
    }

    /// <summary>
    /// Asks how this device joins the cloud (0.6.0): over the page, with what each side holds. Merge
    /// both and Use the cloud's data sync at once; Decide later changes nothing. Asked again by
    /// tapping the indicator, or in Settings.
    /// </summary>
    public async Task AskHowToJoinAsync()
    {
        if (_asking || !_sync.Status.NeedsChoice)
        {
            return;
        }

        _asking = true;
        _askedThisRun = true;
        try
        {
            var question = new SyncJoinViewModel(_sync.Status.Join, _formatter);
            if (await _dialogs.ShowAsync(question) && question.Choice is { } choice)
            {
                await RunAsync(choice);
            }
        }
        finally
        {
            _asking = false;
        }
    }

    /// <summary>The choice is asked by itself once a run, as soon as sync finds it needed and no other dialog is up.</summary>
    private async Task AskIfNeededAsync()
    {
        if (_askedThisRun || _asking || IsBusy || _dialogs.IsDialogOpen || !_sync.Status.NeedsChoice)
        {
            return;
        }

        await AskHowToJoinAsync();
    }

    // ---- Ctrl+S (after 0.6.0) -----------------------------------------------------------------------

    /// <summary>How long the indicator says "Synced" after Ctrl+S synced.</summary>
    public TimeSpan SyncedNoticeTime { get; set; } = TimeSpan.FromSeconds(3);

    // Ctrl+S presses whose "Synced" is still showing; the last one to end hides it.
    private int _syncedNotices;
    private bool _shortcutRunning;

    /// <summary>
    /// Ctrl+S: syncs now, as Sync now in Settings does, and says how it went, since the user asked.
    /// While it runs the indicator says "Syncing…", then "Synced" for a moment. Where both sides hold
    /// data the first time, it asks how to join, as sync always does. Not set up: a short hint, with
    /// the way to Settings → Data. A failure is said in a message (and the indicator stays where
    /// sync needs the user). Does nothing while a dialog is up or a sync started here still runs.
    /// </summary>
    [RelayCommand]
    private async Task SyncFromShortcutAsync()
    {
        if (_shortcutRunning || IsBusy || _asking || _dialogs.IsDialogOpen)
        {
            return;
        }

        _shortcutRunning = true;
        try
        {
            if (!_sync.IsReady)
            {
                if (await _dialogs.ConfirmAsync(
                    Loc.T("Sync isn't set up"),
                    Loc.T("Ctrl+S syncs this device with your other devices through your own cloud. To set it up, connect Google Drive or your own server and choose a passphrase in Settings → Data."),
                    Loc.T("Open Settings"),
                    Loc.T("Later")))
                {
                    SettingsRequested?.Invoke(this, EventArgs.Empty);
                }

                return;
            }

            var result = await RunAsync(null);
            switch (result.Outcome)
            {
                case SyncOutcome.Synced:
                    _ = ShowSyncedAsync();
                    break;
                case SyncOutcome.NeedsChoice:
                    await AskHowToJoinAsync();
                    break;
                case SyncOutcome.Failed:
                    var issue = IssueText ?? Loc.T("The last sync didn't work. The details are in the log.");
                    if (NeedsAttention)
                    {
                        if (await _dialogs.ConfirmAsync(Loc.T("Sync stopped"), issue, Loc.T("Open Settings"), Loc.T("Close")))
                        {
                            SettingsRequested?.Invoke(this, EventArgs.Empty);
                        }
                    }
                    else
                    {
                        await _dialogs.ShowMessageAsync(Loc.T("Sync didn't go through"), issue);
                    }

                    break;
            }
        }
        finally
        {
            _shortcutRunning = false;
        }
    }

    private async Task ShowSyncedAsync()
    {
        _syncedNotices++;
        Refresh();
        try
        {
            await Task.Delay(SyncedNoticeTime);
        }
        finally
        {
            OnUi(() =>
            {
                _syncedNotices--;
                Refresh();
            });
        }
    }

    /// <summary>The shell's indicator, tapped: the choice when that is what waits; otherwise Settings → Data says what stopped.</summary>
    [RelayCommand]
    private async Task OpenIndicatorAsync()
    {
        if (_sync.Status.NeedsChoice)
        {
            await AskHowToJoinAsync();
        }
        else
        {
            SettingsRequested?.Invoke(this, EventArgs.Empty);
        }
    }

    [RelayCommand]
    private async Task ShowConflictsAsync()
    {
        await _dialogs.ShowAsync(new SyncConflictsViewModel(_sync, _formatter));
        await LoadAsync();
    }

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
