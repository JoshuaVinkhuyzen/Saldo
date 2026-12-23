using Saldo.Core.Cloud;
using Saldo.Core.Cloud.WebDav;
using Saldo.Core.Diagnostics;
using Saldo.Core.Feedback;
using Saldo.Core.Services;
using Saldo.Core.Tests.TestSupport;
using Saldo.Presentation.Services;
using Saldo.Presentation.Tests.TestSupport;
using Saldo.Presentation.ViewModels;

namespace Saldo.Presentation.Tests;

/// <summary>
/// Settings → General → Google Drive, driven as the user would, with the folder storage standing in
/// for Drive: sign in, choose a passphrase, back up, restore, a wrong passphrase, a forgotten one,
/// no connection, and signing out. The dialogs are answered through the fake dialog service.
/// </summary>
public sealed class CloudBackupViewModelTests : ViewModelTest
{
    private const string Passphrase = "my long passphrase";

    private readonly string _cloudRoot;
    private readonly FlakyStorage _storage;
    private readonly TestConnector _connector;
    private readonly ListLog _log = new();

    public CloudBackupViewModelTests()
    {
        // Inside the test's own folder, which goes when the test does.
        _cloudRoot = Path.Combine(Db.TempDirectory, "test-cloud");
        Directory.CreateDirectory(_cloudRoot);
        _storage = new FlakyStorage(new FolderCloudStorage(_cloudRoot));
        _connector = new TestConnector(_storage, "someone@example.com") { IsSignedIn = false };
        Service = NewService(_connector);
    }

    private CloudBackupService Service { get; }

    private CloudBackupService NewService(ICloudConnector connector) =>
        new(connector, Db.Backups, new SecretStore(Path.Combine(Db.Paths.DataDirectory, "Keys"), new TestProtector(), _log), Db.Paths, Clock, _log)
        {
            KeyIterations = 2_000,
        };

    private CloudBackupViewModel Card(CloudBackupService? service = null) => new(service ?? Service, Dialogs, Platform, Format, Db.Settings);

    /// <summary>"The user" types into each dialog as it comes up, and presses its main button.</summary>
    private void Answer(string passphrase = Passphrase, bool understood = true, Action<CloudPassphraseViewModel>? first = null)
    {
        Dialogs.OnShow = async dialog =>
        {
            var closedWith = false;
            dialog.RequestClose += (_, ok) => closedWith = ok;
            switch (dialog)
            {
                case CloudPassphraseViewModel asked:
                    first?.Invoke(asked);
                    asked.Passphrase = passphrase;
                    asked.Repeat = passphrase;
                    asked.Understood = understood;
                    if (asked.ConfirmCommand.CanExecute(null))
                    {
                        await asked.ConfirmCommand.ExecuteAsync(null);
                    }

                    break;
                case CloudRestoreViewModel restore:
                    await restore.LoadAsync();
                    await restore.RestoreCommand.ExecuteAsync(null);
                    if (restore.NeedsPassphrase)
                    {
                        restore.Passphrase = passphrase;
                        await restore.RestoreCommand.ExecuteAsync(null);
                    }

                    break;
            }

            return closedWith;
        };
    }

    private async Task<CloudBackupViewModel> ReadyAsync()
    {
        await EntryAsync(await CategoryAsync("Groceries"), 12.5m);
        var card = Card();
        Answer();
        await card.SignInCommand.ExecuteAsync(null);
        return card;
    }

    [Fact]
    public void ABuildWithoutGoogleDrive_SaysSo_AndOffersNothing()
    {
        var card = Card(NewService(new UnavailableCloudConnector()));

        Assert.Equal(CloudStep.Unavailable, card.Step);
        Assert.Equal("Google Drive isn't set up in this build of Saldo.", card.StatusText);
        Assert.False(card.IsSignedOut);
        Assert.False(card.IsConnected);
    }

