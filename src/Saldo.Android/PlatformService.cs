using Android.Content;
using Android.Content.PM;
using AndroidX.Core.Content;
using AndroidBuild = Android.OS.Build;
using Saldo.Core.Data;
using Saldo.Presentation.Services;
using Saldo.UI;
using Saldo.UI.Services;

namespace Saldo.Android;

/// <summary>
/// The Android way of doing what <see cref="IPlatformService"/> asks. Files go in and out through
/// the system's file picker (a backup can come from, or a copy go to, Drive, Downloads or a USB
/// stick), by way of Saldo's own folder (<see cref="PlatformFiles"/>).
/// </summary>
internal sealed class PlatformService(Context context, AppPathsOptions paths) : IPlatformService
{
    public string Version
    {
        get
        {
            var info = context.PackageManager?.GetPackageInfo(context.PackageName!, 0);
            return info?.VersionName ?? "?";
        }
    }

    /// <summary>For a bug report: the Android version and API level, not the phone's name.</summary>
    public string SystemDescription =>
        $"Android {AndroidBuild.VERSION.Release} (API {(int)AndroidBuild.VERSION.SdkInt})";

    /// <summary>A phone has no file manager to show an app's private folder in: Settings shares the files instead (<see cref="SharesFiles"/>).</summary>
    public void OpenFolder(string path) =>
        Errors.Note($"A folder cannot be opened on Android ({path}).", new NotSupportedException());

    public bool SharesFiles => true;

    /// <summary>The shortcuts work with a hardware keyboard, but Help does not list them on a phone.</summary>
    public bool HasKeyboard => false;

    /// <summary>
    /// Makes the file in the cache's Shared folder and opens Android's share sheet on it. Another
    /// app reads it through <see cref="SharedFiles"/>, for that share only. What was shared before
    /// is cleared away a day later, not at once, since a mail being written may still need it.
    /// </summary>
    public async Task ShareFileAsync(string fileName, string mimeType, Func<string, Task> write)
    {
        var folder = SharedFiles.Folder(context);
        Directory.CreateDirectory(folder);
        foreach (var old in Directory.GetFiles(folder))
        {
            if (File.GetLastWriteTimeUtc(old) < DateTime.UtcNow.AddDays(-1))
            {
                File.Delete(old);
            }
        }

        var path = Path.Combine(folder, fileName);
        if (File.Exists(path))
        {
            File.Delete(path);
        }

        await write(path);

        var uri = FileProvider.GetUriForFile(context, SharedFiles.Authority, new Java.IO.File(path));
        var send = new Intent(Intent.ActionSend);
        send.SetType(mimeType);
        send.PutExtra(Intent.ExtraStream, uri);
        send.PutExtra(Intent.ExtraSubject, fileName);
        send.ClipData = ClipData.NewRawUri(fileName, uri);
        send.AddFlags(ActivityFlags.GrantReadUriPermission);

        var chooser = Intent.CreateChooser(send, (string?)null)!;
        chooser.AddFlags(ActivityFlags.NewTask | ActivityFlags.GrantReadUriPermission);
        context.StartActivity(chooser);
    }

    /// <summary>Opens the page in the phone's browser (an ACTION_VIEW intent; it starts a task of its own, as this is the application context).</summary>
    public bool OpenUrl(string url)
    {
        try
        {
            var view = new Intent(Intent.ActionView, global::Android.Net.Uri.Parse(url));
            view.AddFlags(ActivityFlags.NewTask);
            context.StartActivity(view);
            return true;
        }
        catch (Exception ex) when (ex is ActivityNotFoundException or Java.Lang.RuntimeException)
        {
            Errors.Note("A web page could not be opened.", ex);
            return false;
        }
    }

    /// <summary>
    /// Google Play installed this copy, or has updated it since, and so keeps it up to date. The APK
    /// from GitHub is the same app with the same key, so one that Play takes over changes to this by itself.
    /// </summary>
    public bool StoreUpdates { get; } = Installer(context) == "com.android.vending";

    private static string? Installer(Context context)
    {
        try
        {
            return OperatingSystem.IsAndroidVersionAtLeast(30)
                ? context.PackageManager?.GetInstallSourceInfo(context.PackageName!).InstallingPackageName
#pragma warning disable CA1422 // the way to ask before Android 11
                : context.PackageManager?.GetInstallerPackageName(context.PackageName!);
#pragma warning restore CA1422
        }
        catch (Exception ex) when (ex is Java.Lang.Exception or PackageManager.NameNotFoundException)
        {
            return null;
        }
    }

    /// <summary>A phone or a tablet turns: Settings offers which way up Saldo is shown.</summary>
    public bool CanRotate => true;

    public void Rotate(ScreenRotation rotation) => Rotation.Apply(context, rotation);

    public string? PickBackupFile() => null;

    public string? PickCopyDestination(string suggestedName) => null;

    public Task<string?> PickBackupFileAsync() => PlatformFiles.PickBackupFileAsync(App.TopLevel, paths);

    public Task<string?> SaveCopyAsync(string suggestedName, Func<string, Task> write) =>
        PlatformFiles.SaveCopyAsync(App.TopLevel, paths, suggestedName, write);

    public Task<PickedFile?> PickImportFileAsync() => PlatformFiles.PickImportFileAsync(App.TopLevel, paths);

    public Task<string?> SaveExportAsync(string suggestedName, Func<string, Task> write) =>
        PlatformFiles.SaveExportAsync(App.TopLevel, paths, suggestedName, write);

    /// <summary>After a restore: let go of the data, and start the app afresh in a new process.</summary>
    public void Restart()
    {
        App.Current?.ReleaseServices();
        var launch = context.PackageManager?.GetLaunchIntentForPackage(context.PackageName!);
        if (launch?.Component is { } component)
        {
            context.StartActivity(Intent.MakeRestartActivityTask(component));
        }

        Java.Lang.JavaSystem.Exit(0);
    }
}
