using System.IO;
using System.Text.Json;

namespace Saldo.Presentation.Localization;

/// <summary>
/// An interface language: its culture tag, how it names itself, and the country whose flag is shown
/// beside it (ISO 3166 code, drawn as <c>Flag.&lt;code&gt;</c> in the app).
/// A flag stands for a country, not a language, so it only ever sits beside the name.
/// </summary>
public sealed record Language(string Tag, string NativeName, string EnglishName, string Flag)
{
    /// <summary>"Nederlands — Dutch".</summary>
    public string Label => Tag == "en" ? NativeName : $"{NativeName} — {EnglishName}";

    public override string ToString() => Label;
}

/// <summary>
/// Saldo's translations. <b>English text is the key</b>: code writes <c>Loc.T("Add entry")</c> or
/// <c>Loc.F("Added {0} · {1}.", amount, category)</c>, and XAML just writes its English text —
/// the app's <c>AutoTranslate</c> translates literal Text, Content, Header, Title and ToolTip values as
/// each element loads. A language is a JSON file, Localization/Strings.&lt;tag&gt;.json, mapping
/// English to the translation, embedded in the app. Anything missing falls back to English, so a
/// half-translated language still works and shows plainly what is left.
/// <para>
/// Why English as the key: the views stay readable and the strings change often while the app is
/// being prototyped. The cost is that editing an English string orphans its translations;
/// <c>tools/strings.py</c> lists what is untranslated or orphaned.
/// </para>
/// </summary>
public static class Loc
{
    /// <summary>
    /// The languages Saldo speaks (Joshua, 2026-12-22): the ten that apps and games are localized
    /// into most, plus Dutch (Saldo's home) and Indonesian. Every one listed is translated.
    /// </summary>
    public static IReadOnlyList<Language> Languages { get; } =
    [
        new("en", "English", "English", "GB"),
        new("nl", "Nederlands", "Dutch", "NL"),
        new("de", "Deutsch", "German", "DE"),
        new("fr", "Français", "French", "FR"),
        new("es", "Español", "Spanish", "ES"),
        new("it", "Italiano", "Italian", "IT"),
        new("pt-BR", "Português (Brasil)", "Portuguese", "BR"),
        new("ru", "Русский", "Russian", "RU"),
        new("id", "Bahasa Indonesia", "Indonesian", "ID"),
        new("zh-Hans", "简体中文", "Chinese (Simplified)", "CN"),
        new("ja", "日本語", "Japanese", "JP"),
        new("ko", "한국어", "Korean", "KR"),
    ];

    private static Dictionary<string, string> _strings = new(StringComparer.Ordinal);

    /// <summary>Every English text that has a translation in any language: what the auto-translator looks for.</summary>
    private static HashSet<string>? _knownKeys;

    public static Language Current { get; private set; } = Languages[0];

    /// <summary>Raised after the language changes; open views re-translate themselves.</summary>
    public static event EventHandler? Changed;

    public static Language Find(string? tag) =>
        Languages.FirstOrDefault(l => string.Equals(l.Tag, tag, StringComparison.OrdinalIgnoreCase)) ?? Languages[0];

    /// <summary>
    /// The language a device is set to, when Saldo speaks it; English otherwise. Where a new database
    /// starts. A Portuguese device gets the Brazilian texts; one in Traditional Chinese gets English,
    /// since Saldo's Chinese is written in the other script.
    /// </summary>
    public static Language FromDevice(System.Globalization.CultureInfo deviceLanguage)
    {
        for (var culture = deviceLanguage; culture.Name.Length > 0; culture = culture.Parent)
        {
            if (culture.Name.Equals("zh-Hant", StringComparison.OrdinalIgnoreCase))
            {
                return Languages[0];
            }

            if (Languages.FirstOrDefault(l => string.Equals(l.Tag, culture.Name, StringComparison.OrdinalIgnoreCase)) is { } exact)
            {
                return exact;
            }
        }

        return Languages.FirstOrDefault(l => l.Tag.Split('-')[0] == deviceLanguage.TwoLetterISOLanguageName) ?? Languages[0];
    }

    public static void SetLanguage(string? tag)
    {
        var language = Find(tag);
        _strings = language.Tag == "en" ? new(StringComparer.Ordinal) : Load(language.Tag);
        Current = language;
        Changed?.Invoke(null, EventArgs.Empty);
    }

    /// <summary>The text in the current language; the English itself when there is no translation.</summary>
    public static string T(string english) =>
        _strings.TryGetValue(english, out var translated) && !string.IsNullOrEmpty(translated) ? translated : english;

    /// <summary><see cref="T"/> for a format string, then filled in: <c>F("Added {0}.", amount)</c>.</summary>
    public static string F(string englishFormat, params object?[] args) => string.Format(T(englishFormat), args);

    /// <summary>
    /// "1 month" / "6 months": English keys for both forms, translated separately. A language with
    /// more than two forms (Russian) gives them all in the translation of
    /// <paramref name="many"/>, separated by '|', in the order <see cref="Core.Formatting.PluralForms"/> says.
    /// </summary>
    public static string Plural(int count, string one, string many) => Plural(count, one, many, []);

    /// <summary>
    /// <see cref="Plural(int, string, string)"/> with more to fill in: <c>{0}</c> is the count, <c>{1}</c> on the
    /// further arguments. "{0} entries in {1} have no debt chosen".
    /// </summary>
    public static string Plural(int count, string one, string many, params object[] more)
    {
        object[] args = [count, .. more];
        var form = Core.Formatting.PluralForms.Index(Current.Tag, count);
        var forms = T(many).Split('|');
        if (forms.Length > 2)
        {
            return string.Format(forms[Math.Min(form, forms.Length - 1)], args);
        }

        return form == 0 ? F(one, args) : F(many, args);
    }

    /// <summary>
    /// The text in every language Saldo speaks, English included. For recognising a name Saldo
    /// gave something itself — the built-in "Investment" — whatever language it was made in.
    /// </summary>
    public static IReadOnlyCollection<string> EveryTranslation(string english)
    {
        var all = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { english };
        foreach (var language in Languages.Where(l => l.Tag != "en"))
        {
            if (Load(language.Tag).TryGetValue(english, out var translated) && !string.IsNullOrEmpty(translated))
            {
                all.Add(translated);
            }
        }

        return all;
    }

    /// <summary>Whether <paramref name="english"/> is a text Saldo translates — so a number or name is left alone.</summary>
    public static bool IsKnown(string english)
    {
        _knownKeys ??= LoadAllKeys();
        return _knownKeys.Contains(english);
    }

    private static HashSet<string> LoadAllKeys()
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var language in Languages.Where(l => l.Tag != "en"))
        {
            keys.UnionWith(Load(language.Tag).Keys);
        }

        return keys;
    }

    private static Dictionary<string, string> Load(string tag)
    {
        var assembly = typeof(Loc).Assembly;
        var name = $"Saldo.Presentation.Localization.Strings.{tag}.json";
        using var stream = assembly.GetManifestResourceStream(name);
        if (stream is null)
        {
            return new(StringComparer.Ordinal);
        }

        using var reader = new StreamReader(stream);
        var loaded = JsonSerializer.Deserialize<Dictionary<string, string>>(reader.ReadToEnd()) ?? [];
        return new Dictionary<string, string>(loaded, StringComparer.Ordinal);
    }
}
