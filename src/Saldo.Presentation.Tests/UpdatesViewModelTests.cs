using Microsoft.Extensions.DependencyInjection;
using Saldo.Core.Data;
using Saldo.Core.Diagnostics;
using Saldo.Core.Services;
using Saldo.Core.Tests.TestSupport;
using Saldo.Core.Updates;
using Saldo.Presentation.Localization;
using Saldo.Presentation.Services;
using Saldo.Presentation.Startup;
using Saldo.Presentation.Tests.TestSupport;
using Saldo.Presentation.ViewModels;

namespace Saldo.Presentation.Tests;

/// <summary>
/// The update notice and Settings → Help → Updates (0.5.0). The checker is a fake, or the real one
/// over a fake HTTP handler: nothing here reaches the network. The rules: on start a failure of any
/// kind is silent; by hand every outcome is said; with the switch off nothing is asked at all.
/// </summary>
public sealed class UpdatesViewModelTests : ViewModelTest
{
    private sealed class FakeChecker(UpdateCheckResult? result = null, Exception? throws = null) : IUpdateChecker
    {
        public UpdateCheckResult? Result { get; set; } = result;

        public int Calls { get; private set; }

        public string? AskedAbout { get; private set; }

        public Task<UpdateCheckResult> CheckAsync(string currentVersion, CancellationToken ct = default)
        {
            Calls++;
            AskedAbout = currentVersion;
            return throws is not null ? Task.FromException<UpdateCheckResult>(throws) : Task.FromResult(Result!);
        }
    }

    private static UpdateCheckResult Newer(string version = "0.6.0") =>
        new(UpdateOutcome.Available, version, $"https://github.com/example/Saldo-releases/releases/tag/v{version}");

    private readonly UpdateLog _log = new();

    public UpdatesViewModelTests()
    {
        Loc.SetLanguage("en");
        Platform.Version = "0.5.0";
    }

    private UpdatesViewModel Updates(IUpdateChecker checker) => new(checker, Db.Settings, Platform, _log);

    // ---- on start ------------------------------------------------------------------------------

    [Fact]
    public async Task OnStart_ANewerVersion_ShowsTheNotice()
    {
        var checker = new FakeChecker(Newer());
        var updates = Updates(checker);

        await updates.CheckOnStartAsync();

        Assert.True(updates.IsNoticeVisible);
        Assert.Equal("Saldo 0.6.0 is available", updates.NoticeTitle);
        Assert.Equal("You have version 0.5.0.", updates.NoticeDetail);
        Assert.Equal("0.5.0", checker.AskedAbout);
        Assert.Empty(Dialogs.Messages);
    }

    [Theory]
    [InlineData(UpdateOutcome.UpToDate)]
    [InlineData(UpdateOutcome.NoConnection)]
    [InlineData(UpdateOutcome.Failed)]
    public async Task OnStart_AnythingButANewerVersion_IsCompletelySilent(UpdateOutcome outcome)
    {
        var updates = Updates(new FakeChecker(new UpdateCheckResult(outcome)));

        await updates.CheckOnStartAsync();

        Assert.False(updates.IsNoticeVisible);
        Assert.Null(updates.Status);
        Assert.Empty(Dialogs.Messages);
        Assert.Empty(Dialogs.Questions);
        Assert.Empty(Platform.OpenedUrls);
    }

    [Fact]
    public async Task WhenAStoreUpdatesThisCopy_NothingIsAsked_AndHelpHasNoUpdatesCard()
    {
        Platform.StoreUpdates = true;
        var checker = new FakeChecker(Newer());
        var updates = Updates(checker);

        await updates.CheckOnStartAsync();

        Assert.False(updates.ChecksForUpdates);
        Assert.False(updates.IsNoticeVisible);
        Assert.Equal(0, checker.Calls);
    }

    [Fact]
    public async Task OnStart_ACheckThatThrows_IsSilent_AndLeavesALine()
    {
        var updates = Updates(new FakeChecker(throws: new InvalidOperationException("boom")));

        await updates.CheckOnStartAsync();

        Assert.False(updates.IsNoticeVisible);
        Assert.Empty(Dialogs.Messages);
        Assert.Contains(_log.Lines, line => line.StartsWith("error: Update check on start failed"));
    }

