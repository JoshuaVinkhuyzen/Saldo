using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Graphics.Drawables;
using AndroidX.Core.View;
using Avalonia.Android;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using Saldo.UI.Services;

namespace Saldo.Android;

/// <summary>The one screen: the shared UI's shell, shown full size.</summary>
[Activity(
    Label = "Saldo",
    Theme = "@style/SaldoTheme",
    Icon = "@mipmap/saldo_icon",
    RoundIcon = "@mipmap/saldo_icon",
    MainLauncher = true,
    LaunchMode = LaunchMode.SingleTask,
    // Portrait until the user chooses otherwise (Settings → General → Screen, 0.5.0; see Rotation).
    // Turning is a configuration change the shell follows by resizing: the activity is not made
    // anew, so the page and what is typed in a dialog stay as they are.
    ScreenOrientation = ScreenOrientation.Portrait,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.UiMode | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize)]
public sealed class MainActivity : AvaloniaMainActivity
{
    private static WeakReference<MainActivity>? _current;

    /// <summary>The activity on screen, for what has to start from one: Google's consent screen (0.5.0).</summary>
    public static MainActivity? Current => _current?.TryGetTarget(out var activity) == true && !activity.IsFinishing ? activity : null;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        _current = new WeakReference<MainActivity>(this);
        Rotation.Attach(this);
        base.OnCreate(savedInstanceState);
        ThemeService.Changed += OnThemeChanged;
        PaintNavigationBar();
    }

    /// <summary>Back in front (0.5.0): Android runs nothing in the background, so sync runs now.</summary>
    protected override void OnResume()
    {
        base.OnResume();
        Saldo.UI.App.Current?.OnResumed();
    }

    protected override void OnDestroy()
    {
        ThemeService.Changed -= OnThemeChanged;
        base.OnDestroy();
    }

    private void OnThemeChanged(object? sender, EventArgs e) => PaintNavigationBar();

    /// <summary>Google's consent screen (signing in to Drive) comes back here.</summary>
    protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        base.OnActivityResult(requestCode, resultCode, data);
        if (requestCode == PlayServicesAuthorizer.RequestCode)
        {
            PlayServicesAuthorizer.OnResult(resultCode, data);
        }
    }

    /// <summary>
    /// The navigation bar follows the theme (A-L7, 0.4.0). Android draws it over the window, and
    /// what shows through is the window's own ground, which stayed the start-up screen's cream (light
    /// grey under the bar's veil) in Dark and Midnight. So the window takes the bottom bar's colour,
    /// the veil goes, and the bar's buttons are drawn dark on Light and light on the dark themes.
    /// </summary>
    private void PaintNavigationBar()
    {
        if (Window is not { } window || Avalonia.Application.Current is not { } app
            || !app.TryFindResource("Surface", app.ActualThemeVariant, out var found) || found is not ISolidColorBrush surface)
        {
            return;
        }

        var c = surface.Color;
        window.SetBackgroundDrawable(new ColorDrawable(global::Android.Graphics.Color.Argb(c.A, c.R, c.G, c.B)));
        if (OperatingSystem.IsAndroidVersionAtLeast(29))
        {
            window.NavigationBarContrastEnforced = false;
        }

        var light = app.ActualThemeVariant != ThemeVariant.Dark && app.ActualThemeVariant?.InheritVariant != ThemeVariant.Dark;
        if (window.DecorView is { } decor && WindowCompat.GetInsetsController(window, decor) is { } bars)
        {
            bars.AppearanceLightNavigationBars = light;
        }
    }
}
