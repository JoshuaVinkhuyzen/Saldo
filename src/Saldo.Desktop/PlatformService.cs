using System.Diagnostics;
using System.Reflection;
using Saldo.Core.Data;
using Saldo.Presentation.Services;
using Saldo.UI;
using Saldo.UI.Services;

namespace Saldo.Desktop;

/// <summary>The Windows way of doing what <see cref="IPlatformService"/> asks.</summary>
internal sealed class PlatformService(AppPathsOptions paths, DesktopHead head) : IPlatformService
{
    public string Version
    {
        get
        {
            var version = Assembly.GetEntryAssembly()?.GetName().Version;
            return version is null ? "?" : $"{version.Major}.{version.Minor}.{version.Build}";
        }
    }

    public void OpenFolder(string path)
    {
        try
        {
            Directory.CreateDirectory(path);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            Errors.Note("A folder could not be opened.", ex);
        }
    }

    public bool OpenUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            return true;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Errors.Note("A web page could not be opened.", ex);
            return false;
        }
    }

    // The view models ask through the asynchronous members; Avalonia's pickers only answer that way.
    public string? PickBackupFile() => null;

    public string? PickCopyDestination(string suggestedName) => null;

    public Task<string?> PickBackupFileAsync() => PlatformFiles.PickBackupFileAsync(App.TopLevel, paths);

    public Task<string?> SaveCopyAsync(string suggestedName, Func<string, Task> write) =>
        PlatformFiles.SaveCopyAsync(App.TopLevel, paths, suggestedName, write);

    public Task<PickedFile?> PickImportFileAsync() => PlatformFiles.PickImportFileAsync(App.TopLevel, paths);

    public Task<string?> SaveExportAsync(string suggestedName, Func<string, Task> write) =>
        PlatformFiles.SaveExportAsync(App.TopLevel, paths, suggestedName, write);

    public void Restart() => head.Restart();
}
