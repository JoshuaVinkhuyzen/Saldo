namespace Saldo.Core.Data;

/// <summary>
/// Where Saldo keeps its files. Injected, so each platform supplies its own folder and tests work
/// against temp paths; <see cref="AppPaths"/> only provides the Windows defaults.
/// </summary>
public class AppPathsOptions
{
    /// <summary>The folder everything else sits in.</summary>
    public required string DataDirectory { get; init; }

    public required string DatabaseFilePath { get; init; }

    public required string BackupsDirectory { get; init; }

    /// <summary>Where the log file goes.</summary>
    public string LogsDirectory => Path.Combine(DataDirectory, "Logs");

    public string ConnectionString => $"Data Source={DatabaseFilePath}";

    public static AppPathsOptions Default => In(AppPaths.AppDataDirectory);

    /// <summary>Everything under one folder: the app's own, a test's temp folder, or whatever a platform hands out.</summary>
    public static AppPathsOptions In(string directory) => new()
    {
        DataDirectory = directory,
        DatabaseFilePath = Path.Combine(directory, "saldo.db"),
        BackupsDirectory = Path.Combine(directory, "Backups"),
    };
}
