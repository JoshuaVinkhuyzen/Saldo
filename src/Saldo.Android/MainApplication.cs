using Android.App;
using Android.Runtime;
using Avalonia;
using Avalonia.Android;
using Saldo.Core.Diagnostics;
using Saldo.Presentation.Startup;
using Saldo.UI;

// The check for updates asks GitHub for the newest version number: the one reason Saldo uses the network.
[assembly: UsesPermission(global::Android.Manifest.Permission.Internet)] // the check for updates and Google Drive

namespace Saldo.Android;

/// <summary>
/// Saldo on Android. Before the shared UI starts it settles where the data is — the app's own
/// storage, which no other app can read — and hands the shared UI its <see cref="AndroidHead"/>.
/// A phone runs one copy of an app, so there is no instance lock.
/// </summary>
/// <remarks>
/// Android's own backup would put the ledger in the user's Google account without Saldo's
/// passphrase, so it is kept out of there (principle: what leaves the device is encrypted first).
/// Moving straight from an old phone to a new one still takes it along. Android 9 to 11 read
/// <c>backup_rules.xml</c>, named in AndroidManifest.xml.
/// </remarks>
[Application(
    Icon = "@mipmap/saldo_icon",
    RoundIcon = "@mipmap/saldo_icon",
    AllowBackup = true,
    DataExtractionRules = "@xml/data_extraction_rules")]
public sealed class MainApplication : AvaloniaAndroidApplication<App>
{
    public MainApplication(IntPtr javaReference, JniHandleOwnership transfer)
        : base(javaReference, transfer)
    {
    }

    public override void OnCreate()
    {
        // The app's own folder (Context.FilesDir), unless SALDO_DATA_DIR says otherwise.
        var paths = Environment.GetEnvironmentVariable(SaldoServices.DataDirectoryVariable) is { Length: > 0 }
            ? SaldoServices.ResolvePaths()
            : Core.Data.AppPathsOptions.In(Path.Combine(FilesDir!.AbsolutePath, "Saldo"));
        Directory.CreateDirectory(paths.DataDirectory);

        // A test APK backs up to a folder in place of Google Drive (-p:SaldoTestCloudFolder; docs/
        // google-drive-setup.md). Asking for the app's external folder makes Android create it,
        // so adb can look into it; the folder itself is made once, and taken away to stand for no connection.
        if (Environment.GetEnvironmentVariable(Core.Cloud.FolderCloudStorage.Variable) is { Length: > 0 } testCloud)
        {
            GetExternalFilesDir(null);
            var marker = Path.Combine(paths.DataDirectory, "test-cloud-made");
            if (!File.Exists(marker))
            {
                Directory.CreateDirectory(testCloud);
                File.WriteAllText(marker, testCloud);
            }
        }

        App.Head = new AndroidHead(this, paths, new FileLog(paths.LogsDirectory));
        base.OnCreate();
    }

    protected override AppBuilder CustomizeAppBuilder(AppBuilder builder) =>
        base.CustomizeAppBuilder(builder).LogToTrace();
}