    private CloudBackupViewModel CardWithVote(FakeHttpHandler http) => new(Service, Dialogs, Platform, Format, Db.Settings,
        oneDrive: new OneDriveVote(new HttpClient(http), new Uri("https://relay.example/"), Db.Settings, _log));

    [Fact]
    public async Task AskForOneDrive_IsOfferedOnce_AndSaysItWasCounted()
    {
        var http = FakeHttpHandler.Replying("{}");
        var card = CardWithVote(http);
        await card.LoadAsync();
        Assert.True(card.OffersOneDriveVote);
        Assert.StartsWith("OneDrive isn't possible yet.", card.OneDriveText);

        await card.AskForOneDriveCommand.ExecuteAsync(null);
        await card.AskForOneDriveCommand.ExecuteAsync(null);

        Assert.Single(http.Requests);
        Assert.False(card.OffersOneDriveVote);
        Assert.Equal("You asked for OneDrive. Your vote is counted.", card.OneDriveText);

        var later = CardWithVote(http);
        await later.LoadAsync();
        Assert.False(later.OffersOneDriveVote);
        Assert.True(later.ShowsOneDriveVote);
    }

    [Fact]
    public async Task AskForOneDrive_Offline_SaysSo_AndStaysOffered()
    {
        var card = CardWithVote(FakeHttpHandler.Offline());
        await card.LoadAsync();

        await card.AskForOneDriveCommand.ExecuteAsync(null);

        Assert.True(card.OffersOneDriveVote);
        Assert.Equal("Your vote was not sent: there is no connection. Try again when you are online.", card.OneDriveText);
    }

    [Fact]
    public async Task WithoutARelay_OrOnceConnected_OneDriveIsNotMentioned()
    {
        Assert.False(Card().ShowsOneDriveVote);

        var card = CardWithVote(FakeHttpHandler.Offline());
        Assert.True(card.ShowsOneDriveVote);
        Answer();
        await card.SignInCommand.ExecuteAsync(null);
        Assert.True(card.IsReady);
        Assert.False(card.ShowsOneDriveVote);
    }

    [Fact]
    public async Task NotSignedIn_SaysSo_AndRemembersTheAnswerFromTheSetup()
    {
        var card = Card();
        await card.LoadAsync();
        Assert.Equal(CloudStep.SignedOut, card.Step);
        Assert.Equal("Not connected.", card.StatusText);
        Assert.Equal("Sign in with Google", card.SignInText);

        await Db.Settings.SetAsync(SettingKeys.GoogleDriveWanted, true);
        await card.LoadAsync();
        Assert.Equal("Not connected. You asked for this in the setup: sign in to start.", card.StatusText);
    }

    [Fact]
    public async Task SigningIn_GoesOnToAPassphrase_ThenTheFirstBackupGoesUp()
    {
        var card = await ReadyAsync();

        var asked = Assert.IsType<CloudPassphraseViewModel>(Assert.Single(Dialogs.Shown));
        Assert.Equal(PassphraseMode.New, asked.Mode);
        Assert.Equal(CloudStep.Ready, card.Step);
        Assert.Equal("Backed up to the cloud.", card.DoneText);
        Assert.StartsWith("Signed in as someone@example.com. Latest backup in the cloud: ", card.StatusText, StringComparison.Ordinal);
        Assert.EndsWith("1 backup kept.", card.StatusText, StringComparison.Ordinal);
        Assert.Single(await Service.ListBackupsAsync());
    }

    [Fact]
    public async Task ClosingThePassphraseDialog_LeavesTheOneStepToGo()
    {
        var card = Card();
        Dialogs.OnShow = _ => Task.FromResult(false);

        await card.SignInCommand.ExecuteAsync(null);

        Assert.Equal(CloudStep.NeedsPassphrase, card.Step);
        Assert.Equal("Signed in as someone@example.com. One step left: a passphrase to lock your backups with.", card.StatusText);
        Assert.Empty(Directory.GetFiles(_cloudRoot, "*", SearchOption.AllDirectories).Select(Path.GetFileName));
    }

