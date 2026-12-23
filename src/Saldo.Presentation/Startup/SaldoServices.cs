using Saldo.Core.Feedback;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Saldo.Core.Analytics;
using Saldo.Core.Cloud;
using Saldo.Core.Cloud.Sync;
using Saldo.Core.Cloud.Google;
using Saldo.Core.Cloud.WebDav;
using Saldo.Core.Data;
using Saldo.Core.Diagnostics;
using Saldo.Core.Formatting;
using Saldo.Core.Rates;
using Saldo.Core.Services;
using Saldo.Core.Updates;
using Saldo.Core.Transfer;
using Saldo.Presentation.Services;
using Saldo.Presentation.ViewModels;

namespace Saldo.Presentation.Startup;

/// <summary>
/// What every head of Saldo registers alike: where the data is, the services, and the view models.
/// A head adds what only it can do — <see cref="IDialogService"/>, <see cref="IPlatformService"/>,
/// <see cref="IThemeService"/> — and its windows.
/// </summary>
public static class SaldoServices
{
    /// <summary>Set this to keep Saldo's data somewhere other than its usual folder: for trying things out without touching real data.</summary>
    public const string DataDirectoryVariable = "SALDO_DATA_DIR";

    /// <summary>The folder named in <see cref="DataDirectoryVariable"/>, or the platform's own.</summary>
    public static AppPathsOptions ResolvePaths()
    {
        var elsewhere = Environment.GetEnvironmentVariable(DataDirectoryVariable);
        return string.IsNullOrWhiteSpace(elsewhere) ? AppPathsOptions.Default : AppPathsOptions.In(Path.GetFullPath(elsewhere));
    }

    /// <summary>
    /// A plain container: Saldo needs dependency injection and nothing else of a "host" — no
    /// configuration files, no logging framework, no file watchers.
    /// </summary>
    public static IServiceCollection AddSaldo(this IServiceCollection services, AppPathsOptions paths, ILog log)
    {
        services.AddSingleton(paths);
        services.AddSingleton(log);
        services.AddSingleton<StartupState>();
        services.AddSingleton<IDateTimeProvider, SystemDateTimeProvider>();
        services.AddDbContextFactory<SaldoDbContext>(options => options.UseSqlite(paths.ConnectionString));

        services.AddSingleton<IValueFormatter>(_ => new ValueFormatter(FormatSettings.Default));
        services.AddSingleton<IBackupService, BackupService>();
        services.AddSingleton<ISettingsService, SettingsService>();
        services.AddSingleton<IFormatSettingsService, FormatSettingsService>();
        services.AddSingleton<IEntryService, EntryService>();
        services.AddSingleton<IAnalyticsService, AnalyticsService>();
        services.AddSingleton<ICategoryService, CategoryService>();
        services.AddSingleton<IEmergencyFundService, EmergencyFundService>();
        services.AddSingleton<IInvestmentService, InvestmentService>();
        services.AddSingleton<IDebtService, DebtService>();
        services.AddSingleton<IStartingBalanceService, StartingBalanceService>();
        services.AddSingleton<IBalanceCheckService, BalanceCheckService>();
        services.AddSingleton<IImportService, ImportService>();
        services.AddSingleton<DataTransfer>();

        // The check for updates (0.5.0): one HttpClient for Saldo's whole life, which asks GitHub (or
        // SALDO_UPDATE_URL, for a stand-in) for the newest release and nothing else.
        services.AddSingleton<IUpdateChecker>(_ => new UpdateChecker(new HttpClient(), UpdateSource.FromEnvironment(), log));
        services.AddSingleton<UpdatesViewModel>();

        // Exchange rates, for amounts in another currency (after 0.6.0): the European Central
        // Bank's public table (or SALDO_RATES_URL's), fetched only when a rate is needed.
        services.AddSingleton<IExchangeRates>(sp => new EcbExchangeRates(
            new HttpClient(),
            EcbExchangeRates.AddressFromEnvironment(),
            Path.Combine(paths.DataDirectory, EcbExchangeRates.FolderName),
            sp.GetRequiredService<IDateTimeProvider>(),
            log));

        services.AddSingleton<CurrencyChangeService>();

        // Report a bug from inside Saldo (0.6.0): through Saldo's relay, when it has one
        // (ReportRelay; SALDO_REPORT_URL for a stand-in), keeping a report written offline in the
        // data folder's Reports until it can go. Without a relay the dialog only opens GitHub.
        if (ReportRelay.FromEnvironment() is { } relay)
        {
            services.AddSingleton(_ => new BugReporting(
                new BugReportSender(new HttpClient(), relay, log),
                Path.Combine(paths.DataDirectory, BugReporting.FolderName),
                log));

            // "Ask for OneDrive" (after 0.6.0): one anonymous vote, counted by the same relay.
            services.AddSingleton(sp => new OneDriveVote(
                new HttpClient(), relay, sp.GetRequiredService<ISettingsService>(), log));
        }

        services.AddCloud(paths, log);

        services.AddSingleton<Guides>();
        services.AddSingleton<SaldoStartup>();
        services.AddTransient<WelcomeViewModel>();

        services.AddSingleton<LedgerViewModel>();
        services.AddSingleton<AnalyticsViewModel>();
        services.AddSingleton<EmergencyFundViewModel>();
        services.AddSingleton<InvestmentViewModel>();
        services.AddSingleton<DebtViewModel>();
        services.AddSingleton<CategoryManagementViewModel>();
        services.AddSingleton<SettingsViewModel>();
        services.AddSingleton<CloudSyncViewModel>();
        services.AddSingleton<CloudBackupViewModel>();
        services.AddSingleton<MainViewModel>();

        return services;
    }

