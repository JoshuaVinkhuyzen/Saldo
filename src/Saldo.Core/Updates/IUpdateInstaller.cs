namespace Saldo.Core.Updates;

/// <summary>
/// A copy of Saldo that can put a newer version in its own place: one set up by the Windows
/// installer. A phone's app, a loose exe and a build from source have none, or one that says
/// <see cref="CanInstall"/> is false; there Saldo only points at the page to download from
/// (<see cref="IUpdateChecker"/>).
/// </summary>
public interface IUpdateInstaller
{
    /// <summary>False where this copy was not put here by the installer.</summary>
    bool CanInstall { get; }

    /// <summary>Asks for the newest version this copy could install. Never throws for a network or an answer that goes wrong.</summary>
    Task<UpdateCheckResult> CheckAsync(CancellationToken ct = default);

    /// <summary>
    /// Downloads what <see cref="CheckAsync"/> found, beside the running copy and without touching
    /// it. From then on the next start of Saldo installs it. False when it did not work.
    /// </summary>
    Task<bool> DownloadAsync(CancellationToken ct = default);

    /// <summary>Closes Saldo, installs what was downloaded, and starts it again.</summary>
    void InstallAndRestart();
}
