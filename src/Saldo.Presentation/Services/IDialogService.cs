using Saldo.Presentation.ViewModels;

namespace Saldo.Presentation.Services;

/// <summary>
/// Shows dialogs. Everything returns a task: on Windows a dialog blocks until it is closed, but a
/// phone has no modal windows and other desktop toolkits show theirs asynchronously, so callers
/// await the answer and never assume it arrives before the call returns.
/// </summary>
public interface IDialogService
{
    /// <summary>
    /// Shows the dialog that belongs to <paramref name="viewModel"/> (the entry dialog for an
    /// <see cref="EntryEditViewModel"/>, and so on) and waits for it to close. True when it closed
    /// itself with "done" — saved, applied, chosen — and false when it was cancelled or closed.
    /// </summary>
    Task<bool> ShowAsync(IClosableDialog viewModel);

    /// <summary>A short message with one button, in the app's own look.</summary>
    Task ShowMessageAsync(string title, string message);

    /// <summary>
    /// A question with two answers. True for <paramref name="confirmText"/>; false for
    /// <paramref name="cancelText"/> ("Cancel" when not given), Esc or closing the window.
    /// </summary>
    Task<bool> ConfirmAsync(string title, string message, string confirmText, string? cancelText = null);

    /// <summary>
    /// True while any dialog is up. The keyboard shortcuts (Ctrl+N, Ctrl+F) ask, so a second
    /// dialog is never opened on top of one the user is answering.
    /// </summary>
    bool IsDialogOpen => false;
}

/// <summary>
/// The things only the platform can do: open a folder, ask where a file is or should go, start
/// the app again. Windows does them one way; a phone will do them another (a share sheet rather
/// than a folder), which is why they sit behind this.
/// </summary>
public interface IPlatformService
{
    /// <summary>The app's version as people say it: "0.2.0".</summary>
    string Version { get; }

    /// <summary>
    /// The system Saldo runs on, as a bug report gives it: "Microsoft Windows 10.0.26100 (X64)", or
    /// "Android 14 (API 34)". No device name, nothing that says who it is.
    /// </summary>
    string SystemDescription =>
        $"{System.Runtime.InteropServices.RuntimeInformation.OSDescription} ({System.Runtime.InteropServices.RuntimeInformation.OSArchitecture})";

    /// <summary>Shows a folder in the file manager, creating it first if need be.</summary>
    void OpenFolder(string path);

    /// <summary>Asks for a backup file to restore; null when the user backs out. Only what <see cref="PickBackupFileAsync"/> falls back on.</summary>
    string? PickBackupFile();

    /// <summary>Asks where to save a copy of the data; null when the user backs out. Only what <see cref="SaveCopyAsync"/> falls back on.</summary>
    string? PickCopyDestination(string suggestedName);

    /// <summary>
    /// Asks for a backup file to restore, and hands back a path Saldo can open; null when the user
    /// backs out. A phone's file picker hands out a stream, not a path, so there the chosen file is
    /// copied into the app's own storage first. The view models call this one; the synchronous
    /// <see cref="PickBackupFile"/> is what a platform without a picker of its own falls back on.
    /// </summary>
    Task<string?> PickBackupFileAsync() => Task.FromResult(PickBackupFile());

    /// <summary>
    /// Asks where to save a copy of the data and saves it there: <paramref name="write"/> writes
    /// the copy to the path it is given, which on a phone is a file in the app's own storage that
    /// is then copied to where the user chose. Hands back the name it was saved as, or null when
    /// the user backs out. What <paramref name="write"/> throws reaches the caller.
    /// </summary>
    async Task<string?> SaveCopyAsync(string suggestedName, Func<string, Task> write)
    {
        if (PickCopyDestination(suggestedName) is not { } destination)
        {
            return null;
        }

        await write(destination);
        return Path.GetFileName(destination);
    }

    /// <summary>
    /// True where files are handed on through the system's share sheet rather than shown in a
    /// folder: a phone, whose app folders no file manager can open (0.4.0). Settings then offers
    /// "Share the log" and "Share a copy…" in place of "Open the log folder" and "Open the backups
    /// folder".
    /// </summary>
    bool SharesFiles => false;

    /// <summary>
    /// Hands a file on through the share sheet (mail, a chat, Drive): <paramref name="write"/>
    /// makes the file at the path it is given, named <paramref name="fileName"/>, and the sheet
    /// opens on it. What <paramref name="write"/> throws reaches the caller. Does nothing where
    /// <see cref="SharesFiles"/> is false.
    /// </summary>
    Task ShareFileAsync(string fileName, string mimeType, Func<string, Task> write) => Task.CompletedTask;

    /// <summary>
    /// True where there is a keyboard to press shortcuts on: Settings → Help lists them only then.
    /// A phone says no (a hardware keyboard still works, but nobody should be told to look for one).
    /// </summary>
    bool HasKeyboard => true;

    /// <summary>
    /// Opens a web page in the browser: the release page behind "Download". Only https (or http to
    /// this computer, for a stand-in) is ever passed here. False when nothing could open it.
    /// </summary>
    bool OpenUrl(string url) => false;

    /// <summary>
    /// True where a store installed this copy and keeps it up to date (Google Play). Saldo then
    /// doesn't look for updates itself: Play forbids an app any other way of updating.
    /// </summary>
    bool StoreUpdates => false;

    /// <summary>Closes the app and starts it again, as after restoring a backup.</summary>
    void Restart();

    /// <summary>
    /// Asks for a file to import (CSV, Excel, or Saldo's own export) and hands back a path Saldo can
    /// read, with the name the user knows it by; null when the user backs out (0.5.0). A phone's
    /// picker hands out a stream, so there the file is copied into the app's own storage first.
    /// </summary>
    Task<PickedFile?> PickImportFileAsync() => Task.FromResult<PickedFile?>(null);

    /// <summary>
    /// Asks where Saldo's export (a zip) goes and has <paramref name="write"/> make it there, as
    /// <see cref="SaveCopyAsync"/> does for a copy of the data. The name it was saved as, or null
    /// when the user backs out.
    /// </summary>
    Task<string?> SaveExportAsync(string suggestedName, Func<string, Task> write) => Task.FromResult<string?>(null);

    /// <summary>
    /// True where the screen can be turned and Saldo decides which way up it is shown: a phone or a
    /// tablet (0.5.0). Settings then offers <see cref="ScreenRotation"/>; a window just resizes.
    /// </summary>
    bool CanRotate => false;

    /// <summary>Shows Saldo the given way up, at once. Does nothing where <see cref="CanRotate"/> is false.</summary>
    void Rotate(ScreenRotation rotation)
    {
    }
}

/// <summary>A file the user picked: where Saldo can read it, and what it is called.</summary>
public sealed record PickedFile(string Path, string Name);