    [Fact]
    public void ANewPassphrase_NeedsTenCharacters_TheSameTwice_AndTheWarningAccepted()
    {
        var dialog = new CloudPassphraseViewModel(Service, PassphraseMode.New);
        Assert.True(dialog.IsNew);
        Assert.Contains("nobody can read your backups", dialog.Warning, StringComparison.Ordinal);

        dialog.Passphrase = "short";
        Assert.Equal("A passphrase needs at least 10 characters.", dialog.Problem);
        Assert.True(dialog.ShowsProblem);

        dialog.Passphrase = Passphrase;
        dialog.Repeat = Passphrase + "!";
        Assert.Equal("The two passphrases are not the same.", dialog.Problem);

        dialog.Repeat = Passphrase;
        Assert.Null(dialog.Problem);
        Assert.False(dialog.ConfirmCommand.CanExecute(null));

        dialog.Understood = true;
        Assert.True(dialog.ConfirmCommand.CanExecute(null));
    }

    [Fact]
    public async Task OnASecondDevice_TheExistingPassphraseIsAskedFor_AndAWrongOneIsSaidPlainly()
    {
        await ReadyAsync();

        // The same cloud, another device: its own data folder, so no key.
        using var other = new SqliteTestDatabase();
        var secondService = new CloudBackupService(new TestConnector(_storage), other.Backups, new SecretStore(Path.Combine(other.Paths.DataDirectory, "Keys"), new TestProtector()), other.Paths, other.Clock, NullLog.Instance);
        var second = new CloudBackupViewModel(secondService, Dialogs, Platform, Format, other.Settings);
        Dialogs.Shown.Clear();
        Answer("not the passphrase");

        await second.SignInCommand.ExecuteAsync(null);

        var asked = Assert.IsType<CloudPassphraseViewModel>(Assert.Single(Dialogs.Shown));
        Assert.Equal(PassphraseMode.Existing, asked.Mode);
        Assert.False(asked.IsNew);
        Assert.Equal("That isn't the passphrase your backups were made with. Check for typing errors, or choose \"I've forgotten it\".", asked.ErrorMessage);
        Assert.Equal(CloudStep.NeedsPassphrase, second.Step);

        Answer();
        await second.SetUpPassphraseCommand.ExecuteAsync(null);
        Assert.Equal(CloudStep.Ready, second.Step);

        // On a device joining a cloud that has backups, the restore list comes next, and nothing
        // of this device's is uploaded over them first.
        Assert.IsType<CloudRestoreViewModel>(Dialogs.Shown[^1]);
        Assert.Single(await secondService.ListBackupsAsync());
    }

    [Fact]
    public async Task IveForgottenIt_LeadsToANewPassphrase_WithThePriceSaid()
    {
        await ReadyAsync();
        using var other = new SqliteTestDatabase();
        var secondService = new CloudBackupService(new TestConnector(_storage), other.Backups, new SecretStore(Path.Combine(other.Paths.DataDirectory, "Keys"), new TestProtector()), other.Paths, other.Clock, NullLog.Instance) { KeyIterations = 2_000 };
        var second = new CloudBackupViewModel(secondService, Dialogs, Platform, Format, other.Settings);
        Answer("a brand new passphrase", first: asked =>
        {
            Assert.True(asked.CanForget);
            asked.ForgotCommand.Execute(null);
            Assert.Equal(PassphraseMode.StartOver, asked.Mode);
            Assert.Contains("can't be read by anyone, Saldo included", asked.Explanation, StringComparison.Ordinal);
            Assert.True(asked.IsNew);
        });

        await second.SignInCommand.ExecuteAsync(null);

        Assert.Equal(CloudStep.Ready, second.Step);

        // The first device now holds a passphrase the cloud no longer has: it says so, and offers the way out.
        await Service.BackUpAsync(force: true);
        var first = Card();
        Assert.Equal("The passphrase was changed on another device. Type the new one here to carry on backing up.", first.IssueText);
        Assert.True(first.IssueNeedsAction);
        Assert.Equal("Type the new passphrase…", first.FixIssueText);
    }

