using System.Collections.ObjectModel;
using Saldo.Core.Cloud;
using Saldo.Presentation.Localization;
using Saldo.Presentation.Services;
using Saldo.Core.Formatting;
using Saldo.Core.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Saldo.Presentation.ViewModels;

/// <summary>
/// A backup in the list: when it was made, why, and how big it is, in words. Either one on this
/// device (<see cref="Info"/>) or one in the cloud (<see cref="Cloud"/>), never both.
/// </summary>
public sealed record BackupRow(BackupInfo? Info, string When, string Kind, string Size)
{
    /// <summary>Set for a backup in the cloud (0.5.0); <see cref="Info"/> is null then.</summary>
    public CloudBackup? Cloud { get; init; }

    /// <summary>For the order of the list, newest first.</summary>
    public DateTime CreatedUtc { get; init; }

    /// <summary>What the line beside the date says: the kind, and where it is when the list has both places.</summary>
    public string Detail { get; init; } = string.Empty;

    public bool InCloud => Cloud is not null;

    // What a screen reader announces for the row.
    public override string ToString() => $"{When}, {Detail}";
}

/// <summary>How the restore dialog ended.</summary>
public enum RestoreOutcome
{
    Cancelled,

    /// <summary>A backup was put in place; the app has to start again to use it.</summary>
    Restored,

    /// <summary>Startup only: the unreadable data was set aside and the app starts empty.</summary>
    StartEmpty,
}

/// <summary>
/// Choosing a backup to restore. Two uses of the one dialog: from Settings, when the user wants
/// an earlier state back; and at startup, when the data cannot be opened at all — then it also
/// says what is wrong and offers to start with empty data. Either way the current data is set
/// aside as a backup of its own first, so a restore can itself be undone.
/// <para>
/// From Settings → Data with Google Drive connected (0.5.0), the list also holds the cloud's
/// backups, each marked with where it is: one list, newest first. This device's are listed at
/// once; the cloud's join them when they come, and if they can't be listed that is said and the
/// rest still offered. A cloud backup is downloaded, decrypted and checked, then put in place the
/// same way; one made with an earlier passphrase asks for it (as <see cref="CloudRestoreViewModel"/>).
/// </para>
/// </summary>
public partial class RestoreBackupViewModel : ObservableObject, IClosableDialog
{
    private readonly IBackupService _backups;
    private readonly IPlatformService _platform;
    private readonly IValueFormatter _formatter;
    private readonly CloudBackupService? _cloud;
    private readonly string _cloudName;

    public event EventHandler<bool>? RequestClose;

    /// <param name="cloud">From Settings with the cloud connected: its backups join the list. Never at startup.</param>
    /// <param name="cloudName">What the cloud is called on its rows: "Google Drive".</param>
    public RestoreBackupViewModel(
        IBackupService backups,
        IPlatformService platform,
        IValueFormatter formatter,
        string? problem = null,
        CloudBackupService? cloud = null,
        string? cloudName = null)
    {
        _backups = backups;
        _platform = platform;
        _formatter = formatter;
        Problem = problem;
        _cloud = problem is null ? cloud : null;
        _cloudName = cloudName ?? "Google Drive";
    }

    /// <summary>Set at startup: what is wrong with the data. Null when opened from Settings.</summary>
    public string? Problem { get; }

    public bool IsRecovering => Problem is not null;

    /// <summary>The list holds the cloud's backups too, so each row says where it is.</summary>
    public bool IncludesCloud => _cloud is not null;

    public string Title => IsRecovering ? Loc.T("Saldo could not open your data") : Loc.T("Restore a backup");

    public string Explanation => IsRecovering
        ? Loc.T("Choose a backup to go back to. The data that cannot be opened is kept beside the backups, so nothing is thrown away.")
        : IncludesCloud
            ? Loc.F("Choose the backup to go back to, on this device or in {0}. What is in Saldo now is set aside as a backup on this device first, so you can come back to it. Saldo then restarts.", _cloudName)
            : Loc.T("Choose the backup to go back to. What is in Saldo now is set aside as a backup first, so you can come back to it. Saldo then restarts.");

    public string CancelText => IsRecovering ? Loc.T("Close Saldo") : Loc.T("Cancel");