    /// <summary>
    /// The encrypted backup to the cloud (0.5.0). Where it goes: the folder in
    /// <see cref="FolderCloudStorage.Variable"/> when set (for trying it out with no Google
    /// account), otherwise Google Drive, signed in through what the head provides
    /// (<see cref="IGoogleAuthorizer"/>); or the user's own server over WebDAV, whichever they
    /// connect. Without a head's <see cref="ISecretProtector"/> to keep
    /// the key safe there is no cloud at all.
    /// </summary>
    private static void AddCloud(this IServiceCollection services, AppPathsOptions paths, ILog log)
    {
        services.AddSingleton<CloudHttp>();
        services.AddSingleton(sp => new SecretStore(
            Path.Combine(paths.DataDirectory, "Keys"),
            sp.GetService<ISecretProtector>() ?? new NoProtector(),
            log));
        services.AddSingleton<ICloudConnector>(sp =>
        {
            if (sp.GetService<ISecretProtector>() is null)
            {
                return new UnavailableCloudConnector();
            }

            if (Environment.GetEnvironmentVariable(FolderCloudStorage.Variable) is { Length: > 0 } folder)
            {
                log.Info("The cloud is the test folder (SALDO_CLOUD_FOLDER).");
                return new FolderCloudConnector(new FolderCloudStorage(folder));
            }

            return sp.GetService<IGoogleAuthorizer>() is { } google
                ? new GoogleDriveConnector(google, new GoogleDriveStorage(google, sp.GetRequiredService<CloudHttp>().Client, log))
                : new UnavailableCloudConnector();
        });
        services.AddSingleton(sp => new WebDavConnector(sp.GetRequiredService<SecretStore>(), log));
        services.AddSingleton(sp => new CloudBackupService(
            sp.GetService<ISecretProtector>() is null
                ? [sp.GetRequiredService<ICloudConnector>()]
                : [sp.GetRequiredService<ICloudConnector>(), sp.GetRequiredService<WebDavConnector>()],
            sp.GetRequiredService<IBackupService>(),
            sp.GetRequiredService<SecretStore>(),
            paths,
            sp.GetRequiredService<IDateTimeProvider>(),
            log));
        services.AddSingleton<CloudBackupTimer>();
        services.AddSingleton<SyncService>();
        services.AddSingleton<CloudSyncTimer>();
    }

    /// <summary>Stands in where a platform has no way to protect a secret: nothing can be kept.</summary>
    private sealed class NoProtector : ISecretProtector
    {
        public byte[] Protect(byte[] secret) => throw new PlatformNotSupportedException("This platform cannot protect a secret.");

        public byte[] Unprotect(byte[] protectedSecret) => throw new PlatformNotSupportedException("This platform cannot protect a secret.");
    }
}
