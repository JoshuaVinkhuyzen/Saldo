using Avalonia;
using System.ComponentModel;
using System.Globalization;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Avalonia.Markup.Xaml;
using Saldo.Presentation.Localization;

namespace Saldo.UI.Localization;

/// <summary>
/// XAML writes its English, and this shows it in the user's language: <c>Text="{l:T Add entry}"</c>
/// (quote a text holding a comma: <c>{l:T 'Yes, delete'}</c>). The English is the key, as
/// everywhere in Saldo (<see cref="Loc"/>). It follows a change of language at once, without the
/// page reloading.
/// <para>
/// This replaces WPF's AutoTranslate, which found literal text by asking WPF where each value
/// came from. Here nothing is guessed: text is translated because it says so. So data is never
/// translated — a category the user named "Other" stays "Other" — and a binding is never touched.
/// English that arrives by binding (an enum's name) goes through <see cref="TrConverter"/> instead.
/// </para>
/// </summary>
public sealed class T : MarkupExtension
{
    public T()
    {
    }

    public T(string key) => Key = key;

    /// <summary>The English text, which is also the key of its translations.</summary>
    public string Key { get; set; } = string.Empty;

    public override object ProvideValue(IServiceProvider serviceProvider) => Translations.Bind(Key);
}

/// <summary>
/// Announces a change of language to every <see cref="T"/> binding: each is bound to
/// <see cref="Version"/> and turns its key into text through a converter.
/// </summary>
public sealed class Translations : INotifyPropertyChanged
{
    public static Translations Instance { get; } = new();

    private Translations() => Loc.Changed += (_, _) =>
    {
        Version++;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Version)));
    };

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Goes up by one with every change of language.</summary>
    public int Version { get; private set; }

    /// <summary>A binding that shows <paramref name="english"/> in the current language, and keeps up with it.</summary>
    public static BindingBase Bind(string english) => new ReflectionBinding(nameof(Version))
    {
        Source = Instance,
        Mode = BindingMode.OneWay,
        Converter = KeyConverter.Instance,
        ConverterParameter = english,
    };

    private sealed class KeyConverter : IValueConverter
    {
        public static KeyConverter Instance { get; } = new();

        public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
            Loc.T(parameter as string ?? string.Empty);

        public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }
}

/// <summary>
/// English that arrives by binding (an enum's name, a period's name, a theme's description)
/// shown in the current language, and kept up with it: <c>Content="{l:Tr}"</c> for the item
/// itself, <c>Text="{l:Tr Description}"</c> for one of its properties.
/// <para>
/// A plain binding through <see cref="TrConverter"/> translates once, when its value arrives, so a
/// list that is not rebuilt (the setup's themes, the Ledger's period pills) stayed in the old
/// language after a live change (bug W-H2, 0.4.0). This binds to the value and to
/// <see cref="Translations.Version"/> together, so either change rewrites the text.
/// </para>
/// </summary>
public sealed class Tr : MarkupExtension
{
    public Tr()
    {
    }

    public Tr(string path) => Path = path;

    /// <summary>The bound property holding the English; empty for the data context itself.</summary>
    public string Path { get; set; } = string.Empty;

    public override object ProvideValue(IServiceProvider serviceProvider) => new MultiBinding
    {
        Bindings =
        {
            new ReflectionBinding(string.IsNullOrEmpty(Path) ? "." : Path) { Mode = BindingMode.OneWay },
            new ReflectionBinding(nameof(Translations.Version)) { Source = Translations.Instance, Mode = BindingMode.OneWay },
        },
        Converter = Translate.Instance,
    };

    private sealed class Translate : IMultiValueConverter
    {
        public static Translate Instance { get; } = new();

        public object? Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture) =>
            values.Count > 0 && values[0] is { } value && value != AvaloniaProperty.UnsetValue && value is not BindingNotification
                ? Loc.T(value.ToString() ?? string.Empty)
                : null;
    }
}

/// <summary>
/// English that arrives by binding, translated once. In XAML use <see cref="Tr"/>, which also
/// follows a change of language; this is for code that converts a value on the spot.
/// </summary>
public sealed class TrConverter : IValueConverter
{
    public static TrConverter Instance { get; } = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is null ? null : Loc.T(value.ToString() ?? string.Empty);

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
