using Saldo.Presentation.Services;

namespace Saldo.Presentation.Tests.TestSupport;

/// <summary>The platform without Windows: it notes what was asked of it and opens nothing.</summary>
public sealed class FakePlatformService : IPlatformService
{
    public string Version { get; set; } = "0.0.0-test";

    /// <summary>The file "the user" picks to restore; null is backing out of the picker.</summary>
    public string? BackupFileToPick { get; set; }

    /// <summary>Where "the user" saves a copy; null is backing out of the picker.</summary>
    public string? CopyDestinationToPick { get; set; }

    public List<string> OpenedFolders { get; } = [];

    public List<string> SuggestedCopyNames { get; } = [];

    public int Restarts { get; private set; }

    /// <summary>A phone: Settings shares files rather than opening folders.</summary>
    public bool SharesFiles { get; set; }

    /// <summary>A phone says false: Settings → Help leaves the shortcuts out.</summary>
    public bool HasKeyboard { get; set; } = true;

    /// <summary>What was shared: the name, the type, and the file as it was made (in a temp folder).</summary>
    public List<(string Name, string MimeType, string Path)> Shared { get; } = [];

    public async Task ShareFileAsync(string fileName, string mimeType, Func<string, Task> write)
    {
        var folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "saldo-tests-shared", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var path = System.IO.Path.Combine(folder, fileName);
        await write(path);
        Shared.Add((fileName, mimeType, path));
    }

    public void OpenFolder(string path) => OpenedFolders.Add(path);

    /// <summary>Every page Saldo asked to open in the browser, in order.</summary>
    public List<string> OpenedUrls { get; } = [];

    /// <summary>Set to false to see what the page says when the browser cannot be opened.</summary>
    public bool CanOpenUrls { get; set; } = true;

    public bool OpenUrl(string url)
    {
        OpenedUrls.Add(url);
        return CanOpenUrls;
    }

    /// <summary>True as if Google Play installed this copy.</summary>
    public bool StoreUpdates { get; set; }

    public string? PickBackupFile() => BackupFileToPick;

    public string? PickCopyDestination(string suggestedName)
    {
        SuggestedCopyNames.Add(suggestedName);
        return CopyDestinationToPick;
    }

    public void Restart() => Restarts++;

    /// <summary>The file "the user" picks to import; null is backing out of the picker.</summary>
    public PickedFile? ImportFileToPick { get; set; }

    /// <summary>Where "the user" saves an export; null is backing out of the picker.</summary>
    public string? ExportDestinationToPick { get; set; }

    public Task<PickedFile?> PickImportFileAsync() => Task.FromResult(ImportFileToPick);

    public async Task<string?> SaveExportAsync(string suggestedName, Func<string, Task> write)
    {
        SuggestedCopyNames.Add(suggestedName);
        if (ExportDestinationToPick is not { } destination)
        {
            return null;
        }

        await write(destination);
        return System.IO.Path.GetFileName(destination);
    }

    /// <summary>A phone or a tablet: Settings offers which way up Saldo is shown.</summary>
    public bool CanRotate { get; set; }

    /// <summary>Every rotation Saldo asked for, in order.</summary>
    public List<ScreenRotation> Rotations { get; } = [];

    public void Rotate(ScreenRotation rotation) => Rotations.Add(rotation);
}