    [Fact]
    public async Task NoConnection_IsSaidQuietly_WithNothingToDo_AndNoDialog()
    {
        var card = await ReadyAsync();
        Dialogs.Shown.Clear();
        _storage.FailEverything = CloudProblem.Offline;

        await card.BackUpNowCommand.ExecuteAsync(null);

        Assert.Equal("The last backup didn't go up: no connection. Saldo tries again later.", card.IssueText);
        Assert.False(card.IssueNeedsAction);
        Assert.Null(card.DoneText);
        Assert.Empty(Dialogs.Shown);
        Assert.Empty(Dialogs.Messages);
        Assert.Equal(CloudStep.Ready, card.Step);
    }

    [Fact]
    public async Task AWithdrawnSignIn_AsksToSignInAgain()
    {
        var card = await ReadyAsync();
        _storage.FailEverything = CloudProblem.NotSignedIn;

        await card.BackUpNowCommand.ExecuteAsync(null);

        Assert.True(card.IssueNeedsAction);
        Assert.Equal("Sign in again", card.FixIssueText);

        _storage.FailEverything = null;
        await card.FixIssueCommand.ExecuteAsync(null);
        Assert.Null(card.IssueText);
        Assert.Equal(CloudStep.Ready, card.Step);
    }

    [Fact]
    public async Task RestoringFromTheCloud_PutsTheBackupBack_AndRestartsSaldo()
    {
        var card = await ReadyAsync();
        await EntryAsync(await CategoryAsync("Rent"), 900m);

        await card.RestoreCommand.ExecuteAsync(null);

        Assert.Equal(1, Platform.Restarts);
        Assert.Single(await Db.Entries.GetEntriesAsync(DateOnly.MinValue, DateOnly.MaxValue));
        Assert.Contains(await Db.Backups.ListBackupsAsync(), b => b.Kind == BackupKind.BeforeRestore);
    }

    [Fact]
    public async Task ABackupFromAnEarlierPassphrase_AsksForThatOne()
    {
        await ReadyAsync();

        // Forgotten, then remembered: a new passphrase here, and the old backup still in the cloud.
        await Service.StartOverAsync("the second passphrase");
        var restore = new CloudRestoreViewModel(Service, Format);
        await restore.LoadAsync();
        var row = Assert.Single(restore.Backups);
        Assert.Matches(@"^\d{4}-\d{2}-\d{2}|^\d", row.When);

        await restore.RestoreCommand.ExecuteAsync(null);
        Assert.True(restore.NeedsPassphrase);
        Assert.False(restore.Restored);

        restore.Passphrase = "the wrong one entirely";
        await restore.RestoreCommand.ExecuteAsync(null);
        Assert.Equal("That isn't the passphrase this backup was made with.", restore.ErrorMessage);

        restore.Passphrase = Passphrase;
        await restore.RestoreCommand.ExecuteAsync(null);
        Assert.True(restore.Restored);
    }

    [Fact]
    public async Task TheRestoreList_SaysWhenTheCloudCantBeReached_OrIsEmpty()
    {
        var card = await ReadyAsync();
        var restore = new CloudRestoreViewModel(Service, Format);

        _storage.FailEverything = CloudProblem.Offline;
        await restore.LoadAsync();
        Assert.Equal("Saldo can't reach the cloud just now. Check the connection and try again.", restore.ErrorMessage);
        Assert.False(restore.ShowsNone);

        _storage.FailEverything = null;
        foreach (var backup in await Service.ListBackupsAsync())
        {
            await _storage.DeleteAsync(backup.Name);
        }

        await restore.LoadAsync();
        Assert.True(restore.ShowsNone);
        Assert.False(restore.RestoreCommand.CanExecute(null));
    }

