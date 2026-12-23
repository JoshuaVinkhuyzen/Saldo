using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Saldo.Core.Data;
using Saldo.Presentation.Localization;
using Saldo.Presentation.Services;

namespace Saldo.UI.Services;

/// <summary>
/// Picking files through Avalonia's <see cref="IStorageProvider"/>, the same on every platform.
/// On Windows a picked file has a path; on a phone it is a stream behind a content address, so it
/// goes through a file in Saldo's own folder (<c>Transfers</c>) on the way in or out.
/// </summary>
public static class PlatformFiles
{
    private static readonly FilePickerFileType Backups = new(Loc.T("Saldo backups")) { Patterns = ["*.db"] };

    /// <summary>What the import reads (0.5.0). Android's picker goes by the MIME types, Windows' by the patterns.</summary>
    private static readonly FilePickerFileType Importable = new(Loc.T("CSV, Excel or a Saldo export"))
    {
        Patterns = ["*.csv", "*.txt", "*.tsv", "*.xlsx", "*.xls", "*.zip"],
        MimeTypes =
        [
            "text/csv", "text/comma-separated-values", "text/plain", "text/tab-separated-values",
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "application/vnd.ms-excel",
            "application/zip", "application/x-zip-compressed", "application/octet-stream",
        ],
    };

    private static readonly FilePickerFileType Exports = new(Loc.T("Saldo exports")) { Patterns = ["*.zip"], MimeTypes = ["application/zip"] };

    /// <summary>Where a file passes through on its way in or out, when it has no path of its own.</summary>
    private static string Transfers(AppPathsOptions paths) => Path.Combine(paths.DataDirectory, "Transfers");

    /// <summary>A backup to restore, as a path Saldo can open; null when the user backs out.</summary>
    public static async Task<string?> PickBackupFileAsync(TopLevel? top, AppPathsOptions paths)
    {
        if (top is null)
        {
            return null;
        }

        var start = await top.StorageProvider.TryGetFolderFromPathAsync(Directory.Exists(paths.BackupsDirectory) ? paths.BackupsDirectory : paths.DataDirectory);
        var picked = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Loc.T("Choose a backup to restore"),
            AllowMultiple = false,
            FileTypeFilter = [Backups, new FilePickerFileType(Loc.T("All files")) { Patterns = ["*"] }],
            SuggestedStartLocation = start,
        });

        if (picked.Count == 0)
        {
            return null;
        }

        using var file = picked[0];
        if (file.TryGetLocalPath() is { } local)
        {
            return local;
        }

        // A phone: copy it in, and restore from the copy.
        Directory.CreateDirectory(Transfers(paths));
        var copy = Path.Combine(Transfers(paths), "restore.db");
        await using (var source = await file.OpenReadAsync())
        await using (var target = File.Create(copy))
        {
            await source.CopyToAsync(target);
        }

        return copy;
    }

    /// <summary>Asks where a copy goes and has <paramref name="write"/> make it there. The name it was saved as, or null when the user backs out.</summary>
    public static Task<string?> SaveCopyAsync(TopLevel? top, AppPathsOptions paths, string suggestedName, Func<string, Task> write) =>
        SaveAsync(top, paths, Loc.T("Save a copy of your data"), suggestedName, ".db", Backups, write);

    /// <summary>Asks where Saldo's export goes and has <paramref name="write"/> make it there (0.5.0).</summary>
    public static Task<string?> SaveExportAsync(TopLevel? top, AppPathsOptions paths, string suggestedName, Func<string, Task> write) =>
        SaveAsync(top, paths, Loc.T("Export everything"), suggestedName, ".zip", Exports, write);

    /// <summary>A file to import, as a path Saldo can read and the name the user knows it by; null when the user backs out.</summary>
    public static async Task<PickedFile?> PickImportFileAsync(TopLevel? top, AppPathsOptions paths)
    {
        if (top is null)
        {
            return null;
        }

        var picked = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Loc.T("Choose a file to import"),
            AllowMultiple = false,
            FileTypeFilter = [Importable, new FilePickerFileType(Loc.T("All files")) { Patterns = ["*"], MimeTypes = ["*/*"] }],
        });

        if (picked.Count == 0)
        {
            return null;
        }

        using var file = picked[0];
        if (file.TryGetLocalPath() is { } local)
        {
            return new PickedFile(local, Path.GetFileName(local));
        }

        // A phone: copy it in, and read the copy.
        Directory.CreateDirectory(Transfers(paths));
        var copy = Path.Combine(Transfers(paths), "import");
        await using (var source = await file.OpenReadAsync())
        await using (var target = File.Create(copy))
        {
            await source.CopyToAsync(target);
        }

        return new PickedFile(copy, file.Name);
    }

    private static async Task<string?> SaveAsync(TopLevel? top, AppPathsOptions paths, string title, string suggestedName, string extension, FilePickerFileType type, Func<string, Task> write)
    {
        if (top is null)
        {
            return null;
        }

        using var file = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = title,
            // Android's picker adds DefaultExtension even to a name that has it ("….db.db", A-L2);
            // Windows adds it only when missing. So the name goes without, and both add it.
            SuggestedFileName = Path.GetFileNameWithoutExtension(suggestedName),
            DefaultExtension = extension,
            FileTypeChoices = [type],
            ShowOverwritePrompt = true,
        });

        if (file is null)
        {
            return null;
        }

        if (file.TryGetLocalPath() is { } local)
        {
            // The copy is made whole or not at all: an existing file of that name is replaced.
            if (File.Exists(local))
            {
                File.Delete(local);
            }

            await write(local);
            return Path.GetFileName(local);
        }

        // A phone: make the copy in Saldo's own folder, then pour it into the chosen place.
        Directory.CreateDirectory(Transfers(paths));
        var copy = Path.Combine(Transfers(paths), "copy" + extension);
        if (File.Exists(copy))
        {
            File.Delete(copy);
        }

        await write(copy);
        await using (var source = File.OpenRead(copy))
        await using (var target = await file.OpenWriteAsync())
        {
            await source.CopyToAsync(target);
        }

        File.Delete(copy);
        return file.Name;
    }
}
