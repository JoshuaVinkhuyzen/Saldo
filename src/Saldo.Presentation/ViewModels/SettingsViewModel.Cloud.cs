namespace Saldo.Presentation.ViewModels;

/// <summary>
/// Settings → Data → Google Drive (0.5.0): the encrypted backup to the cloud. Its own view
/// model (<see cref="CloudBackupViewModel"/>), shown as a section of the Backups card beside this
/// device's; Settings hands it over, asks it to look again on each visit, and uses it for the one
/// Back up now and the one Restore (SettingsViewModel.Backups.cs).
/// </summary>
public partial class SettingsViewModel
{
    /// <summary>The cloud backup card; null where the cloud is not wired in (a test that leaves it out).</summary>
    public CloudBackupViewModel? Cloud { get; }

    private async Task ShowCloudAsync()
    {
        if (Cloud is not null)
        {
            await Cloud.LoadAsync();
        }
    }
}
