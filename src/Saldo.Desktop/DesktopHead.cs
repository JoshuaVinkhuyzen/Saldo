using System.Diagnostics;
using Avalonia.Controls;
using Microsoft.Extensions.DependencyInjection;
using Saldo.Core.Cloud;
using Saldo.Core.Cloud.Google;
using Saldo.Core.Data;
using Saldo.Core.Diagnostics;
using Saldo.Core.Updates;
using Saldo.Presentation.Diagnostics;
using Saldo.Presentation.Services;
using Saldo.Presentation.Startup;
using Saldo.UI;

namespace Saldo.Desktop;

/// <summary>What Windows adds to the shared UI: its platform service, and starting again after a restore.</summary>
internal sealed class DesktopHead : SaldoHead
{
    private const uint GetClientAreaAnimation = 0x1042;

    private readonly InstanceLock _instanceLock;
    private readonly SelfUpdate _updates;
    private bool _restart;
    private bool _install;

    public DesktopHead(AppPathsOptions paths, ILog log, InstanceLock instanceLock, SelfUpdate updates)
        : base(paths, log)
    {
        _instanceLock = instanceLock;
        _updates = updates;
        _updates.CloseToInstall = () =>
        {
            _install = true;
            Restart();
        };

        // Windows' "Animation effects": off means Saldo's motion snaps straight to its end.
        Saldo.UI.Controls.Motion.Enabled = !SystemParametersInfo(GetClientAreaAnimation, 0, out var on, 0) || on;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool SystemParametersInfo(uint action, uint param, out bool value, uint winIni);

    public override string Name => "Windows";

    /// <summary>
    /// Windows' home location (Settings → Time &amp; language → Region → Country or region): not the
    /// region of the formats, which is why a Dutch user on an en-US Windows can have both.
    /// </summary>
    public override string? HomeRegion => HomeLocation.IsoCode();

    public override void AddServices(IServiceCollection services)
    {
        services.AddSingleton<IPlatformService>(new PlatformService(Paths, this));
        services.AddSingleton<IUpdateInstaller>(_updates);

        // The cloud backup (0.5.0): secrets locked with DPAPI, and Google's sign-in in the browser.
        services.AddSingleton<ISecretProtector, DpapiProtector>();
        services.AddSingleton<IGoogleAuthorizer>(sp => new GoogleLoopbackAuthorizer(
            GoogleClient.FromAssembly(typeof(DesktopHead).Assembly),
            sp.GetRequiredService<SecretStore>(),
            sp.GetRequiredService<CloudHttp>().Client,
            OpenBrowser,
            Log,
            Saldo.Presentation.ViewModels.CloudWords.SignInPage));
    }

    /// <summary>Google's sign-in page, in the browser the user chose as Windows' default.</summary>
    private bool OpenBrowser(Uri page)
    {
        try
        {
            Process.Start(new ProcessStartInfo(page.AbsoluteUri) { UseShellExecute = true });
            return true;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Log.Error("The browser could not be opened for the Google sign-in.", ex);
            return false;
        }
    }

    public override Window CreateWindow(Control content)
    {
        var window = base.CreateWindow(content);

        // Timed in the background: the test window must not take the focus from whoever is at the computer.
        if (SpeedTest.RequestedOutput is not null)
        {
            window.ShowActivated = false;
        }

        return window;
    }

    /// <summary>Closes the app and starts it again: after a restore, the new data is only safe to open from a clean start.</summary>
    public void Restart()
    {
        Log.Info("Restarting.");
        _restart = true;
        App.Current?.ReleaseServices();
        App.Current?.Shutdown();
    }

    /// <summary>Called once Avalonia has closed: lets go of the lock first, so the new copy is not turned away as a second instance.</summary>
    public void StartAgainIfAsked()
    {
        if (!_restart)
        {
            return;
        }

        // Restart now, for a new version: the updater starts Saldo again once it is in place.
        if (_install && _updates.StartInstalling(_instanceLock))
        {
            return;
        }

        _instanceLock.Dispose();
        try
        {
            if (Environment.ProcessPath is { } path)
            {
                Process.Start(new ProcessStartInfo(path) { UseShellExecute = false });
            }
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Log.Error("Saldo could not start itself again.", ex);
        }
    }
}
