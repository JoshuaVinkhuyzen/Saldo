using System.Net.Http;
using Saldo.Core.Diagnostics;
using Saldo.Core.Updates;
using Saldo.Presentation.Startup;
using Velopack;
using Velopack.Sources;

namespace Saldo.Desktop;

/// <summary>
/// Saldo updating itself on Windows, through Velopack (the installer comes from
/// tools/installer/pack-windows.ps1). The new version is downloaded beside the running one, from the
/// public repository, and takes its place only while no Saldo is running: at the next start,
/// before anything of the ledger is opened, or on Restart now, once everything is closed. The
/// ledger is in another folder (%LOCALAPPDATA%\Saldo), which neither the installer, an update nor
/// uninstalling touches; that is why the installer's own id must never be "Saldo".
/// </summary>
internal sealed class SelfUpdate : IUpdateInstaller
{
    /// <summary>Takes updates from a folder or an address instead of GitHub, to try one without a release.</summary>
    public const string FeedVariable = "SALDO_UPDATE_FEED";

    /// <summary>Given to the copy the updater starts, so an update that failed is not tried again in a loop.</summary>
    private const string AfterUpdateArgument = "--after-update";

    private static readonly TimeSpan CheckTimeout = TimeSpan.FromSeconds(20);

    private readonly ILog _log;
    private readonly UpdateManager? _manager;
    private UpdateInfo? _found;

    public SelfUpdate(ILog log)
    {
        _log = log;
        try
        {
            _manager = new UpdateManager(Source());
        }
        catch (Exception ex)
        {
            // Saldo works without updating itself; it then only says where a new version is.
            log.Error("Updates: Saldo cannot update itself here.", ex);
        }
    }

    /// <summary>Set by the head: closes Saldo and calls <see cref="StartInstalling"/> once everything is let go.</summary>
    public Action? CloseToInstall { get; set; }

    public bool CanInstall => _manager?.IsInstalled == true;

    private static IUpdateSource Source() => Environment.GetEnvironmentVariable(FeedVariable) switch
    {
        { Length: > 0 } feed when Directory.Exists(feed) => new SimpleFileSource(new DirectoryInfo(feed)),
        { Length: > 0 } feed => new SimpleWebSource(feed),
        _ => new GithubSource($"https://github.com/{UpdateSource.Repository}", accessToken: null, prerelease: false),
    };

    public async Task<UpdateCheckResult> CheckAsync(CancellationToken ct = default)
    {
        if (!CanInstall)
        {
            return new UpdateCheckResult(UpdateOutcome.Failed);
        }

        try
        {
            _found = await Task.Run(_manager!.CheckForUpdatesAsync, ct).WaitAsync(CheckTimeout, ct);
            if (_found is null)
            {
                _log.Info($"Updates: {_manager.CurrentVersion} is the newest.");
                return new UpdateCheckResult(UpdateOutcome.UpToDate);
            }

            _log.Info($"Updates: {_found.TargetFullRelease.Version} is available.");
            return new UpdateCheckResult(UpdateOutcome.Available, _found.TargetFullRelease.Version.ToString());
        }
        catch (Exception ex) when (ex is HttpRequestException or TimeoutException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            _log.Info($"Updates: no connection ({ex.GetType().Name}).");
            return new UpdateCheckResult(UpdateOutcome.NoConnection);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Error("Updates: the check failed.", ex);
            return new UpdateCheckResult(UpdateOutcome.Failed);
        }
    }

    public async Task<bool> DownloadAsync(CancellationToken ct = default)
    {
        if (_manager is null || _found is not { } found)
        {
            return false;
        }

        try
        {
            // Velopack checks the package against the checksum in the release's list.
            await Task.Run(() => _manager.DownloadUpdatesAsync(found, cancelToken: ct), ct);
            _log.Info($"Updates: {found.TargetFullRelease.Version} is downloaded, and is installed at the next start.");
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            _log.Error("Updates: the download failed. It is tried again at the next start.", ex);
            return false;
        }
    }

    public void InstallAndRestart() => CloseToInstall?.Invoke();

    /// <summary>
    /// At the start of Saldo, holding the lock and before the ledger is opened: hands over to the
    /// updater when a version is waiting. True means this copy must now end.
    /// </summary>
    public bool InstallWaiting(string[] args, InstanceLock instanceLock) =>
        !args.Contains(AfterUpdateArgument) && StartInstalling(instanceLock);

    /// <summary>Starts the updater, which waits for this copy to end, puts the new version in place and starts it. False when nothing is waiting or it would not start.</summary>
    public bool StartInstalling(InstanceLock instanceLock)
    {
        try
        {
            if (!CanInstall || _manager!.UpdatePendingRestart is not { } waiting)
            {
                return false;
            }

            _log.Info($"Updates: installing {waiting.Version}.");
            _manager.WaitExitThenApplyUpdates(waiting, silent: false, restart: true, restartArgs: [AfterUpdateArgument]);
            instanceLock.Dispose();
            return true;
        }
        catch (Exception ex)
        {
            _log.Error("Updates: the new version could not be installed. Saldo carries on with this one.", ex);
            return false;
        }
    }
}
