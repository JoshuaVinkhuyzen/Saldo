using Avalonia;
using Saldo.Presentation.Services;
using Saldo.UI.Themes;

namespace Saldo.UI.Services;

/// <summary>
/// Switches the look at runtime. Each colour file sits under its theme variant in App.axaml, and
/// everything refers to the colours with DynamicResource, so setting the app's variant recolours
/// every open view at once.
/// </summary>
public sealed class ThemeService : IThemeService
{
    public AppTheme Current { get; private set; } = AppTheme.Light;

    /// <summary>Raised after a switch, for anything that paints its own pixels and has to redraw.</summary>
    public static event EventHandler? Changed;

    public void Apply(AppTheme theme)
    {
        Current = theme;
        if (Application.Current is { } app)
        {
            app.RequestedThemeVariant = SaldoThemes.ToVariant(theme);
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }
}
