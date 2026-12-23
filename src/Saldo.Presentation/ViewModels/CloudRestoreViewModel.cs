using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Saldo.Core.Cloud;
using Saldo.Core.Formatting;
using Saldo.Presentation.Localization;
using Saldo.Presentation.Services;

namespace Saldo.Presentation.ViewModels;

/// <summary>A backup in the cloud, in the list: when it was made, and how big it is.</summary>
public sealed record CloudBackupRow(CloudBackup Backup, string When, string Size)
{
    public override string ToString() => When;
}

/// <summary>
/// Restore from the cloud: the backups there, newest first. The chosen one is downloaded,
/// decrypted and checked, then put in place the way a local backup is (what is in Saldo now is set
/// aside first), and Saldo restarts. On a new device this is how the data arrives. A backup made
/// with another passphrase (an earlier one) asks for that one.
/// </summary>
public partial class CloudRestoreViewModel(CloudBackupService cloud, IValueFormatter formatter) : ObservableObject, IClosableDialog
{
    public event EventHandler<bool>? RequestClose;

    public ObservableCollection<CloudBackupRow> Backups { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RestoreCommand))]
    private CloudBackupRow? _selected;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsNone))]
    private bool _hasBackups;

    /// <summary>The list has been asked for and has come (or failed).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsNone))]
    private bool _isLoaded;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsNone))]
    private string? _errorMessage;

    /// <summary>The cloud was reached and holds no backup.</summary>
    public bool ShowsNone => IsLoaded && !HasBackups && ErrorMessage is null;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RestoreCommand))]
    private bool _isBusy;

    [ObservableProperty]
    private string? _busyText;

    /// <summary>The chosen backup was made with another passphrase than this device's: it is asked for.</summary>
    [ObservableProperty]
    private bool _needsPassphrase;

    [ObservableProperty]
    private string _passphrase = string.Empty;

    public bool Restored { get; private set; }

    public async Task LoadAsync()
    {
        ErrorMessage = null;
        IsBusy = true;
        BusyText = Loc.T("Looking in your cloud folder…");
        try
        {
            var backups = await cloud.ListBackupsAsync();
            Backups.Clear();
            foreach (var backup in backups)
            {
                var local = backup.CreatedUtc.ToLocalTime();
                Backups.Add(new CloudBackupRow(
                    backup,
                    $"{formatter.FormatMediumDate(DateOnly.FromDateTime(local))}, {local.ToString("HH:mm", CultureInfo.InvariantCulture)}",
                    DescribeSize(backup.File.Size)));
            }

            HasBackups = Backups.Count > 0;
            Selected = Backups.FirstOrDefault();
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
            IsLoaded = true;
        }
    }

    partial void OnSelectedChanged(CloudBackupRow? value)
    {
        // Another backup may well be on this device's passphrase.
        NeedsPassphrase = false;
        Passphrase = string.Empty;
        ErrorMessage = null;
    }

    private string DescribeSize(long bytes) => bytes < 1024 * 1024
        ? $"{formatter.FormatNumber(Math.Max(bytes / 1024m, 1m), 0)} kB"
        : $"{formatter.FormatNumber(bytes / (1024m * 1024m), 1)} MB";

    private bool CanRestore() => Selected is not null && !IsBusy;

    [RelayCommand(CanExecute = nameof(CanRestore))]
    private async Task RestoreAsync()
    {
        if (Selected is not { } row)
        {
            return;
        }

        ErrorMessage = null;
        IsBusy = true;
        BusyText = Loc.T("Downloading and checking the backup…");
        try
        {
            await cloud.RestoreAsync(row.Backup, NeedsPassphrase ? Passphrase : null);
            Restored = true;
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

    [RelayCommand]
    private void Cancel() => RequestClose?.Invoke(this, false);
}
