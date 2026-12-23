using Saldo.Core.Cloud;
using Saldo.Core.Diagnostics;
using Saldo.Core.Services;
using Saldo.Core.Tests.TestSupport;
using Saldo.Core.Transfer;
using Saldo.Presentation.Services;
using Saldo.Presentation.Tests.TestSupport;
using Saldo.Presentation.ViewModels;

namespace Saldo.Presentation.Tests;

/// <summary>
/// Settings → Data (0.5.0, feedback-2026-11-23 item 1): one Back up now for this device and Google
/// Drive, to both or to either, remembered on this device; and one restore list holding both
/// places' backups. The folder storage stands in for Drive, as in <see cref="CloudBackupViewModelTests"/>.
/// </summary>
public sealed class DataTabViewModelTests : ViewModelTest
{
    private const string Passphrase = "my long passphrase";

    private readonly string _cloudRoot;
    private readonly FlakyStorage _storage;
    private readonly TestConnector _connector;
    private readonly CloudBackupService _service;

    public DataTabViewModelTests()
    {
        _cloudRoot = Path.Combine(Db.TempDirectory, "test-cloud");
        Directory.CreateDirectory(_cloudRoot);
        _storage = new FlakyStorage(new FolderCloudStorage(_cloudRoot));
        _connector = new TestConnector(_storage, "someone@example.com") { IsSignedIn = false };
        var log = new ListLog();
        _service = new CloudBackupService(_connector, Db.Backups, new SecretStore(Path.Combine(Db.Paths.DataDirectory, "Keys"), new TestProtector(), log), Db.Paths, Clock, log)
        {
            KeyIterations = 2_000,
        };
    }

    private StartupState Startup { get; } = new();

    private async Task<SettingsViewModel> PageAsync(bool withCloud = true)
    {
        var cloud = withCloud ? new CloudBackupViewModel(_service, Dialogs, Platform, Format, Db.Settings) : null;
        var page = new SettingsViewModel(
            new FormatSettingsService(Db.Settings), Format, Db.Settings, Db.Backups, Dialogs, Platform, Theme,
            Db.Paths, Startup, NullLog.Instance, Clock, new CategoryManagementViewModel(Db.Categories),
            cloud: cloud);
        await page.ActivateAsync();
        return page;
    }

    /// <summary>Google Drive signed in, with its passphrase on this device: what makes Back up now offer the choice.</summary>
    private async Task ConnectAsync()
    {
        await _service.SignInAsync();
        await _service.SetPassphraseAsync(Passphrase);
    }

    /// <summary>The backups in the cloud folder, read from the folder itself: signed out, the service can't list them.</summary>
    private async Task<int> CloudBackupsAsync() =>
        (await new FolderCloudStorage(_cloudRoot).ListAsync()).Count(f => CloudBackupService.ParseBackupName(f.Name) is not null);

    private async Task<int> BackupsHereAsync() => (await Db.Backups.ListBackupsAsync()).Count(b => b.Kind == BackupKind.Manual);

    // ---- where Back up now goes -------------------------------------------------------------------

    [Fact]
    public async Task WithTheCloudConnected_TheChoiceIsOffered_AndBothIsTheDefault()
    {
        await ConnectAsync();
        var page = await PageAsync();

        Assert.True(page.OffersDestination);
        Assert.Equal(BackupDestination.Both, page.Destination);
    }

    [Fact]
    public async Task Both_BacksUpHere_AndToTheCloud()
    {
        await EntryAsync(await CategoryAsync("Groceries"), 12.5m);
        await ConnectAsync();
        var page = await PageAsync();

        await page.BackUpNowCommand.ExecuteAsync(null);

        Assert.Equal(1, await BackupsHereAsync());
        Assert.Equal(1, await CloudBackupsAsync());
        Assert.Equal("Backed up on this device and to Google Drive.", page.BackupDone);
        Assert.Null(page.BackupProblem);
        Assert.EndsWith("1 backup kept.", page.BackupStatus, StringComparison.Ordinal);
        Assert.EndsWith("1 backup kept.", page.Cloud!.StatusText, StringComparison.Ordinal);

        // Said once, under the one button: the cloud's section doesn't say it again.
        Assert.Null(page.Cloud.DoneText);
    }

