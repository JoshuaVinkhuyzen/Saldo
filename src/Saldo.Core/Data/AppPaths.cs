namespace Saldo.Core.Data;

/// <summary>Resolves where the app's data/backups live on disk. Shared by the real app and EF design-time tooling.</summary>
public static class AppPaths
{
    private const string AppFolderName = "Saldo";

    public static string AppDataDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        AppFolderName);

    public static string DatabaseFilePath => Path.Combine(AppDataDirectory, "saldo.db");

    public static string BackupsDirectory => Path.Combine(AppDataDirectory, "Backups");
}
