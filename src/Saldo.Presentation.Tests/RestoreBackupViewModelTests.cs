using Saldo.Core.Diagnostics;
using Saldo.Core.Services;
using Saldo.Presentation.Services;
using Saldo.Presentation.Tests.TestSupport;
using Saldo.Presentation.ViewModels;

namespace Saldo.Presentation.Tests;

/// <summary>
/// The restore dialog, both ways it is used: from Settings, to go back to an earlier state; and at
/// startup, when the data cannot be opened. The backups are real files; only the file picker and
/// the restart are fakes.
/// </summary>
public class RestoreBackupViewModelTests : ViewModelTest
{
    private RestoreBackupViewModel Dialog(string? problem = null) => new(Db.Backups, Platform, Format, problem);

    private static Func<bool?> WatchClosing(RestoreBackupViewModel dialog)
    {
        bool? closedWith = null;
        dialog.RequestClose += (_, done) => closedWith = done;
        return () => closedWith;
    }

    private async Task<decimal[]> AmountsAsync() =>
        (await Db.Entries.GetEntriesAsync(DateOnly.MinValue, DateOnly.MaxValue)).Select(e => e.Amount).Order().ToArray();

    [Fact]
    public async Task FromSettings_ItOffersTheBackups_NewestFirst_AndSelectsTheNewest()
    {
        await Db.Backups.CreateBackupAsync(BackupKind.Daily);
        Clock.UtcNow = Clock.UtcNow.AddHours(1);
        await Db.Backups.CreateBackupAsync(BackupKind.Manual);
        var dialog = Dialog();

        await dialog.LoadAsync();

        Assert.False(dialog.IsRecovering);
        Assert.Equal("Restore a backup", dialog.Title);
        Assert.Equal("Cancel", dialog.CancelText);
        Assert.True(dialog.HasBackups);
        Assert.Equal(["Made by you", "Daily backup"], dialog.Backups.Select(b => b.Kind));
        Assert.Same(dialog.Backups[0], dialog.Selected);
        Assert.EndsWith("kB", dialog.Backups[0].Size, StringComparison.Ordinal);
        Assert.True(dialog.RestoreSelectedCommand.CanExecute(null));
    }

    [Fact]
    public async Task WithoutBackups_ThereIsNothingToRestore()
    {
        var dialog = Dialog();

        await dialog.LoadAsync();

        Assert.False(dialog.HasBackups);
        Assert.Null(dialog.Selected);
        Assert.False(dialog.RestoreSelectedCommand.CanExecute(null));
    }

    [Fact]
    public async Task DamagedCopies_AreNotOffered()
    {
        await Db.Backups.CreateBackupAsync(BackupKind.Manual);
        var damaged = Path.Combine(Db.Paths.BackupsDirectory, "saldo_20260101_000000_damaged.db");
        await File.WriteAllTextAsync(damaged, "not a database");
        var dialog = Dialog();

        await dialog.LoadAsync();

        Assert.Equal(["Made by you"], dialog.Backups.Select(b => b.Kind));
    }

    [Fact]
    public async Task RestoringTheSelectedBackup_PutsItBack_AndCloses()
    {
        var food = await CategoryAsync("Food");
        await EntryAsync(food, 42.50m);
        await Db.Backups.CreateBackupAsync(BackupKind.Manual);
        await EntryAsync(food, 7m);
        var dialog = Dialog();
        var closedWith = WatchClosing(dialog);
        await dialog.LoadAsync();

        await dialog.RestoreSelectedCommand.ExecuteAsync(null);

        Assert.Null(dialog.ErrorMessage);
        Assert.True(closedWith());
        Assert.Equal(RestoreOutcome.Restored, dialog.Outcome);
        Assert.Equal([42.50m], await AmountsAsync());

        // What was there is set aside first, so the restore can itself be undone.
        Assert.Contains(await Db.Backups.ListBackupsAsync(), b => b.Kind == BackupKind.BeforeRestore);
    }

