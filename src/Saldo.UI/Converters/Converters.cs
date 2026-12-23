using System.Globalization;
using Avalonia;
using Avalonia.Data.Converters;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace Saldo.UI.Converters;

/// <summary>A category's stored colour ("#3B82F6") as a brush. Brushes are cached: a table asks for the same few colours thousands of times.</summary>
public sealed class ColorBrushConverter : IValueConverter
{
    public static ColorBrushConverter Instance { get; } = new();

    private static readonly Dictionary<string, IBrush> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static IBrush For(string? color)
    {
        if (string.IsNullOrWhiteSpace(color))
        {
            return Brushes.Transparent;
        }

        if (!Cache.TryGetValue(color, out var brush))
        {
            brush = Color.TryParse(color, out var parsed) ? new ImmutableSolidColorBrush(parsed) : Brushes.Transparent;
            Cache[color] = brush;
        }

        return brush;
    }

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => For(value as string);

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>An amount written the user's way, through the one formatter. Never a StringFormat.</summary>
public sealed class MoneyConverter : IValueConverter
{
    public static MoneyConverter Instance { get; } = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is decimal amount ? Formatting.UiFormat.Current.FormatMoney(amount) : string.Empty;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>
/// An enum value against the name in ConverterParameter: true when they match, and, bound both
/// ways, a radio button that is checked sets the value. A tab bar of pills uses it.
/// </summary>
public sealed class EnumIsConverter : IValueConverter
{
    public static EnumIsConverter Instance { get; } = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is not null && string.Equals(value.ToString(), parameter as string, StringComparison.Ordinal);

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true && parameter is string name ? Enum.Parse(Nullable.GetUnderlyingType(targetType) ?? targetType, name) : Avalonia.Data.BindingOperations.DoNothing;
}

/// <summary>Converters for small things XAML cannot say by itself.</summary>
public static class Is
{
    /// <summary>True when the value is not null (and, for text, not empty).</summary>
    public static readonly IValueConverter NotNull = new FuncValueConverter<object?, bool>(v => v is not null and not "");

    /// <summary>True when every value bound is equal to the first: "this pill is the period shown".</summary>
    public static readonly IMultiValueConverter Same = new FuncMultiValueConverter<object?, bool>(values =>
        values.Count > 0 && values.All(v => Equals(v, values[0])));

    /// <summary>The pivot's indent for a subcategory row.</summary>
    public static readonly IValueConverter ChildIndent = new FuncValueConverter<bool, Thickness>(child => child ? new Thickness(26, 0, 0, 0) : default);

    /// <summary>The pivot's arrow: open or closed.</summary>
    public static readonly IValueConverter ExpanderIcon = new FuncValueConverter<bool, Geometry>(open => open ? Controls.Icons.ChevronDown : Controls.Icons.ChevronRight);
}