    [Fact]
    public async Task ThisDeviceOnly_LeavesTheCloudAlone()
    {
        await ConnectAsync();
        var page = await PageAsync();
        page.Destination = BackupDestination.Device;

        await page.BackUpNowCommand.ExecuteAsync(null);

        Assert.Equal(1, await BackupsHereAsync());
        Assert.Equal(0, await CloudBackupsAsync());
        Assert.Equal("Backed up on this device.", page.BackupDone);
    }

    [Fact]
    public async Task TheCloudOnly_MakesNoBackupHere()
    {
        await ConnectAsync();
        var page = await PageAsync();
        page.Destination = BackupDestination.Cloud;

        await page.BackUpNowCommand.ExecuteAsync(null);

        Assert.Equal(0, await BackupsHereAsync());
        Assert.Equal(1, await CloudBackupsAsync());
        Assert.Equal("Backed up to Google Drive.", page.BackupDone);
        Assert.Null(page.BackupProblem);
    }

    [Fact]
    public async Task WithTheCloudSignedOut_NothingIsOffered_AndBackUpNowBacksUpHere_WhateverWasChosen()
    {
        await Db.Settings.SetAsync(SettingKeys.BackupDestination, nameof(BackupDestination.Cloud));
        var page = await PageAsync();

        Assert.False(page.OffersDestination);
        Assert.Equal(CloudStep.SignedOut, page.Cloud!.Step);

        await page.BackUpNowCommand.ExecuteAsync(null);

        Assert.Equal(1, await BackupsHereAsync());
        Assert.Equal(0, await CloudBackupsAsync());
        Assert.Equal("Backed up.", page.BackupDone);
        Assert.Null(page.BackupProblem);
    }

    [Fact]
    public async Task SignedIn_ButWithoutAPassphraseHere_NothingIsOfferedYet()
    {
        await _service.SignInAsync();
        var page = await PageAsync();

        Assert.Equal(CloudStep.NeedsPassphrase, page.Cloud!.Step);
        Assert.False(page.OffersDestination);

        await page.BackUpNowCommand.ExecuteAsync(null);

        Assert.Equal(1, await BackupsHereAsync());
        Assert.Equal(0, await CloudBackupsAsync());
    }

    [Fact]
    public async Task InABuildWithoutGoogleDrive_BackUpNowBacksUpHere_AsAlways()
    {
        var unavailable = new CloudBackupService(new UnavailableCloudConnector(), Db.Backups,
            new SecretStore(Path.Combine(Db.Paths.DataDirectory, "Keys"), new TestProtector()), Db.Paths, Clock, NullLog.Instance);
        var page = new SettingsViewModel(
            new FormatSettingsService(Db.Settings), Format, Db.Settings, Db.Backups, Dialogs, Platform, Theme,
            Db.Paths, Startup, NullLog.Instance, Clock, new CategoryManagementViewModel(Db.Categories),
            cloud: new CloudBackupViewModel(unavailable, Dialogs, Platform, Format, Db.Settings));
        await page.ActivateAsync();

        Assert.Equal(CloudStep.Unavailable, page.Cloud!.Step);
        Assert.False(page.OffersDestination);

        await page.BackUpNowCommand.ExecuteAsync(null);

        Assert.Equal("Backed up.", page.BackupDone);
        Assert.Equal(1, await BackupsHereAsync());
    }

    [Fact]
    public async Task SigningIn_OffersTheChoice_WithoutTheTabBeingOpenedAgain()
    {
        var page = await PageAsync();
        var announced = new List<string?>();
        page.PropertyChanged += (_, e) => announced.Add(e.PropertyName);
        Assert.False(page.OffersDestination);

        await ConnectAsync();

        // The cloud says it changed from whichever thread it was on; the card follows on the UI's.
        await Until.TrueAsync(page, () => page.OffersDestination, "the choice to be offered");
        Assert.Contains(nameof(SettingsViewModel.OffersDestination), announced);
    }

    // ---- when one place fails --------------------------------------------------------------------

