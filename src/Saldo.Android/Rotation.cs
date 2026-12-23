using Android.App;
using Android.Content;
using Android.Content.PM;
using Saldo.Presentation.Services;

namespace Saldo.Android;

/// <summary>
/// Which way up the activity is shown (Settings → General → Screen, 0.5.0). The setting lives in
/// Saldo's database, which is read only once the activity is up; a copy kept in the app's
/// preferences lets a new activity start the right way up rather than turn after the start-up
/// screen. The database stays the truth: start-up applies what it says.
/// </summary>
internal static class Rotation
{
    private const string Preferences = "saldo";
    private const string Key = "rotation";

    private static WeakReference<Activity>? _activity;

    /// <summary>What Android calls each choice: Landscape and Follow the device both respect the phone's own rotation lock where they can.</summary>
    public static ScreenOrientation ToAndroid(ScreenRotation rotation) => rotation switch
    {
        ScreenRotation.Landscape => ScreenOrientation.UserLandscape,
        ScreenRotation.FollowDevice => ScreenOrientation.User,
        _ => ScreenOrientation.Portrait,
    };

    /// <summary>The activity has been made: show it the way last chosen.</summary>
    public static void Attach(Activity activity)
    {
        _activity = new WeakReference<Activity>(activity);
        activity.RequestedOrientation = ToAndroid(Remembered(activity));
    }

    /// <summary>Shows the app the given way up, at once, and remembers it for the next start.</summary>
    public static void Apply(Context context, ScreenRotation rotation)
    {
        context.GetSharedPreferences(Preferences, FileCreationMode.Private)?.Edit()?
            .PutString(Key, rotation.ToString())?
            .Apply();

        if (_activity?.TryGetTarget(out var activity) == true && !activity.IsFinishing)
        {
            activity.RunOnUiThread(() => activity.RequestedOrientation = ToAndroid(rotation));
        }
    }

    private static ScreenRotation Remembered(Context context) =>
        ScreenRotations.Parse(context.GetSharedPreferences(Preferences, FileCreationMode.Private)?.GetString(Key, null));
}
