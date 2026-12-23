using Microsoft.Data.Sqlite;
using Saldo.Core.Diagnostics;
using Saldo.Core.Services;
using Saldo.Presentation.Services;
using Saldo.Presentation.Tests.TestSupport;
using Saldo.Presentation.ViewModels;

namespace Saldo.Presentation.Tests;

/// <summary>
/// A phone's Settings (0.4.0): the log and a copy of the data are shared through the share sheet,
/// in place of the two "Open … folder" buttons, which stay on Windows.
/// </summary>
public sealed class SettingsSharingTests : ViewModelTest
{
    private async Task<SettingsViewModel> PageAsync(ILog? log = null)
    {
        var page = new SettingsViewModel(
            new FormatSettingsService(Db.Settings), Format, Db.Settings, Db.Backups, Dialogs, Platform, Theme,
            Db.Paths, new StartupState(), log ?? NullLog.Instance, Clock, new CategoryManagementViewModel(Db.Categories));
        await page.ActivateAsync();
        return page;
    }

    [Fact]
    public async Task OnWindows_TheFoldersAreOffered_AndNothingIsShared()
    {
        var page = await PageAsync();

        Assert.True(page.OpensFolders);
        Assert.False(page.SharesFiles);
    }

    [Fact]
    public async Task OnAPhone_SharingTakesThePlaceOfTheFolders()
    {
        Platform.SharesFiles = true;
        var page = await PageAsync();

        Assert.False(page.OpensFolders);
        Assert.True(page.SharesFiles);
    }

    [Fact]
    public async Task ShareACopy_HandsOnAWholeCopyOfTheData_NamedForToday()
    {
        Platform.SharesFiles = true;
        var food = await CategoryAsync("Food");
        await EntryAsync(food, 12.5m);
        var page = await PageAsync();

        await page.ShareCopyCommand.ExecuteAsync(null);

        var (name, type, path) = Assert.Single(Platform.Shared);
        Assert.Equal($"Saldo {Today:yyyy-MM-dd}.db", name);
        Assert.Equal("application/octet-stream", type);
        Assert.Null(page.BackupProblem);
        await using var copy = new SqliteConnection($"Data Source={path};Mode=ReadOnly;Pooling=False");
        await copy.OpenAsync();
        await using var count = copy.CreateCommand();
        count.CommandText = "SELECT COUNT(*) FROM Entries";
        Assert.Equal(1L, await count.ExecuteScalarAsync());
    }

    [Fact]
    public async Task ShareTheLog_HandsOnTheLog_WithTheOneBeforeItFirst()
    {
        Platform.SharesFiles = true;
        var folder = Path.Combine(Path.GetTempPath(), "saldo-tests-log", Guid.NewGuid().ToString("N"));
        var log = new FileLog(folder);
        Directory.CreateDirectory(folder);
        await File.WriteAllTextAsync(log.FilePath + ".1", "older\n");
        log.Info("newer");
        var page = await PageAsync(log);

        await page.ShareLogCommand.ExecuteAsync(null);

        var (name, type, path) = Assert.Single(Platform.Shared);
        Assert.Equal($"Saldo log {Today:yyyy-MM-dd}.txt", name);
        Assert.Equal("text/plain", type);
        var text = await File.ReadAllTextAsync(path);
        Assert.StartsWith("older\n", text);
        Assert.Contains("INFO  newer", text);
    }

    [Fact]
    public async Task ShareTheLog_WithNoLogYet_SharesAnEmptyFile()
    {
        Platform.SharesFiles = true;
        var log = new FileLog(Path.Combine(Path.GetTempPath(), "saldo-tests-log", Guid.NewGuid().ToString("N")));
        var page = await PageAsync(log);

        await page.ShareLogCommand.ExecuteAsync(null);

        Assert.Equal(string.Empty, await File.ReadAllTextAsync(Assert.Single(Platform.Shared).Path));
    }

    [Fact]
    public async Task PrivacyPolicy_OpensTheWebsitesPage()
    {
        var page = await PageAsync();

        Assert.True(page.HasPrivacyPolicy);
        await page.OpenPrivacyPolicyCommand.ExecuteAsync(null);

        Assert.Equal(["https://saldo.joshuascomputerhulp.nl/privacy"], Platform.OpenedUrls);
    }
}