    [Fact]
    public async Task OnStart_WhenOffline_ThroughTheRealChecker_NothingShows()
    {
        var checker = new UpdateChecker(new HttpClient(FakeHttpHandler.Offline()), UpdateSource.Default, _log);
        var updates = Updates(checker);

        await updates.CheckOnStartAsync();

        Assert.False(updates.IsNoticeVisible);
        Assert.Empty(Dialogs.Messages);
        Assert.Contains(_log.Lines, line => line.Contains("no connection"));
    }

    [Fact]
    public async Task OnStart_WithTheSwitchOff_NothingIsAsked()
    {
        await Db.Settings.SetAsync(SettingKeys.CheckForUpdates, false);
        var checker = new FakeChecker(Newer());
        var updates = Updates(checker);

        await updates.CheckOnStartAsync();

        Assert.Equal(0, checker.Calls);
        Assert.False(updates.IsNoticeVisible);
    }

    [Fact]
    public async Task OnStart_WithTheSwitchOff_NoRequestReachesTheNetwork()
    {
        await Db.Settings.SetAsync(SettingKeys.CheckForUpdates, false);
        var handler = FakeHttpHandler.Release("v9.9.9");
        var updates = Updates(new UpdateChecker(new HttpClient(handler), UpdateSource.Default, _log));

        await updates.CheckOnStartAsync();

        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task TheSwitch_IsOnUntilItIsTurnedOff()
    {
        var checker = new FakeChecker(Newer());
        var updates = Updates(checker);

        await updates.LoadAsync();
        await updates.CheckOnStartAsync();

        Assert.True(updates.CheckOnStart);
        Assert.Equal(1, checker.Calls);
    }

    [Fact]
    public async Task OnStart_AsksOnlyOnce()
    {
        var checker = new FakeChecker(new UpdateCheckResult(UpdateOutcome.UpToDate));
        var updates = Updates(checker);

        await updates.CheckOnStartAsync();
        await updates.CheckOnStartAsync();

        Assert.Equal(1, checker.Calls);
    }

    // ---- the notice's buttons ---------------------------------------------------------------------

    [Fact]
    public async Task Download_OpensTheReleasePage_AndTheNoticeGoes()
    {
        var updates = Updates(new FakeChecker(Newer()));
        await updates.CheckOnStartAsync();

        updates.DownloadCommand.Execute(null);

        Assert.Equal(["https://github.com/example/Saldo-releases/releases/tag/v0.6.0"], Platform.OpenedUrls);
        Assert.False(updates.IsNoticeVisible);
    }

    [Fact]
    public async Task Download_WhenNoBrowserOpens_KeepsTheNotice_AndSaysWhereThePageIs()
    {
        Platform.CanOpenUrls = false;
        var updates = Updates(new FakeChecker(Newer()));
        await updates.CheckOnStartAsync();

        updates.DownloadCommand.Execute(null);

        Assert.True(updates.IsNoticeVisible);
        Assert.Contains("https://github.com/example/Saldo-releases/releases/tag/v0.6.0", updates.NoticeDetail);
    }

    [Fact]
    public async Task Later_HidesTheNotice_AndStoresNothing()
    {
        var updates = Updates(new FakeChecker(Newer()));
        await updates.CheckOnStartAsync();

        updates.LaterCommand.Execute(null);

        Assert.False(updates.IsNoticeVisible);
        Assert.Null(await Db.Settings.GetAsync(SettingKeys.SkippedUpdate));
        Assert.Empty(Platform.OpenedUrls);
    }

    [Fact]
    public async Task Later_ComesBackAtTheNextStart()
    {
        var first = Updates(new FakeChecker(Newer()));
        await first.CheckOnStartAsync();
        first.LaterCommand.Execute(null);

        var nextStart = Updates(new FakeChecker(Newer()));
        await nextStart.CheckOnStartAsync();

        Assert.True(nextStart.IsNoticeVisible);
    }

    [Fact]
    public async Task Skip_HidesTheNotice_AndThatVersionIsNotAnnouncedAgain()
    {
        var first = Updates(new FakeChecker(Newer("0.6.0")));
        await first.CheckOnStartAsync();
        await first.SkipVersionCommand.ExecuteAsync(null);
        Assert.False(first.IsNoticeVisible);

        var nextStart = Updates(new FakeChecker(Newer("0.6.0")));
        await nextStart.CheckOnStartAsync();

        Assert.False(nextStart.IsNoticeVisible);
    }

    [Fact]
    public async Task Skip_StillAnnouncesANewerVersion()
    {
        var first = Updates(new FakeChecker(Newer("0.6.0")));
        await first.CheckOnStartAsync();
        await first.SkipVersionCommand.ExecuteAsync(null);

        var nextStart = Updates(new FakeChecker(Newer("0.7.0")));
        await nextStart.CheckOnStartAsync();

        Assert.True(nextStart.IsNoticeVisible);
        Assert.Equal("Saldo 0.7.0 is available", nextStart.NoticeTitle);
    }

    // ---- the switch -----------------------------------------------------------------------------------

    [Fact]
    public async Task TurningTheSwitchOff_IsRemembered()
    {
        var updates = Updates(new FakeChecker(Newer()));
        await updates.LoadAsync();

        updates.CheckOnStart = false;
        await WaitForStoredAsync(false);

        Assert.False(await Db.Settings.GetAsync(SettingKeys.CheckForUpdates, true));
    }

    [Fact]
    public async Task LoadingTheStoredSwitch_IsNotACheckOfItsOwn_AndShowsWhatWasStored()
    {
        await Db.Settings.SetAsync(SettingKeys.CheckForUpdates, false);
        var updates = Updates(new FakeChecker(Newer()));

        await updates.LoadAsync();

        Assert.False(updates.CheckOnStart);
        Assert.Equal("False", await Db.Settings.GetAsync(SettingKeys.CheckForUpdates));
    }

    private async Task WaitForStoredAsync(bool expected)
    {
        for (var i = 0; i < 100 && await Db.Settings.GetAsync(SettingKeys.CheckForUpdates, !expected) != expected; i++)
        {
            await Task.Delay(50);
        }
    }

    // ---- by hand ------------------------------------------------------------------------------------

    [Fact]
    public async Task ByHand_ANewerVersion_IsSaid_WithDownload()
    {
        var updates = Updates(new FakeChecker(Newer()));

        await updates.CheckNowCommand.ExecuteAsync(null);

        Assert.Equal("Saldo 0.6.0 is available. You have version 0.5.0.", updates.Status);
        Assert.True(updates.CanDownload);
        Assert.False(updates.IsNoticeVisible);
    }

    [Fact]
    public async Task ByHand_UpToDate_IsSaid()
    {
        var updates = Updates(new FakeChecker(new UpdateCheckResult(UpdateOutcome.UpToDate)));

        await updates.CheckNowCommand.ExecuteAsync(null);

        Assert.Equal("Saldo is up to date. You have version 0.5.0.", updates.Status);
        Assert.False(updates.CanDownload);
    }

    [Fact]
    public async Task ByHand_NoConnection_IsSaid()
    {
        var updates = Updates(new FakeChecker(new UpdateCheckResult(UpdateOutcome.NoConnection)));

        await updates.CheckNowCommand.ExecuteAsync(null);

        Assert.Equal("Could not reach the internet to check. Try again when you are online.", updates.Status);
        Assert.False(updates.CanDownload);
    }

    [Fact]
    public async Task ByHand_ABadAnswer_IsSaid_AsNotCheckingJustNow()
    {
        var updates = Updates(new FakeChecker(new UpdateCheckResult(UpdateOutcome.Failed)));

        await updates.CheckNowCommand.ExecuteAsync(null);

        Assert.Equal("Could not check for updates just now. The details are in the log.", updates.Status);
    }

    [Fact]
    public async Task ByHand_ACheckThatThrows_IsSaid_NeverShownAsAnException()
    {
        var updates = Updates(new FakeChecker(throws: new InvalidOperationException("secret detail")));

        await updates.CheckNowCommand.ExecuteAsync(null);

        Assert.Equal("Could not check for updates just now. The details are in the log.", updates.Status);
        Assert.DoesNotContain("secret detail", updates.Status);
    }

    [Fact]
    public async Task ByHand_WhenOffline_ThroughTheRealChecker_SaysNoConnection()
    {
        var updates = Updates(new UpdateChecker(new HttpClient(FakeHttpHandler.Offline()), UpdateSource.Default, _log));

        await updates.CheckNowCommand.ExecuteAsync(null);

        Assert.Equal("Could not reach the internet to check. Try again when you are online.", updates.Status);
    }

    [Fact]
    public async Task ByHand_WorksWithTheSwitchOff_AndIgnoresASkippedVersion()
    {
        await Db.Settings.SetAsync(SettingKeys.CheckForUpdates, false);
        await Db.Settings.SetAsync(SettingKeys.SkippedUpdate, "0.6.0");
        var checker = new FakeChecker(Newer("0.6.0"));
        var updates = Updates(checker);

        await updates.CheckNowCommand.ExecuteAsync(null);

        Assert.Equal(1, checker.Calls);
        Assert.True(updates.CanDownload);
    }

    [Fact]
    public async Task ByHand_Download_OpensThePageTheCheckFound()
    {
        var updates = Updates(new FakeChecker(Newer()));
        await updates.CheckNowCommand.ExecuteAsync(null);

        updates.DownloadFoundCommand.Execute(null);

        Assert.Equal(["https://github.com/example/Saldo-releases/releases/tag/v0.6.0"], Platform.OpenedUrls);
    }

    [Fact]
    public async Task ByHand_Download_WhenNoBrowserOpens_SaysWhereThePageIs()
    {
        Platform.CanOpenUrls = false;
        var updates = Updates(new FakeChecker(Newer()));
        await updates.CheckNowCommand.ExecuteAsync(null);

        updates.DownloadFoundCommand.Execute(null);

        Assert.Contains("https://github.com/example/Saldo-releases/releases/tag/v0.6.0", updates.Status);
    }

    [Fact]
    public async Task ByHand_TheAnswerIsForgottenWhenSettingsIsOpenedAgain()
    {
        var updates = Updates(new FakeChecker(Newer()));
        await updates.CheckNowCommand.ExecuteAsync(null);

        await updates.LoadAsync();

        Assert.Null(updates.Status);
        Assert.False(updates.CanDownload);
    }

    [Fact]
    public async Task TheAnswerIsWrittenAgainInANewLanguage()
    {
        var updates = Updates(new FakeChecker(new UpdateCheckResult(UpdateOutcome.UpToDate)));
        await updates.CheckNowCommand.ExecuteAsync(null);

        Loc.SetLanguage("nl");
        try
        {
            Assert.Equal("Saldo is up-to-date. Je hebt versie 0.5.0.", updates.Status);
        }
        finally
        {
            Loc.SetLanguage("en");
        }
    }

    // ---- a copy that installs its own updates (the Windows installer's) -------------------------------

    private sealed class FakeInstaller(UpdateCheckResult result, bool downloads = true) : IUpdateInstaller
    {
        public bool CanInstall { get; init; } = true;

        public int Checks { get; private set; }

        public int Downloads { get; private set; }

        public int Installs { get; private set; }

        public Task<UpdateCheckResult> CheckAsync(CancellationToken ct = default)
        {
            Checks++;
            return Task.FromResult(result);
        }

        public Task<bool> DownloadAsync(CancellationToken ct = default)
        {
            Downloads++;
            return Task.FromResult(downloads);
        }

        public void InstallAndRestart() => Installs++;
    }

    private static readonly UpdateCheckResult Found = new(UpdateOutcome.Available, "0.6.0");

    private UpdatesViewModel Installed(FakeInstaller installer, FakeChecker? checker = null) =>
        new(checker ?? new FakeChecker(throws: new InvalidOperationException("not asked")), Db.Settings, Platform, _log, installer);

    [Fact]
    public async Task Installed_OnStart_DownloadsFirst_ThenSaysItIsReady()
    {
        var installer = new FakeInstaller(Found);
        var checker = new FakeChecker(Newer());
        var updates = Installed(installer, checker);

        await updates.CheckOnStartAsync();

        Assert.True(updates.Installs);
        Assert.Equal(1, installer.Downloads);
        Assert.Equal(0, checker.Calls);
        Assert.True(updates.IsNoticeVisible);
        Assert.Equal("Saldo 0.6.0 is ready", updates.NoticeTitle);
        Assert.Equal("It is installed the next time you start Saldo.", updates.NoticeDetail);
        Assert.Equal(0, installer.Installs);
    }

    [Theory]
    [InlineData(UpdateOutcome.UpToDate)]
    [InlineData(UpdateOutcome.NoConnection)]
    [InlineData(UpdateOutcome.Failed)]
    public async Task Installed_OnStart_AnythingElse_IsSilent(UpdateOutcome outcome)
    {
        var installer = new FakeInstaller(new UpdateCheckResult(outcome));
        var updates = Installed(installer);

        await updates.CheckOnStartAsync();

        Assert.False(updates.IsNoticeVisible);
        Assert.Equal(0, installer.Downloads);
        Assert.Empty(Dialogs.Messages);
    }

    [Fact]
    public async Task Installed_OnStart_AFailedDownload_IsSilent()
    {
        var updates = Installed(new FakeInstaller(Found, downloads: false));

        await updates.CheckOnStartAsync();

        Assert.False(updates.IsNoticeVisible);
        Assert.Empty(Dialogs.Messages);
    }

    [Fact]
    public async Task Installed_WithTheSwitchOff_NothingIsAsked()
    {
        await Db.Settings.SetAsync(SettingKeys.CheckForUpdates, false);
        var installer = new FakeInstaller(Found);

        await Installed(installer).CheckOnStartAsync();

        Assert.Equal(0, installer.Checks);
    }

    [Fact]
    public async Task Installed_RestartNow_Installs()
    {
        var installer = new FakeInstaller(Found);
        var updates = Installed(installer);
        await updates.CheckOnStartAsync();

        updates.InstallNowCommand.Execute(null);

        Assert.Equal(1, installer.Installs);
    }

    [Fact]
    public async Task Installed_ByHand_SaysItIsReady_AndDoesNotDownloadTwice()
    {
        var installer = new FakeInstaller(Found);
        var updates = Installed(installer);

        await updates.CheckOnStartAsync();
        await updates.CheckNowCommand.ExecuteAsync(null);

        Assert.Equal("Saldo 0.6.0 is ready. It is installed the next time you start Saldo.", updates.Status);
        Assert.True(updates.CanRestart);
        Assert.False(updates.CanDownload);
        Assert.Equal(1, installer.Downloads);
    }

    [Fact]
    public async Task Installed_ByHand_AFailedDownload_IsSaid()
    {
        var updates = Installed(new FakeInstaller(Found, downloads: false));

        await updates.CheckNowCommand.ExecuteAsync(null);

        Assert.Equal("Saldo 0.6.0 is available, but could not be downloaded just now. Try again later.", updates.Status);
        Assert.False(updates.CanRestart);
        Assert.False(updates.CanDownload);
    }

    [Fact]
    public async Task ALooseExe_StillOnlyPoints()
    {
        var installer = new FakeInstaller(Found) { CanInstall = false };
        var updates = Installed(installer, new FakeChecker(Newer()));

        await updates.CheckOnStartAsync();

        Assert.True(updates.OnlyPoints);
        Assert.Equal(0, installer.Checks);
        Assert.Equal("Saldo 0.6.0 is available", updates.NoticeTitle);
    }

    // ---- wiring ---------------------------------------------------------------------------------------

    [Fact]
    public void TheAppResolvesTheCheck_AndSettingsGetsIt()
    {
        var services = new ServiceCollection();
        services.AddSaldo(Db.Paths, NullLog.Instance);
        services.AddSingleton<IDialogService>(Dialogs);
        services.AddSingleton<IPlatformService>(Platform);
        services.AddSingleton<IThemeService>(Theme);
        using var provider = services.BuildServiceProvider();

        var settings = provider.GetRequiredService<SettingsViewModel>();

        Assert.IsType<UpdateChecker>(provider.GetRequiredService<IUpdateChecker>());
        Assert.Same(provider.GetRequiredService<UpdatesViewModel>(), settings.Updates);
    }
}