    [Fact]
    public async Task ChangingThePassphrase_SaysItWasChanged()
    {
        var card = await ReadyAsync();
        Answer("a changed passphrase");

        await card.ChangePassphraseCommand.ExecuteAsync(null);

        var asked = Assert.IsType<CloudPassphraseViewModel>(Dialogs.Shown[^1]);
        Assert.Equal(PassphraseMode.Change, asked.Mode);
        Assert.Equal("The passphrase was changed.", card.DoneText);
        await Service.RestoreAsync((await Service.ListBackupsAsync())[0]);
    }

    [Fact]
    public async Task SigningOut_IsAsked_AndLeavesTheCloudsBackups()
    {
        var card = await ReadyAsync();

        Dialogs.ConfirmAnswer = false;
        await card.SignOutCommand.ExecuteAsync(null);
        Assert.Equal(CloudStep.Ready, card.Step);

        Dialogs.ConfirmAnswer = true;
        _connector.IsSignedIn = true;
        await card.SignOutCommand.ExecuteAsync(null);
        Assert.Equal("Sign out of Google Drive?", Dialogs.Questions[^1].Title);
        Assert.Equal(CloudStep.SignedOut, card.Step);
        Assert.Equal("Signed out.", card.DoneText);
        Assert.NotEmpty(Directory.GetFiles(Path.Combine(_cloudRoot, "Saldo")));
    }

    [Fact]
    public async Task TheSettingsPage_CarriesTheCard_AndLooksAgainOnEachVisit()
    {
        var card = Card();
        var page = new SettingsViewModel(
            new FormatSettingsService(Db.Settings), Format, Db.Settings, Db.Backups, Dialogs, Platform, Theme,
            Db.Paths, new StartupState(), NullLog.Instance, Clock, new CategoryManagementViewModel(Db.Categories), cloud: card);
        await Db.Settings.SetAsync(SettingKeys.GoogleDriveWanted, true);

        await page.ActivateAsync();

        Assert.Same(card, page.Cloud);
        Assert.Equal("Not connected. You asked for this in the setup: sign in to start.", card.StatusText);
    }

    [Fact]
    public void TheTestFolder_NamesItself()
    {
        var folder = NewService(new FolderCloudConnector(new FolderCloudStorage(_cloudRoot)));

        var card = Card(folder);

        Assert.True(card.IsTestFolder);
        Assert.Equal("Test folder, in place of Google Drive", card.Title);
        Assert.Equal("Use the test folder", card.SignInText);
    }

    [Fact]
    public async Task TheTimer_BacksUpOnlyWhenDue_AndNeverThrows()
    {
        await ReadyAsync();
        using var timer = new CloudBackupTimer(Service, _log);

        Assert.False(Service.IsDue());
        Clock.UtcNow = Clock.UtcNow.Add(CloudBackupService.DueAfter);
        Assert.True(Service.IsDue());

        // Nothing new: nothing is sent, and the cloud counts as up to date.
        Assert.Equal(CloudBackupOutcome.Unchanged, await Service.BackUpIfDueAsync());
        Assert.False(Service.IsDue());

        await EntryAsync(await CategoryAsync("Rent"), 900m);
        Clock.UtcNow = Clock.UtcNow.Add(CloudBackupService.DueAfter);
        _storage.FailEverything = CloudProblem.Offline;
        Assert.Equal(CloudBackupOutcome.Failed, await Service.BackUpIfDueAsync());
        Assert.True(Service.IsDue());
    }

    // ---- the user's own server (after 0.6.0) --------------------------------------------------------

