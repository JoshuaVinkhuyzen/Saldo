using Android.Content;
using AndroidX.Core.Content;

namespace Saldo.Android;

/// <summary>
/// Lets another app read a file Saldo shares (the log, a copy of the data) for as long as that
/// share lasts, and nothing else: only the cache's <c>Shared</c> folder is reachable
/// (<c>Resources/xml/shared_files.xml</c>).
/// </summary>
[ContentProvider([Authority], Exported = false, GrantUriPermissions = true)]
[MetaData("android.support.FILE_PROVIDER_PATHS", Resource = "@xml/shared_files")]
public sealed class SharedFiles : FileProvider
{
    /// <summary>The application id and ".files". Change it with <c>ApplicationId</c>.</summary>
    public const string Authority = "app.saldo.files";

    /// <summary>The folder a shared file is made in.</summary>
    public static string Folder(Context context) => Path.Combine(context.CacheDir!.AbsolutePath, "Shared");
}