    [Fact]
    public async Task WhenTheCloudFails_TheBackupHereIsStillMade_AndBothAreSaid()
    {
        await ConnectAsync();
        var page = await PageAsync();
        _storage.FailEverything = CloudProblem.Offline;

        await page.BackUpNowCommand.ExecuteAsync(null);

        Assert.Equal(1, await BackupsHereAsync());
        Assert.Equal("Backed up on this device.", page.BackupDone);
        Assert.Equal("Not backed up to Google Drive: there is no connection. Try again when you are online.", page.BackupProblem);

        // The cloud's own section says it too, quietly, as the daily backup's failures are said.
        Assert.Equal("The last backup didn't go up: no connection. Saldo tries again later.", page.Cloud!.IssueText);
        Assert.Empty(Dialogs.Messages);
    }

    [Fact]
    public async Task WhenTheCloudOnlyFails_NothingIsMade_AndWhyIsSaid()
    {
        await ConnectAsync();
        var page = await PageAsync();
        page.Destination = BackupDestination.Cloud;
        _storage.FailWrites = CloudProblem.Full;

        await page.BackUpNowCommand.ExecuteAsync(null);

        Assert.Equal(0, await BackupsHereAsync());
        Assert.Null(page.BackupDone);
        Assert.Equal("Not backed up to Google Drive: your cloud storage is full.", page.BackupProblem);
    }

    [Fact]
    public async Task AWithdrawnSignIn_SaysToSignInAgain()
    {
        await ConnectAsync();
        var page = await PageAsync();
        _storage.FailEverything = CloudProblem.NotSignedIn;

        await page.BackUpNowCommand.ExecuteAsync(null);

        Assert.Equal("Not backed up to Google Drive: sign in again first.", page.BackupProblem);
        Assert.True(page.Cloud!.IssueNeedsAction);
    }

    [Fact]
    public async Task WhenThisDeviceFails_TheCloudStillGetsItsBackup_AndBothAreSaid()
    {
        await ConnectAsync();
        var page = await PageAsync();

        // A file where the backups folder should be: no backup can be made here.
        if (Directory.Exists(Db.Paths.BackupsDirectory))
        {
            Directory.Delete(Db.Paths.BackupsDirectory, recursive: true);
        }

        await File.WriteAllTextAsync(Db.Paths.BackupsDirectory, "in the way");

        await page.BackUpNowCommand.ExecuteAsync(null);

        Assert.Equal(1, await CloudBackupsAsync());
        Assert.Equal("Backed up to Google Drive.", page.BackupDone);
        Assert.NotNull(page.BackupProblem);
        Assert.DoesNotContain("Google Drive", page.BackupProblem, StringComparison.Ordinal);
    }

    // ---- what is remembered ----------------------------------------------------------------------

    [Fact]
    public async Task TheChoice_IsRemembered_AndShownOnTheNextVisit()
    {
        await ConnectAsync();
        var page = await PageAsync();

        page.Destination = BackupDestination.Device;
        Assert.Equal("Device", await StoredChoiceAsync("Device"));

        page.Destination = BackupDestination.Both;
        await page.ActivateAsync();
        Assert.Equal("Both", await StoredChoiceAsync("Both"));

        await Db.Settings.SetAsync(SettingKeys.BackupDestination, "Cloud");
        var again = await PageAsync();
        Assert.Equal(BackupDestination.Cloud, again.Destination);
    }

    /// <summary>The setting as stored, once it says <paramref name="expected"/> or a few seconds have passed: it is saved without being awaited.</summary>
    private async Task<string?> StoredChoiceAsync(string expected)
    {
        string? stored = null;
        for (var tries = 0; tries < 100 && stored != expected; tries++)
        {
            stored = await Db.Settings.GetAsync(SettingKeys.BackupDestination);
            if (stored != expected)
            {
                await Task.Delay(50);
            }
        }

        return stored;
    }

    [Fact]
    public async Task OpeningTheTab_DoesNotCountAsAChoice()
    {
        await ConnectAsync();
        await PageAsync();

        Assert.Null(await Db.Settings.GetAsync(SettingKeys.BackupDestination));
    }

