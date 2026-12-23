namespace Saldo.Presentation.Services;

/// <summary>The three looks. Stored by name in <c>Appearance.Theme</c>.</summary>
public enum AppTheme
{
    /// <summary>Warm cream and white cards: the original "Soft Cards".</summary>
    Light,

    /// <summary>True black, so an OLED screen switches its pixels off.</summary>
    Dark,

    /// <summary>A deep blue-black that keeps the screen lit.</summary>
    Midnight,
}

/// <summary>
/// The look, as a view model sees it: which of the three it is, and a way to change it. How a
/// theme is put on screen — swapping WPF resource dictionaries, darkening the Windows title bar —
/// is the app's business (its <c>ThemeManager</c>) and stays out of the view models.
/// </summary>
public interface IThemeService
{
    AppTheme Current { get; }

    void Apply(AppTheme theme);
}
