using System.Globalization;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Saldo.Core.Data;
using Saldo.Core.Diagnostics;
using Saldo.Core.Formatting;
using Saldo.Core.Services;
using Saldo.Presentation.Localization;
using Saldo.Presentation.Messages;
using Saldo.Presentation.Services;
using Saldo.Presentation.ViewModels;

namespace Saldo.Presentation.Startup;

/// <summary>
/// The steps of starting Saldo that are the same on every platform, in the order a head calls them:
/// <list type="number">
/// <item><see cref="PrepareDatabaseAsync"/>: back up, then migrate — or ask what to do when the data cannot be opened</item>
/// <item><see cref="ApplyPreferencesAsync"/>: the theme, the language and the formats</item>
/// <item><see cref="TidyUpAsync"/>: housekeeping that must never stop the app from starting</item>
/// </list>
/// Taking the instance lock comes before all of them, and is the head's business (a phone runs one
/// copy anyway); see <see cref="InstanceLock"/>.
/// </summary>
public sealed class SaldoStartup(IServiceProvider services, ILog log)
{
    /// <summary>A deleted entry is kept this long, for Undo and second thoughts, then removed for good.</summary>
    public static readonly TimeSpan KeepDeletedEntries = TimeSpan.FromDays(30);

    /// <summary>
    /// Backs up, checks and updates the database. When it cannot be opened — damaged, or written
    /// by a newer Saldo — the user is asked what to do instead of being left with "failed to
    /// start": restore a backup, start empty, or close. False when they chose to close.
    /// </summary>
    public async Task<bool> PrepareDatabaseAsync()
    {
        var state = services.GetRequiredService<StartupState>();
        var backups = services.GetRequiredService<IBackupService>();
        var factory = services.GetRequiredService<IDbContextFactory<SaldoDbContext>>();
        var paths = services.GetRequiredService<AppPathsOptions>();

        while (true)
        {
            // Translated once the user's language is known (below).
            Func<string> problem;
            var fromNewerVersion = false;
            try
            {
                if (await backups.IsDatabaseFromNewerVersionAsync())
                {
                    fromNewerVersion = true;
                    problem = () => Loc.T("This data was last used by a newer version of Saldo, which this version cannot read. Update Saldo, or go back to a backup from before.");
                }
                else
                {
                    var updatePending = false;
                    if (File.Exists(paths.DatabaseFilePath))
                    {
                        await using var context = await factory.CreateDbContextAsync();
                        updatePending = (await context.Database.GetPendingMigrationsAsync()).Any();
                    }

                    // One backup a day, and always one before an update. A daily backup that
                    // cannot be made is logged and mentioned in Settings; it does not keep the app
                    // shut. The one before an update must be made and checked, or there is no update.
                    state.Backup = await backups.BackUpAtStartupAsync(updatePending);
                    if (state.Backup == StartupBackup.DatabaseDamaged)
                    {
                        problem = () => Loc.T("The file your data is kept in is damaged and cannot be read.");
                    }
                    else if (updatePending && state.Backup != StartupBackup.Created)
                    {
                        log.Error("The data was not updated: the backup before the update could not be made or failed its check.");
                        if (await AskToTryUpdateAgainAsync(paths.DatabaseFilePath))
                        {
                            continue;
                        }

                        return false;
                    }
                    else
                    {
                        await using var context = await factory.CreateDbContextAsync();
                        await context.Database.MigrateAsync();
                        return true;
                    }
                }
            }
            catch (Exception ex) when (ex is SqliteException or DbUpdateException or InvalidOperationException or IOException)
            {
                log.Error("The database could not be opened or updated.", ex);
                problem = () => Loc.T("The file your data is kept in could not be opened.");
            }

            // Nothing may still hold the file while it is being replaced.
            SqliteConnection.ClearAllPools();

            // Data from a newer Saldo is not damaged: its settings can still be read, so the
            // recovery screen speaks the user's language in their theme (W-M2, 0.4.0). A damaged
            // file keeps the device's language and the light theme.
            if (fromNewerVersion)
            {
                ApplyStoredLook(paths.DatabaseFilePath);
            }


            var recovery = new RestoreBackupViewModel(
                backups,
                services.GetRequiredService<IPlatformService>(),
                services.GetRequiredService<IValueFormatter>(),
                problem());
            await services.GetRequiredService<IDialogService>().ShowAsync(recovery);
            if (recovery.Outcome == RestoreOutcome.Cancelled)
            {
                return false;
            }

            // Restored or set aside: go round again and open what is there now.
        }
    }

