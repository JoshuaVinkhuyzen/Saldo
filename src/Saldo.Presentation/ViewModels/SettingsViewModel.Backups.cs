using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Saldo.Core.Cloud;
using Saldo.Core.Services;
using Saldo.Presentation.Localization;
using Saldo.Presentation.Services;

namespace Saldo.Presentation.ViewModels;

/// <summary>Where Settings → Data's Back up now goes, while Google Drive is connected.</summary>
public enum BackupDestination
{
    /// <summary>This device and Google Drive (the default).</summary>
    Both,

    /// <summary>A backup on this device only.</summary>
    Device,

    /// <summary>A backup to Google Drive only.</summary>
    Cloud,
}

/// <summary>
/// Settings → Data → Backups (0.5.0, feedback-2026-11-23 item 1): one card for the backups on this
/// device and in Google Drive, with <b>one Back up now</b> and <b>one Restore</b>.
/// <list type="bullet">
/// <item>While Google Drive is connected (<see cref="OffersDestination"/>), Back up now goes to both,
/// or to one of them, as chosen beside the button; the choice is remembered on this device
/// (<see cref="SettingKeys.BackupDestination"/>). Otherwise it backs up on this device, as before.</item>
/// <item>A failure in one place never stops the other: the backup on this device is made first and
/// stands whatever the cloud does, and each is said.</item>
/// <item>Restore lists this device's backups and the cloud's together, newest first, each marked
/// with where it is (<see cref="RestoreBackupViewModel"/>).</item>
/// </list>
/// The daily backups (here at start-up, the cloud's on its timer) are untouched by any of this.
/// </summary>
public partial class SettingsViewModel
{
    private bool _loadingDestination;

    [ObservableProperty]
    private BackupDestination _destination = BackupDestination.Both;

    /// <summary>The choice of where Back up now goes is offered: Google Drive is connected, with its passphrase here.</summary>
    public bool OffersDestination => Cloud?.IsReady == true;

    private async Task ShowDestinationAsync()
    {
        var stored = await _settings.GetAsync(SettingKeys.BackupDestination);
        _loadingDestination = true;
        try
        {
            Destination = Enum.TryParse<BackupDestination>(stored, out var parsed) && Enum.IsDefined(parsed) ? parsed : BackupDestination.Both;
        }
        finally
        {
            _loadingDestination = false;
        }
    }

    partial void OnDestinationChanged(BackupDestination value)
    {
        if (!_loadingDestination)
        {
            Remember(SettingKeys.BackupDestination, value.ToString());
        }
    }

    [RelayCommand]
    private async Task BackUpNowAsync()
    {
        BackupProblem = BackupDone = null;
        var cloud = OffersDestination ? Cloud : null;
        var toCloud = cloud is not null && Destination != BackupDestination.Device;
        var toDevice = cloud is null || Destination != BackupDestination.Cloud;

        // This device first: it needs nothing but the disk, and stands whatever the cloud does.
        var onDevice = false;
        string? deviceProblem = null;
        if (toDevice)
        {
            try
            {
                await _backups.CreateBackupAsync(BackupKind.Manual);
                _startup.Backup = StartupBackup.Created;
                onDevice = true;
            }
            catch (Exception ex)
            {
                deviceProblem = Errors.Describe(ex);
            }
        }

        // Never throws: what went wrong is the cloud's issue, said in its section and here.
        var inCloud = toCloud && await cloud!.BackUpAsync() == CloudBackupOutcome.Uploaded;

        try
        {
            await ShowBackupsAsync();
        }
        catch (Exception ex)
        {
            deviceProblem ??= Errors.Describe(ex);
        }

        var problems = new List<string>();
        if (deviceProblem is not null)
        {
            problems.Add(deviceProblem);
        }

        if (toCloud && !inCloud)
        {
            problems.Add(cloud!.DescribeFailure());
        }

        if (problems.Count > 0)
        {
            BackupProblem = string.Join(" ", problems);
        }

        BackupDone = (onDevice, inCloud) switch
        {
            // Only one place to back up to: as it always said.
            (true, _) when cloud is null => Loc.T("Backed up."),
            (true, true) => Loc.F("Backed up on this device and to {0}.", cloud!.ShortName),
            (true, false) => Loc.T("Backed up on this device."),
            (false, true) => Loc.F("Backed up to {0}.", cloud!.ShortName),
            _ => null,
        };
    }

    /// <summary>
    /// Choose a backup, on this device or in the cloud, put it in place, and start Saldo again on
    /// it. Either way what is in Saldo now is set aside as a before-restore backup first.
    /// </summary>
    [RelayCommand]
    private async Task RestoreBackupAsync()
    {
        BackupProblem = BackupDone = null;
        try
        {
            var cloud = OffersDestination ? Cloud : null;
            var dialog = new RestoreBackupViewModel(_backups, _platform, _formatter, cloud: cloud?.Service, cloudName: cloud?.ShortName);
            if (await _dialogs.ShowAsync(dialog) && dialog.Outcome == RestoreOutcome.Restored)
            {
                // The restored data is only safe to open from a clean start.
                _platform.Restart();
            }
        }
        catch (Exception ex)
        {
            BackupProblem = Errors.Describe(ex);
        }
    }
}