    [Theory]
    [InlineData("Somewhere")]
    [InlineData("7")]
    [InlineData("")]
    public async Task AStoredChoiceSaldoDoesNotKnow_IsBoth(string stored)
    {
        await ConnectAsync();
        await Db.Settings.SetAsync(SettingKeys.BackupDestination, stored);

        var page = await PageAsync();

        Assert.Equal(BackupDestination.Both, page.Destination);
    }

    [Fact]
    public void TheChoice_StaysOnThisDevice_AndIsNeverExported() =>
        Assert.False(SaldoExport.SettingIsCarried(SettingKeys.BackupDestination));

    [Fact]
    public void TheDataTab_SitsBetweenCategoriesAndHelp() =>
        Assert.Equal([SettingsTab.General, SettingsTab.Categories, SettingsTab.Data, SettingsTab.Help], Enum.GetValues<SettingsTab>());

    // ---- one restore list ------------------------------------------------------------------------

    /// <summary>The user opens Restore and looks at the list; then <paramref name="act"/> does what they do.</summary>
    private void AnswerRestore(Func<RestoreBackupViewModel, Task>? act, List<RestoreBackupViewModel> seen)
    {
        Dialogs.OnShow = async dialog =>
        {
            var restore = Assert.IsType<RestoreBackupViewModel>(dialog);
            var closedWith = false;
            restore.RequestClose += (_, ok) => closedWith = ok;
            await restore.LoadAsync();
            seen.Add(restore);
            if (act is not null)
            {
                await act(restore);
            }

            return closedWith;
        };
    }

    /// <summary>One backup here at 09:00, one in the cloud at 10:00, and one here at 11:00.</summary>
    private async Task ThreeBackupsAsync()
    {
        await EntryAsync(await CategoryAsync("Groceries"), 12.5m);
        await ConnectAsync();
        var day = Today.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        Clock.UtcNow = day.AddHours(9);
        await Db.Backups.CreateBackupAsync(BackupKind.Manual);
        Clock.UtcNow = day.AddHours(10);
        Assert.Equal(CloudBackupOutcome.Uploaded, await _service.BackUpAsync(force: true));
        Clock.UtcNow = day.AddHours(11);
        await Db.Backups.CreateBackupAsync(BackupKind.Daily);
    }

    [Fact]
    public async Task WithTheCloudConnected_OneListHoldsBothPlaces_NewestFirst_EachSayingWhereItIs()
    {
        await ThreeBackupsAsync();
        var page = await PageAsync();
        var seen = new List<RestoreBackupViewModel>();
        AnswerRestore(null, seen);

        await page.RestoreBackupCommand.ExecuteAsync(null);

        var dialog = Assert.Single(seen);
        Assert.True(dialog.IncludesCloud);
        Assert.Equal(
            ["This device · Daily backup", "Google Drive", "This device · Made by you"],
            dialog.Backups.Select(b => b.Detail));
        Assert.Equal([false, true, false], dialog.Backups.Select(b => b.InCloud));
        Assert.Same(dialog.Backups[0], dialog.Selected);
        Assert.Null(dialog.CloudNote);
        Assert.Null(dialog.BusyText);
        Assert.Contains("on this device or in Google Drive", dialog.Explanation, StringComparison.Ordinal);
        Assert.Equal(0, Platform.Restarts);
    }

    [Fact]
    public async Task RestoringACloudBackupFromTheList_PutsItBack_AndRestartsSaldo()
    {
        await ThreeBackupsAsync();
        await EntryAsync(await CategoryAsync("Rent"), 900m);
        var page = await PageAsync();
        var seen = new List<RestoreBackupViewModel>();
        AnswerRestore(async dialog =>
        {
            dialog.Selected = dialog.Backups.Single(b => b.InCloud);
            await dialog.RestoreSelectedCommand.ExecuteAsync(null);
        }, seen);

        await page.RestoreBackupCommand.ExecuteAsync(null);

        Assert.Equal(RestoreOutcome.Restored, Assert.Single(seen).Outcome);
        Assert.Equal(1, Platform.Restarts);
        Assert.Single(await Db.Entries.GetEntriesAsync(DateOnly.MinValue, DateOnly.MaxValue));
        Assert.Contains(await Db.Backups.ListBackupsAsync(), b => b.Kind == BackupKind.BeforeRestore);
    }

