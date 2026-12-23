using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Saldo.Core.Formatting;
using Saldo.Core.Services;
using Saldo.Presentation.Diagnostics;
using Saldo.Presentation.Localization;
using Saldo.Presentation.Services;
using Saldo.Presentation.Startup;
using Saldo.Presentation.ViewModels;
using Saldo.UI.Converters;
using Saldo.UI.Services;
using Saldo.UI.Views;

namespace Saldo.UI;

/// <summary>
/// Starts Saldo the same way on every platform:
/// <list type="number">
/// <item>the instance lock (the head's business, before this class runs; a phone runs one copy)</item>
/// <item>back up, then migrate — or show the recovery screen</item>
/// <item>apply the theme, the language and the formats</item>
/// </list>
/// The steps themselves are in <see cref="SaldoStartup"/> (Saldo.Presentation).
/// </summary>
public partial class App : Application
{
    private ServiceProvider? _services;
    private ShellView? _shell;
    private DateTime _lastFault = DateTime.MinValue;
    private int _recentFaults;
    private bool _showingFault;
    private bool _running;

    /// <summary>The platform this copy runs on. Set by the head before Avalonia starts.</summary>
    public static SaldoHead Head { get; set; } = null!;

    public static new App? Current => Application.Current as App;

    /// <summary>What the app is shown in — the window, or the phone's view — for file pickers and the like.</summary>
    public static TopLevel? TopLevel => Current?._shell is { } shell ? Avalonia.Controls.TopLevel.GetTopLevel(shell) : null;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        var shell = new ShellView { IsTouch = Head.IsTouch, BackGoesToLedger = Head.BackGoesToLedger };
        _shell = shell;

        switch (ApplicationLifetime)
        {
            case IClassicDesktopStyleApplicationLifetime desktop:
                // The window shows once the theme is known, so nothing flashes in the wrong colours
                // — or earlier, if the recovery screen has to be shown in it.
                desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                Window? window = null;
                void Show()
                {
                    if (window is not null)
                    {
                        return;
                    }

                    window = Head.CreateWindow(shell);
                    desktop.MainWindow = window;
                    desktop.ShutdownMode = ShutdownMode.OnMainWindowClose;
                    window.Show();
                }

                desktop.Exit += (_, _) => OnExit();
                _ = StartAsync(shell, Show);
                break;

            case IActivityApplicationLifetime activity:
                activity.MainViewFactory = () => shell;
                _ = StartAsync(shell, () => { });
                break;

            case ISingleViewApplicationLifetime single:
                single.MainView = shell;
                _ = StartAsync(shell, () => { });
                break;
        }