    public ObservableCollection<BackupRow> Backups { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RestoreSelectedCommand))]
    private BackupRow? _selected;

    [ObservableProperty]
    private bool _hasBackups;

    [ObservableProperty]
    private string? _errorMessage;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RestoreSelectedCommand))]
    private bool _isBusy;

    /// <summary>What is going on: looking in the cloud, or downloading a backup from it.</summary>
    [ObservableProperty]
    private string? _busyText;

    /// <summary>The cloud's backups could not be listed (no connection): said, and this device's are still offered.</summary>
    [ObservableProperty]
    private string? _cloudNote;

    /// <summary>The chosen cloud backup was made with another passphrase than this device's: it is asked for.</summary>
    [ObservableProperty]
    private bool _needsPassphrase;

    [ObservableProperty]
    private string _passphrase = string.Empty;

    public RestoreOutcome Outcome { get; private set; } = RestoreOutcome.Cancelled;

    public async Task LoadAsync()
    {
        try
        {
            var backups = await _backups.ListBackupsAsync();
            Backups.Clear();
            foreach (var backup in backups.Where(b => b.Kind != BackupKind.Damaged))
            {
                var kind = DescribeKind(backup.Kind);
                Backups.Add(new BackupRow(backup, DescribeWhen(backup.CreatedUtc), kind, DescribeSize(backup.SizeBytes))
                {
                    CreatedUtc = backup.CreatedUtc,
                    Detail = IncludesCloud ? $"{Loc.T("This device")} · {kind}" : kind,
                });
            }

            HasBackups = Backups.Count > 0;
            Selected = Backups.FirstOrDefault();
        }
        catch (Exception ex)
        {
            ErrorMessage = Errors.Describe(ex);
        }

        await LoadCloudAsync();
    }

    /// <summary>The cloud's backups, slotted in by date. This device's are listed first, so they never wait on the network.</summary>
    private async Task LoadCloudAsync()
    {
        if (_cloud is null)
        {
            return;
        }

        // Said, but not busy: this device's backups can be restored meanwhile.
        var picked = Selected;
        BusyText = Loc.F("Looking in {0}…", _cloudName);
        try
        {
            foreach (var backup in await _cloud.ListBackupsAsync())
            {
                var row = new BackupRow(null, DescribeWhen(backup.CreatedUtc), _cloudName, DescribeSize(backup.File.Size))
                {
                    Cloud = backup,
                    CreatedUtc = backup.CreatedUtc,
                    Detail = _cloudName,
                };
                var at = 0;
                while (at < Backups.Count && Backups[at].CreatedUtc >= row.CreatedUtc)
                {
                    at++;
                }

                Backups.Insert(at, row);
            }

            HasBackups = Backups.Count > 0;

            // The newest, unless the user has picked another meanwhile.
            if (Selected == picked)
            {
                Selected = Backups.FirstOrDefault();
            }
        }
        catch (CloudStorageException ex)
        {
            CloudNote = Loc.F("The backups in {0} can't be listed just now. {1}", _cloudName, CloudWords.Describe(ex.Problem));
        }
        catch (Exception ex)
        {
            CloudNote = Loc.F("The backups in {0} can't be listed just now. {1}", _cloudName, Errors.Describe(ex));
        }
        finally
        {
            BusyText = null;
        }
    }

    public static string DescribeKind(BackupKind kind) => kind switch
    {
        BackupKind.BeforeUpdate => Loc.T("Before an update"),
        BackupKind.BeforeRestore => Loc.T("Before a restore"),
        BackupKind.Manual => Loc.T("Made by you"),
        BackupKind.Damaged => Loc.T("Damaged data, set aside"),
        BackupKind.BeforeSync => Loc.T("Before the first sync"),
        BackupKind.BeforeCurrency => Loc.T("Before changing the currency"),
        _ => Loc.T("Daily backup"),
    };

    private string DescribeWhen(DateTime utc)
    {
        var local = utc.ToLocalTime();
        return $"{_formatter.FormatMediumDate(DateOnly.FromDateTime(local))}, {local.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture)}";
    }

    private string DescribeSize(long bytes) => bytes < 1024 * 1024
        ? $"{_formatter.FormatNumber(Math.Max(bytes / 1024m, 1m), 0)} kB"
        : $"{_formatter.FormatNumber(bytes / (1024m * 1024m), 1)} MB";

    partial void OnSelectedChanged(BackupRow? value)
    {
        // Another backup may well be on this device's passphrase.
        NeedsPassphrase = false;
        Passphrase = string.Empty;
    }

    private bool CanRestore() => Selected is not null && !IsBusy;

    [RelayCommand(CanExecute = nameof(CanRestore))]
    private Task RestoreSelectedAsync() => Selected switch
    {
        { Cloud: { } cloud } => RestoreFromCloudAsync(cloud),
        { Info: { } info } => RestoreAsync(info.Path),
        _ => Task.CompletedTask,
    };

    /// <summary>A backup kept somewhere else: a USB stick, a cloud folder, another PC.</summary>
    [RelayCommand]
    private async Task ChooseFileAsync()
    {
        if (await _platform.PickBackupFileAsync() is { } path)
        {
            await RestoreAsync(path);
        }
    }

    private async Task RestoreAsync(string path)
    {
        ErrorMessage = null;
        IsBusy = true;
        try
        {
            await _backups.RestoreAsync(path);
            Outcome = RestoreOutcome.Restored;
            RequestClose?.Invoke(this, true);
        }
        catch (Exception ex)
        {
            ErrorMessage = Errors.Describe(ex);
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Downloads, decrypts and checks a backup in the cloud, then restores it as <see cref="RestoreAsync"/> does.</summary>
    private async Task RestoreFromCloudAsync(CloudBackup backup)
    {
        if (_cloud is null)
        {
            return;
        }

        ErrorMessage = null;
        IsBusy = true;
        BusyText = Loc.T("Downloading and checking the backup…");
        try
        {
            await _cloud.RestoreAsync(backup, NeedsPassphrase ? Passphrase : null);
            Outcome = RestoreOutcome.Restored;
            RequestClose?.Invoke(this, true);
        }
        catch (PassphraseNeededException)
        {
            NeedsPassphrase = true;
        }
        catch (WrongPassphraseException)
        {
            ErrorMessage = Loc.T("That isn't the passphrase this backup was made with.");
        }
        catch (CloudStorageException ex)
        {
            ErrorMessage = CloudWords.Describe(ex.Problem);
        }
        catch (Exception ex)
        {
            ErrorMessage = Errors.Describe(ex);
        }
        finally
        {
            IsBusy = false;
            BusyText = null;
        }
    }

    /// <summary>Startup only, when no backup will do: set the unreadable data aside and begin again.</summary>
    [RelayCommand]
    private async Task StartEmptyAsync()
    {
        ErrorMessage = null;
        try
        {
            await _backups.SetDatabaseAsideAsync();
            Outcome = RestoreOutcome.StartEmpty;
            RequestClose?.Invoke(this, true);
        }
        catch (Exception ex)
        {
            ErrorMessage = Errors.Describe(ex);
        }
    }

    [RelayCommand]
    private void Cancel() => RequestClose?.Invoke(this, false);
}
