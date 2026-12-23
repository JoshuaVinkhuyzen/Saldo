using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia;
using Saldo.Core.Diagnostics;
using Saldo.Presentation.Startup;
using Saldo.UI;
using Velopack;

namespace Saldo.Desktop;

/// <summary>
/// Saldo on Windows, drawn by Avalonia. Before any UI exists it makes sure of the data folder and
/// takes the one-copy-per-folder lock; everything after that is the shared UI's (Saldo.UI.App).
/// </summary>
internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // First of all: the installer and the updater start Saldo with arguments of their own, and
        // this answers them and ends. A waiting update is installed below, under the lock, not here:
        // here it could close another Saldo that is still running.
        VelopackApp.Build().SetAutoApplyOnStartup(false).Run();

        var paths = SaldoServices.ResolvePaths();
        try
        {
            Directory.CreateDirectory(paths.DataDirectory);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Nothing of Saldo's can show yet: Windows' own message box, in English.
            MessageBox(IntPtr.Zero, $"Saldo cannot use its data folder:\n{paths.DataDirectory}\n\n{ex.Message}", "Saldo", 0x10);
            return -1;
        }

        var log = new FileLog(paths.LogsDirectory);

        using var instanceLock = InstanceLock.TryTake(paths);
        if (instanceLock is null)
        {
            // Two copies on one database each keep their own idea of what is in it.
            ActivateRunningInstance();
            return 0;
        }

        var updates = new SelfUpdate(log);
        if (updates.InstallWaiting(args, instanceLock))
        {
            return 0;
        }

        var head = new DesktopHead(paths, log, instanceLock, updates);
        App.Head = head;
        var exitCode = BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        head.StartAgainIfAsked();
        return exitCode;
    }

    /// <summary>Also what Avalonia's previewer starts from.</summary>
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();

    private static void ActivateRunningInstance()
    {
        using var current = Process.GetCurrentProcess();
        var other = Process.GetProcessesByName(current.ProcessName)
            .FirstOrDefault(p => p.Id != current.Id && p.MainWindowHandle != IntPtr.Zero);
        if (other is not null)
        {
            const int restore = 9;
            ShowWindow(other.MainWindowHandle, restore);
            SetForegroundWindow(other.MainWindowHandle);
        }
    }

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr handle);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr handle, int command);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBox(IntPtr owner, string text, string caption, uint type);
}
