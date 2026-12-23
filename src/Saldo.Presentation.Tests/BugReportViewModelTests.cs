using System.Net;
using Saldo.Core.Diagnostics;
using Saldo.Core.Feedback;
using Saldo.Core.Tests.TestSupport;
using Saldo.Core.Services;
using Saldo.Presentation.Services;
using Saldo.Presentation.Tests.TestSupport;
using Saldo.Presentation.ViewModels;

namespace Saldo.Presentation.Tests;

/// <summary>
/// Settings → Help → Report a bug (0.6.0): the dialog fills in GitHub's New issue page and opens
/// it in the browser. Saldo itself sends nothing.
/// </summary>
public sealed class BugReportViewModelTests : ViewModelTest
{
    private string LogWith(params string[] lines)
    {
        var folder = Path.Combine(Path.GetTempPath(), "saldo-tests-bug", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var log = new FileLog(folder);
        File.WriteAllLines(log.FilePath, lines);
        return folder;
    }

    private static string Body(string url) =>
        Uri.UnescapeDataString(url[(url.IndexOf("&body=", StringComparison.Ordinal) + 6)..]);

    [Fact]
    public void OpenOnGitHub_WaitsForATitleAndWhatHappened()
    {
        var dialog = new BugReportViewModel(Platform, NullLog.Instance);
        Assert.False(dialog.OpenOnGitHubCommand.CanExecute(null));

        dialog.Title = "Crash";
        Assert.False(dialog.OpenOnGitHubCommand.CanExecute(null));

        dialog.WhatHappened = "It closed.";
        Assert.True(dialog.OpenOnGitHubCommand.CanExecute(null));
    }

    [Fact]
    public async Task OpenOnGitHub_OpensTheFilledInPage_AndCloses()
    {
        var log = new FileLog(LogWith("Info Started", "Error Something broke"));
        var dialog = new BugReportViewModel(Platform, log) { Title = "Crash", WhatHappened = "It closed." };
        bool? closed = null;
        dialog.RequestClose += (_, done) => closed = done;

        await dialog.OpenOnGitHubCommand.ExecuteAsync(null);

        var url = Assert.Single(Platform.OpenedUrls);
        Assert.StartsWith("https://github.com/JoshuaVinkhuyzen/Saldo/issues/new?title=Crash&body=", url);
        var body = Body(url);
        Assert.Contains("It closed.", body);
        Assert.Contains($"- Saldo {Platform.Version}", body);
        Assert.Contains("Error Something broke", body);
        Assert.True(closed);
        Assert.Null(dialog.ErrorMessage);
    }

    [Fact]
    public async Task WithTheLogUnticked_NoLogGoesAlong()
    {
        var log = new FileLog(LogWith("Error Something broke"));
        var dialog = new BugReportViewModel(Platform, log) { Title = "Crash", WhatHappened = "It closed.", IncludeLog = false };

        await dialog.OpenOnGitHubCommand.ExecuteAsync(null);

        Assert.DoesNotContain("Something broke", Body(Assert.Single(Platform.OpenedUrls)));
    }

    [Fact]
    public async Task WhenTheBrowserWontOpen_TheDialogStays_AndSaysWhereToGo()
    {
        Platform.CanOpenUrls = false;
        var dialog = new BugReportViewModel(Platform, NullLog.Instance) { Title = "Crash", WhatHappened = "It closed." };
        bool? closed = null;
        dialog.RequestClose += (_, done) => closed = done;

        await dialog.OpenOnGitHubCommand.ExecuteAsync(null);

        Assert.Null(closed);
        Assert.Contains("https://github.com/JoshuaVinkhuyzen/Saldo/issues/new", dialog.ErrorMessage);
    }

    private BugReporting Reporting(FakeHttpHandler http) =>
        new(new BugReportSender(new HttpClient(http), new Uri("https://relay.example/"), NullLog.Instance),
            Path.Combine(Path.GetTempPath(), "saldo-tests-bug", Guid.NewGuid().ToString("N"), BugReporting.FolderName),
            NullLog.Instance);

    [Fact]
    public void WithoutARelay_OnlyGitHubsPageIsOffered()
    {
        var dialog = new BugReportViewModel(Platform, NullLog.Instance) { Title = "Crash", WhatHappened = "It closed." };

        Assert.False(dialog.CanSendFromSaldo);
        Assert.False(dialog.SendCommand.CanExecute(null));
        Assert.Contains("in your browser", dialog.Intro);
    }

    [Fact]
    public async Task Send_FilesTheIssue_WithoutLeavingSaldo_AndSaysWhichItIs()
    {
        var http = FakeHttpHandler.Replying("""{"number":12,"url":"https://github.com/JoshuaVinkhuyzen/Saldo/issues/12"}""", HttpStatusCode.Created);
        var dialog = new BugReportViewModel(Platform, NullLog.Instance, Reporting(http));
        Assert.True(dialog.CanSendFromSaldo);
        Assert.Contains("don't need a GitHub account", dialog.Intro);
        Assert.False(dialog.SendCommand.CanExecute(null));
        dialog.Title = "Crash";
        dialog.WhatHappened = "It closed.";

        await dialog.SendCommand.ExecuteAsync(null);

        Assert.True(dialog.IsSent);
        Assert.False(dialog.IsEditing);
        Assert.Equal("Thank you. Your report is issue #12 on GitHub.", dialog.SentText);
        Assert.Empty(Platform.OpenedUrls); // no browser
        dialog.OpenIssueCommand.Execute(null);
        Assert.Equal("https://github.com/JoshuaVinkhuyzen/Saldo/issues/12", Assert.Single(Platform.OpenedUrls));
    }

    [Fact]
    public async Task SendOffline_KeepsTheReport_AndSaysItGoesLater()
    {
        var dialog = new BugReportViewModel(Platform, NullLog.Instance, Reporting(FakeHttpHandler.Offline())) { Title = "Crash", WhatHappened = "It closed." };

        await dialog.SendCommand.ExecuteAsync(null);

        Assert.True(dialog.IsSent);
        Assert.Contains("kept your report on this device", dialog.SentText);
        Assert.Null(dialog.IssuePage);
        Assert.False(dialog.OpenIssueCommand.CanExecute(null));
        Assert.Null(dialog.ErrorMessage);
    }

    [Fact]
    public async Task WhenTheRelayRefuses_TheDialogStays_AndOffersGitHub()
    {
        var dialog = new BugReportViewModel(Platform, NullLog.Instance, Reporting(FakeHttpHandler.Replying("{}", HttpStatusCode.BadGateway)))
        {
            Title = "Crash",
            WhatHappened = "It closed.",
        };

        await dialog.SendCommand.ExecuteAsync(null);

        Assert.False(dialog.IsSent);
        Assert.Contains("open it on GitHub instead", dialog.ErrorMessage);
        Assert.True(dialog.OpenOnGitHubCommand.CanExecute(null));
    }

    [Fact]
    public async Task Settings_ReportABug_ShowsTheDialog()
    {
        var page = new SettingsViewModel(
            new FormatSettingsService(Db.Settings), Format, Db.Settings, Db.Backups, Dialogs, Platform, Theme,
            Db.Paths, new StartupState(), NullLog.Instance, Clock, new CategoryManagementViewModel(Db.Categories));
        await page.ActivateAsync();

        await page.ReportBugCommand.ExecuteAsync(null);

        Assert.IsType<BugReportViewModel>(Assert.Single(Dialogs.Shown));
    }
}
