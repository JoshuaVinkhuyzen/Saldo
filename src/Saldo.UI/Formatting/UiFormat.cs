using Saldo.Core.Formatting;

namespace Saldo.UI.Formatting;

/// <summary>
/// The one <see cref="IValueFormatter"/>, for what XAML builds itself — converters and controls,
/// which cannot take it by injection. Set at startup from the container, so there is still only
/// one. View models take the formatter by injection instead.
/// </summary>
public static class UiFormat
{
    /// <summary>The defaults until startup sets it, so nothing early ever sees null.</summary>
    public static IValueFormatter Current { get; set; } = new ValueFormatter();
}
