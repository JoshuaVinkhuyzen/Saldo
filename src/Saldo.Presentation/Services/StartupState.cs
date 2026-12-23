using Saldo.Core.Services;

namespace Saldo.Presentation.Services;

/// <summary>What happened while Saldo started, for the screens that need to say so.</summary>
public sealed class StartupState
{
    /// <summary>What the backup at startup did; <see cref="StartupBackup.Failed"/> is worth a line in Settings.</summary>
    public StartupBackup Backup { get; set; } = StartupBackup.NotNeeded;

    /// <summary>The formats and the language were taken from Windows, because this is a new database.</summary>
    public bool IsFirstRun { get; set; }
}