        base.OnFrameworkInitializationCompleted();
    }

    private async Task StartAsync(ShellView shell, Action show)
    {
        var log = Head.Log;
        Errors.Log = log;
        WatchForFaults();

        try
        {
            _services = ConfigureServices(shell, show);
            var platform = _services.GetRequiredService<IPlatformService>();
            log.Info($"Saldo {platform.Version} starting (Avalonia, {Head.Name}).");

            // Until the stored choice can be read, speak what the device speaks, if Saldo can.
            Loc.SetLanguage(Loc.FromDevice(Head.DeviceLanguage).Tag);

            var startup = _services.GetRequiredService<SaldoStartup>();
            if (!await startup.PrepareDatabaseAsync())
            {
                Shutdown();
                return;
            }

            await startup.ApplyPreferencesAsync(Head.DeviceCulture, Head.DeviceLanguage, Head.HomeRegion);
            Formatting.UiFormat.Current = _services.GetRequiredService<IValueFormatter>();
            await startup.TidyUpAsync();

            // Before the page is bound, so the speed test hears of a change before the view does.
            StartSpeedTestIfRequested(shell);

            shell.DataContext = _services.GetRequiredService<MainViewModel>();
            show();
            _running = true;
            await shell.StartAsync(_services);
            Head.OnStarted(_services);

            // The encrypted backup to the cloud: a minute from now, then each hour if a day has passed.
            _services.GetRequiredService<CloudBackupTimer>().Start();

            // Sync between devices: soon after start, a minute after a change, and every quarter hour.
            _services.GetRequiredService<CloudSyncTimer>().Start();
        }
        catch (Exception ex)
        {
            log.Error("Saldo failed to start.", ex);
            show();
            await ShowFaultAsync(Loc.F("Saldo could not start. What went wrong is written in:\n{0}", log.FilePath));
            Shutdown(-1);
        }
    }

    /// <summary>A phone brought Saldo back to the front: sync shortly, to show what the other devices did meanwhile, and send any bug report kept offline.</summary>
    public void OnResumed()
    {
        if (_running && _services is not null)
        {
            _services.GetRequiredService<CloudSyncTimer>().OnResumed();

            // And a bug report written offline goes, if it can (0.6.0).
            if (_services.GetService<Saldo.Core.Feedback.BugReporting>() is { } reports)
            {
                _ = reports.SendPendingAsync(_services.GetRequiredService<IPlatformService>().Version);
            }
        }
    }

    private ServiceProvider ConfigureServices(ShellView shell, Action show)
    {
        var services = new ServiceCollection();
        services.AddSaldo(Head.Paths, Head.Log);
        services.AddSingleton<IDialogService>(new DialogService(shell.Dialogs, show));
        services.AddSingleton<IThemeService, ThemeService>();
        Head.AddServices(services);
        return services.BuildServiceProvider();
    }

    private void StartSpeedTestIfRequested(ShellView shell)
    {
        if (SpeedTest.RequestedOutput is not { } output || _services is null)
        {
            return;
        }

        var test = new SpeedTest(
            _services.GetRequiredService<MainViewModel>(),
            new SpeedTestHost(shell, Shutdown),
            Head.Log,
            _services.GetRequiredService<IDateTimeProvider>(),
            output);
        Dispatcher.UIThread.Post(() => _ = test.RunAsync(), DispatcherPriority.Background);
    }

    /// <summary>Ends the app: closes the window on a desktop.</summary>
    public void Shutdown(int exitCode = 0)
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.Shutdown(exitCode);
        }
        else if (ApplicationLifetime is IActivityApplicationLifetime or ISingleViewApplicationLifetime)
        {
            // A phone's app is ended by the system; there is nothing to close.
            Head.Log.Info("Shutdown asked for on a single-view platform.");
        }
    }

    /// <summary>Lets go of the database, so a restarted copy or the next start finds it whole.</summary>
    public void ReleaseServices()
    {
        _services?.Dispose();
        _services = null;

        // Closing the last connection lets SQLite fold its write-ahead log back into the database.
        SqliteConnection.ClearAllPools();
    }

    private void OnExit()
    {
        ReleaseServices();
        Head.Log.Info("Saldo closed.");
    }

    // ---- faults ------------------------------------------------------------------------------------

    /// <summary>
    /// The last line of defence. Whatever a screen failed to catch is written to the log, and the
    /// user is told that something went wrong and that Saldo carries on — rather than the window
    /// vanishing with nothing to report.
    /// </summary>
    private void WatchForFaults()
    {
        Dispatcher.UIThread.UnhandledException += OnDispatcherFault;

        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            Head.Log.Error("A fault ended Saldo.", args.ExceptionObject as Exception);

        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            Head.Log.Error("A background task failed.", args.Exception);
            args.SetObserved();
        };
    }

    private async void OnDispatcherFault(object? sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Head.Log.Error("An unexpected fault.", e.Exception);

        // One fault can be survived. A stream of them means the app is no longer in a state worth
        // keeping alive, and catching them for ever would only hide that.
        var now = DateTime.UtcNow;
        _recentFaults = now - _lastFault < TimeSpan.FromSeconds(10) ? _recentFaults + 1 : 1;
        _lastFault = now;
        if (_recentFaults > 5 || !_running)
        {
            return;
        }

        e.Handled = true;
        if (_showingFault)
        {
            return;
        }

        _showingFault = true;
        try
        {
            await ShowFaultAsync(Loc.F("Something went wrong, and Saldo wrote down what in its log:\n{0}\n\nYour data is as it was. You can carry on; if it happens again, restart Saldo.", Head.Log.FilePath));
        }
        finally
        {
            _showingFault = false;
        }
    }

    private async Task ShowFaultAsync(string message)
    {
        if (_services?.GetService<IDialogService>() is { } dialogs)
        {
            await dialogs.ShowMessageAsync("Saldo", message);
        }
    }
}
