using Saldo.Core.Cloud;
using Saldo.Core.Diagnostics;

namespace Saldo.Presentation.Services;

/// <summary>
/// When the cloud backup runs (0.5.0): a minute after Saldo starts, and then every hour while it
/// runs, each time only if a day has passed since the last one (<see cref="CloudBackupService.IsDue"/>).
/// <list type="bullet">
/// <item>Not on close: Android ends an app without saying so, and on Windows an upload would hold
/// the window open, or be cut off.</item>
/// <item>A backup that fails for want of a connection is due still, so the next hour tries again;
/// nothing is ever shown in the user's way (Settings says it quietly).</item>
/// <item>"Back up now" in Settings sends one at once.</item>
/// </list>
/// </summary>
public sealed class CloudBackupTimer(CloudBackupService cloud, ILog log) : IDisposable
{
    public static readonly TimeSpan FirstAfter = TimeSpan.FromMinutes(1);
    public static readonly TimeSpan Every = TimeSpan.FromHours(1);

    private readonly CancellationTokenSource _stop = new();
    private Task? _running;

    /// <summary>Starts the timer; once.</summary>
    public void Start()
    {
        if (_running is not null || !cloud.IsAvailable)
        {
            return;
        }

        cloud.TidyUp();
        _running = Task.Run(() => RunAsync(_stop.Token));
    }

    private async Task RunAsync(CancellationToken ct)
    {
        try
        {
            await Task.Delay(FirstAfter, ct);
            using var hourly = new PeriodicTimer(Every);
            do
            {
                // Never throws but for cancellation: a failure is logged and kept for Settings.
                await cloud.BackUpIfDueAsync(ct);
            }
            while (await hourly.WaitForNextTickAsync(ct));
        }
        catch (OperationCanceledException)
        {
            // Saldo is closing.
        }
        catch (Exception ex)
        {
            log.Error("The cloud backup timer stopped.", ex);
        }
    }

    public void Dispose()
    {
        _stop.Cancel();
        _stop.Dispose();
    }
}
