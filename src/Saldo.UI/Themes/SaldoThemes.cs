using Avalonia.Styling;
using Saldo.Presentation.Services;

namespace Saldo.UI.Themes;

/// <summary>Saldo's three looks as Avalonia theme variants. Midnight is a variant of Dark, so Fluent's own controls use their dark colours there.</summary>
public static class SaldoThemes
{
    public static ThemeVariant Midnight { get; } = new("Midnight", ThemeVariant.Dark);

    public static ThemeVariant ToVariant(AppTheme theme) => theme switch
    {
        AppTheme.Dark => ThemeVariant.Dark,
        AppTheme.Midnight => Midnight,
        _ => ThemeVariant.Light,
    };
}