    private CloudBackupService WithServer(ICloudConnector? first = null)
    {
        var secrets = new SecretStore(Path.Combine(Db.Paths.DataDirectory, "Keys"), new TestProtector(), _log);
        return new CloudBackupService([first ?? _connector, new WebDavConnector(secrets, _log)], Db.Backups, secrets, Db.Paths, Clock, _log) { KeyIterations = 2_000 };
    }

    /// <summary>"The user" fills in the server dialog, then the passphrase that follows.</summary>
    private void AnswerServer(Func<ServerSignInViewModel, Task> fill)
    {
        Answer();
        var passphrase = Dialogs.OnShow!;
        Dialogs.OnShow = async dialog =>
        {
            if (dialog is not ServerSignInViewModel server)
            {
                return await passphrase(dialog);
            }

            var closedWith = false;
            server.RequestClose += (_, ok) => closedWith = ok;
            await fill(server);
            return closedWith;
        };
    }

    [Fact]
    public async Task YourOwnServer_IsConnected_ThenThePassphrase_ThenTheFirstBackup()
    {
        using var server = new FakeWebDavServer();
        await EntryAsync(await CategoryAsync("Groceries"), 12.5m);
        var card = Card(WithServer());
        Assert.True(card.OffersSignIn);
        Assert.True(card.OffersServer);
        Assert.Equal("In your own cloud", card.Title);
        AnswerServer(async dialog =>
        {
            Assert.False(dialog.ConnectCommand.CanExecute(null));
            dialog.Address = server.Address;
            dialog.UserName = FakeWebDavServer.UserName;
            dialog.Password = "wrong";
            Assert.True(dialog.IsUnprotected);
            await dialog.ConnectCommand.ExecuteAsync(null);
            Assert.StartsWith("The server doesn't accept this user name and password.", dialog.ErrorMessage, StringComparison.Ordinal);

            dialog.Password = FakeWebDavServer.Password;
            await dialog.ConnectCommand.ExecuteAsync(null);
        });

        await card.ConnectServerCommand.ExecuteAsync(null);

        Assert.Equal(CloudStep.Ready, card.Step);
        Assert.Equal("Your own server", card.Title);
        Assert.Equal("Your own server", card.ShortName);
        Assert.False(card.OffersServer);
        Assert.StartsWith($"Signed in as anna @ localhost:{server.Port}/dav.", card.StatusText, StringComparison.Ordinal);
        Assert.Contains(server.Paths, path => path.StartsWith("/dav/Saldo/Saldo backup ", StringComparison.Ordinal));

        // The password is changed on the server: said, and put right with only the new one typed.
        server.Accepts = "new one";
        await card.BackUpAsync();
        Assert.Equal("Your server no longer accepts the password. Connect it again to carry on.", card.IssueText);
        Assert.Equal("Connect again…", card.FixIssueText);
        AnswerServer(async dialog =>
        {
            Assert.Equal(server.Address, dialog.Address);
            Assert.Equal(FakeWebDavServer.UserName, dialog.UserName);
            dialog.Password = "new one";
            await dialog.ConnectCommand.ExecuteAsync(null);
        });
        await card.FixIssueCommand.ExecuteAsync(null);
        Assert.Null(card.IssueText);
        Assert.Equal(CloudStep.Ready, card.Step);
    }

    [Fact]
    public void ABuildWithoutGoogleDrive_StillOffersYourOwnServer()
    {
        var card = Card(WithServer(new UnavailableCloudConnector()));

        Assert.Equal(CloudStep.SignedOut, card.Step);
        Assert.False(card.OffersSignIn);
        Assert.True(card.OffersServer);
    }

    [Fact]
    public async Task ClosingTheServerDialog_ChangesNothing()
    {
        var card = Card(WithServer());
        AnswerServer(dialog =>
        {
            dialog.CancelCommand.Execute(null);
            return Task.CompletedTask;
        });

        await card.ConnectServerCommand.ExecuteAsync(null);

        Assert.Equal(CloudStep.SignedOut, card.Step);
        Assert.Null(card.IssueText);
    }
}