    [Fact]
    public async Task RestoringABackupHereFromTheList_WorksAsBefore()
    {
        await ThreeBackupsAsync();
        await EntryAsync(await CategoryAsync("Rent"), 900m);
        var page = await PageAsync();
        var seen = new List<RestoreBackupViewModel>();
        AnswerRestore(dialog => dialog.RestoreSelectedCommand.ExecuteAsync(null), seen);

        await page.RestoreBackupCommand.ExecuteAsync(null);

        Assert.Equal(RestoreOutcome.Restored, Assert.Single(seen).Outcome);
        Assert.Equal(1, Platform.Restarts);
        Assert.Single(await Db.Entries.GetEntriesAsync(DateOnly.MinValue, DateOnly.MaxValue));
    }

    [Fact]
    public async Task ACloudBackupMadeWithAnotherPassphrase_AsksForIt_InTheOneList()
    {
        await ThreeBackupsAsync();

        // Forgotten and replaced here: the backup in the cloud is on the old passphrase.
        await _service.StartOverAsync("a brand new passphrase");
        var page = await PageAsync();
        var seen = new List<RestoreBackupViewModel>();
        AnswerRestore(async dialog =>
        {
            dialog.Selected = dialog.Backups.Single(b => b.InCloud);
            await dialog.RestoreSelectedCommand.ExecuteAsync(null);
            Assert.True(dialog.NeedsPassphrase);
            Assert.Equal(RestoreOutcome.Cancelled, dialog.Outcome);

            dialog.Passphrase = "not it at all";
            await dialog.RestoreSelectedCommand.ExecuteAsync(null);
            Assert.Equal("That isn't the passphrase this backup was made with.", dialog.ErrorMessage);

            dialog.Passphrase = Passphrase;
            await dialog.RestoreSelectedCommand.ExecuteAsync(null);
        }, seen);

        await page.RestoreBackupCommand.ExecuteAsync(null);

        Assert.Equal(RestoreOutcome.Restored, Assert.Single(seen).Outcome);
        Assert.Equal(1, Platform.Restarts);
    }

    [Fact]
    public async Task WhenTheCloudCantBeListed_ThisDevicesBackupsAreStillOffered()
    {
        await ThreeBackupsAsync();
        var page = await PageAsync();
        _storage.FailEverything = CloudProblem.Offline;
        var seen = new List<RestoreBackupViewModel>();
        AnswerRestore(null, seen);

        await page.RestoreBackupCommand.ExecuteAsync(null);

        var dialog = Assert.Single(seen);
        Assert.Equal(2, dialog.Backups.Count);
        Assert.DoesNotContain(dialog.Backups, b => b.InCloud);
        Assert.True(dialog.RestoreSelectedCommand.CanExecute(null));
        Assert.Equal(
            "The backups in Google Drive can't be listed just now. Saldo can't reach the cloud just now. Check the connection and try again.",
            dialog.CloudNote);
    }

    [Fact]
    public async Task WithoutTheCloud_TheListIsThisDevicesOwn_AsBefore()
    {
        await Db.Backups.CreateBackupAsync(BackupKind.Manual);
        var page = await PageAsync();
        var seen = new List<RestoreBackupViewModel>();
        AnswerRestore(null, seen);

        await page.RestoreBackupCommand.ExecuteAsync(null);

        var dialog = Assert.Single(seen);
        Assert.False(dialog.IncludesCloud);
        Assert.Equal("Made by you", Assert.Single(dialog.Backups).Detail);
        Assert.Equal("Choose the backup to go back to. What is in Saldo now is set aside as a backup first, so you can come back to it. Saldo then restarts.", dialog.Explanation);
    }

    [Fact]
    public async Task AtStartup_TheCloudIsNeverListed()
    {
        await ConnectAsync();
        var dialog = new RestoreBackupViewModel(Db.Backups, Platform, Format, "Saldo could not read its data.", _service, "Google Drive");

        await dialog.LoadAsync();

        Assert.False(dialog.IncludesCloud);
        Assert.DoesNotContain(dialog.Backups, b => b.InCloud);
    }
}