    /// <summary>
    /// This version needs to update the data, and could not first make a copy of it that is
    /// known to be good. The data is left exactly as it was; the user may try again (after
    /// freeing space, say) or close Saldo. True to try again.
    /// </summary>
    private async Task<bool> AskToTryUpdateAgainAsync(string databasePath)
    {
        // The data is sound, so the question can be asked in the user's language and theme.
        ApplyStoredLook(databasePath);
        SqliteConnection.ClearAllPools();

        return await services.GetRequiredService<IDialogService>().ConfirmAsync(
            Loc.T("Saldo has not updated your data"),
            Loc.T("This version of Saldo needs to update how your data is stored. Before it does, it makes a copy of your data and checks it, and that did not work this time, so Saldo has changed nothing. Your data is as it was.\n\nMake sure the disk has free space and that no other program is using Saldo's folder, then try again. Or close Saldo and try again later."),
            Loc.T("Try again"),
            Loc.T("Close Saldo"));
    }

    /// <summary>
    /// The language and theme stored in a database Saldo cannot open as its own (one from a newer
    /// version), read straight from its settings table, read-only. Anything that goes wrong
    /// leaves things as they are: this only decides how the recovery screen looks.
    /// </summary>
    private void ApplyStoredLook(string databasePath)
    {
        try
        {
            var stored = ReadStoredLook(databasePath);
            if (stored.TryGetValue(SettingKeys.Theme, out var theme))
            {
                services.GetRequiredService<IThemeService>().Apply(ParseTheme(theme));
            }

            if (stored.TryGetValue(SettingKeys.Language, out var tag))
            {
                var language = Loc.Find(tag);
                services.GetRequiredService<IValueFormatter>().SetLanguage(language.Tag);
                Loc.SetLanguage(language.Tag);
            }
        }
        catch (Exception ex)
        {
            log.Error("The language and theme could not be read for the recovery screen.", ex);
        }
    }

    /// <summary>The stored theme and language of a database file, opened read-only; empty when it has none.</summary>
    public static Dictionary<string, string> ReadStoredLook(string databasePath)
    {
        var found = new Dictionary<string, string>(StringComparer.Ordinal);
        if (!File.Exists(databasePath))
        {
            return found;
        }

        var builder = new SqliteConnectionStringBuilder { DataSource = databasePath, Mode = SqliteOpenMode.ReadOnly, Pooling = false };
        using var connection = new SqliteConnection(builder.ToString());
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT Key, Value FROM AppSettings WHERE Key IN ($theme, $language)";
        command.Parameters.AddWithValue("$theme", SettingKeys.Theme);
        command.Parameters.AddWithValue("$language", SettingKeys.Language);
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            if (!reader.IsDBNull(1))
            {
                found[reader.GetString(0)] = reader.GetString(1);
            }
        }