    [Fact]
    public async Task AFileFromElsewhere_ThatIsNotABackup_IsRefused_AndTheDialogStaysOpen()
    {
        await EntryAsync(await CategoryAsync("Food"), 10m);
        var garbage = Path.Combine(Db.TempDirectory, "notes.db");
        await File.WriteAllTextAsync(garbage, "this is not a database");
        Platform.BackupFileToPick = garbage;
        var dialog = Dialog();
        var closedWith = WatchClosing(dialog);
        await dialog.LoadAsync();

        await dialog.ChooseFileCommand.ExecuteAsync(null);

        Assert.Equal("That file can't be read as a Saldo backup. It may be damaged.", dialog.ErrorMessage);
        Assert.Null(closedWith());
        Assert.Equal(RestoreOutcome.Cancelled, dialog.Outcome);
        Assert.False(dialog.IsBusy);
        Assert.Equal([10m], await AmountsAsync());
    }

    [Fact]
    public async Task AFileFromElsewhere_ThatIsABackup_IsRestored()
    {
        var food = await CategoryAsync("Food");
        await EntryAsync(food, 5m);
        var copy = Path.Combine(Db.TempDirectory, "from a stick.db");
        await Db.Backups.SaveCopyAsync(copy);
        await EntryAsync(food, 6m);
        Platform.BackupFileToPick = copy;
        var dialog = Dialog();

        await dialog.ChooseFileCommand.ExecuteAsync(null);

        Assert.Equal(RestoreOutcome.Restored, dialog.Outcome);
        Assert.Equal([5m], await AmountsAsync());
    }

    [Fact]
    public async Task BackingOutOfTheFilePicker_DoesNothing()
    {
        var dialog = Dialog();
        var closedWith = WatchClosing(dialog);

        await dialog.ChooseFileCommand.ExecuteAsync(null);

        Assert.Null(closedWith());
        Assert.Null(dialog.ErrorMessage);
    }

    [Fact]
    public void Cancel_ClosesWithoutRestoring()
    {
        var dialog = Dialog();
        var closedWith = WatchClosing(dialog);

        dialog.CancelCommand.Execute(null);

        Assert.False(closedWith());
        Assert.Equal(RestoreOutcome.Cancelled, dialog.Outcome);
    }

    [Fact]
    public async Task AtStartup_ItSaysWhatIsWrong_AndOffersToCloseSaldo()
    {
        var dialog = Dialog("The data was written by a newer version of Saldo.");

        await dialog.LoadAsync();

        Assert.True(dialog.IsRecovering);
        Assert.Equal("The data was written by a newer version of Saldo.", dialog.Problem);
        Assert.Equal("Saldo could not open your data", dialog.Title);
        Assert.Equal("Close Saldo", dialog.CancelText);
        Assert.StartsWith("Choose a backup to go back to. The data that cannot be opened", dialog.Explanation, StringComparison.Ordinal);
    }

    [Fact]
    public async Task StartingEmpty_SetsTheDataAside_AsADamagedCopy()
    {
        await EntryAsync(await CategoryAsync("Food"), 10m);
        var dialog = Dialog("Saldo could not read its data.");
        var closedWith = WatchClosing(dialog);

        await dialog.StartEmptyCommand.ExecuteAsync(null);

        Assert.Null(dialog.ErrorMessage);
        Assert.True(closedWith());
        Assert.Equal(RestoreOutcome.StartEmpty, dialog.Outcome);
        Assert.False(File.Exists(Db.DatabaseFilePath));
        Assert.Contains(await Db.Backups.ListBackupsAsync(), b => b.Kind == BackupKind.Damaged);
    }

    [Fact]
    public async Task ARestoreFromSettings_RestartsSaldo()
    {
        await EntryAsync(await CategoryAsync("Food"), 10m);
        await Db.Backups.CreateBackupAsync(BackupKind.Manual);
        var settings = new SettingsViewModel(
            new FormatSettingsService(Db.Settings), Format, Db.Settings, Db.Backups, Dialogs, Platform, Theme,
            Db.Paths, new StartupState(), NullLog.Instance, Clock, new CategoryManagementViewModel(Db.Categories));
        Dialogs.OnShow = async dialog =>
        {
            var restore = (RestoreBackupViewModel)dialog;
            await restore.LoadAsync();
            await restore.RestoreSelectedCommand.ExecuteAsync(null);
            return restore.Outcome == RestoreOutcome.Restored;
        };

        await settings.RestoreBackupCommand.ExecuteAsync(null);

        Assert.Equal(1, Platform.Restarts);
        Assert.Null(settings.BackupProblem);
    }
}
