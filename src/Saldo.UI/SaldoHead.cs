using System.Globalization;
using Avalonia.Controls;
using Microsoft.Extensions.DependencyInjection;
using Saldo.Core.Data;
using Saldo.Core.Diagnostics;

namespace Saldo.UI;

/// <summary>
/// What a platform hands the shared UI before it starts: where the data is, the log, what the
/// device was set to, and the services only that platform can provide. Saldo.Desktop and
/// Saldo.Android each make one and put it in <see cref="App.Head"/>.
/// </summary>
public abstract class SaldoHead
{
    protected SaldoHead(AppPathsOptions paths, ILog log)
    {
        Paths = paths;
        Log = log;

        // What the device is set to, read before anything of Saldo's is applied.
        DeviceCulture = CultureInfo.CurrentCulture;
        DeviceLanguage = CultureInfo.CurrentUICulture;
    }

    public AppPathsOptions Paths { get; }

    public ILog Log { get; }

    /// <summary>How the device writes amounts and dates: where a new database's formats start.</summary>
    public CultureInfo DeviceCulture { get; }

    /// <summary>
    /// Where the person is, as a two-letter country code, when the device keeps that apart from
    /// how it writes amounts (Windows' home location, an Android region preference); null when it
    /// does not. A new database takes its currency from it, and nothing else.
    /// </summary>
    public virtual string? HomeRegion => null;

    /// <summary>The device's language: where a new database's language starts, if Saldo speaks it.</summary>
    public CultureInfo DeviceLanguage { get; }

    /// <summary>"Windows", "Android": for the log.</summary>
    public abstract string Name { get; }

    /// <summary>A screen people touch rather than point at: every target grows to finger size.</summary>
    public virtual bool IsTouch => false;

    /// <summary>A phone: Back goes to the Ledger from any other page, and leaves the app from the Ledger.</summary>
    public virtual bool BackGoesToLedger => false;

    /// <summary>Adds what only this platform can do: at least an <see cref="Presentation.Services.IPlatformService"/>.</summary>
    public abstract void AddServices(IServiceCollection services);

    /// <summary>The window a desktop shows the app in. A phone has none.</summary>
    public virtual Window CreateWindow(Control content) => new MainWindow { Content = content };

    /// <summary>Called once the app is up and its first page is showing.</summary>
    public virtual void OnStarted(IServiceProvider services)
    {
    }
}