        return found;
    }

    /// <summary>
    /// Reads what the user chose — or, for a new database, what the device is set to — and puts it
    /// in place: the theme first, so nothing shows in the wrong colours; then the language, and
    /// how amounts and dates are written. From here on a change of language reloads every page.
    /// </summary>
    /// <param name="deviceCulture">How the device writes amounts and dates, read before anything of Saldo's was applied.</param>
    /// <param name="deviceLanguage">The device's language, read at the same moment.</param>
    /// <param name="homeRegion">Where the person is, as the device keeps it apart from its formats: it settles a new database's currency only (<see cref="FormatSettings.FromCulture"/>).</param>
    public async Task ApplyPreferencesAsync(CultureInfo deviceCulture, CultureInfo deviceLanguage, string? homeRegion = null)
    {
        var state = services.GetRequiredService<StartupState>();

        // One read for everything startup needs to know.
        var settings = services.GetRequiredService<ISettingsService>();
        var stored = await settings.GetAllAsync(string.Empty);
        var setupDone = SettingsService.Parse(stored.GetValueOrDefault(SettingKeys.SetupCompleted), false);
        state.IsFirstRun = !setupDone;

        services.GetRequiredService<IThemeService>().Apply(ParseTheme(stored.GetValueOrDefault(SettingKeys.Theme)));

        // A phone turns the way the user chose (0.5.0); portrait until they choose.
        var platform = services.GetRequiredService<IPlatformService>();
        if (platform.CanRotate)
        {
            platform.Rotate(ScreenRotations.Parse(stored.GetValueOrDefault(SettingKeys.ScreenRotation)));
        }

        // The interface language: translations for text, and month and day names for dates.
        // Month names first: views rewrite their dates when Loc announces the change.
        var formatter = services.GetRequiredService<IValueFormatter>();
        var language = stored.TryGetValue(SettingKeys.Language, out var tag) ? Loc.Find(tag) : Loc.FromDevice(deviceLanguage);
        formatter.SetLanguage(language.Tag);
        Loc.SetLanguage(language.Tag);

        // A new database starts from how the device writes amounts and dates; after that, from what was saved.
        var formats = await services.GetRequiredService<IFormatSettingsService>().LoadStoredAsync()
            ?? (setupDone ? FormatSettings.Default : FormatSettings.FromCulture(deviceCulture, homeRegion));
        formatter.Update(formats);
        Errors.Formatter = formatter;

        // The built-in Investment and Pension categories are made once the first-time setup has
        // closed, so a new ledger gets them in the language chosen there (MainViewModel.StartAsync).

        // A change of language changes what every page has written out.
        Loc.Changed += (_, _) => WeakReferenceMessenger.Default.Send(new DataChangedMessage(DataKind.Formats));
    }

    /// <summary>Housekeeping that must never stop the app from starting.</summary>
    public async Task TidyUpAsync()
    {
        var entries = services.GetRequiredService<IEntryService>();
        try
        {
            var purged = await entries.PurgeDeletedAsync(KeepDeletedEntries);
            if (purged > 0)
            {
                log.Info($"Removed {purged} entries deleted more than {KeepDeletedEntries.Days} days ago.");
            }
        }
        catch (Exception ex)
        {
            log.Error("Deleted entries could not be purged.", ex);
        }

        // Imports older than 30 days can no longer be undone, so their notes go (0.5.0); the rows stay.
        try
        {
            if (services.GetService<Saldo.Core.Transfer.IImportService>() is { } imports && await imports.ForgetOldImportsAsync() is > 0 and var forgotten)
            {
                log.Info($"Forgot {forgotten} imports older than 30 days.");
            }
        }
        catch (Exception ex)
        {
            log.Error("Old imports could not be forgotten.", ex);
        }

        // Once per database: version 0.1 stored amounts as typed, unrounded and unbounded.
        try
        {
            var settings = services.GetRequiredService<ISettingsService>();
            if (!await settings.GetAsync(SettingKeys.AmountsTidied, false))
            {
                var tidied = await entries.TidyStoredAmountsAsync();
                await settings.SetAsync(SettingKeys.AmountsTidied, true);
                if (tidied > 0)
                {
                    log.Info($"Rounded or capped {tidied} amounts stored by an earlier version.");
                }
            }
        }
        catch (Exception ex)
        {
            log.Error("Stored amounts could not be tidied.", ex);
        }
    }

    /// <summary>The stored theme's name, or Light when there is none or it is not one Saldo knows.</summary>
    public static AppTheme ParseTheme(string? stored) =>
        Enum.TryParse<AppTheme>(stored, ignoreCase: true, out var theme) ? theme : AppTheme.Light;
}
