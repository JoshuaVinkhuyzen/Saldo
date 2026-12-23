using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Saldo.Presentation.Localization;

namespace Saldo.Presentation.Tests;

/// <summary>
/// The language files: every language Saldo offers has one, and no translation loses a
/// placeholder of its English key (a lost "{1}" would leave a message without its amount, and an
/// extra one would throw).
/// </summary>
public sealed partial class LocalizationTests : IDisposable
{
    public void Dispose() => Loc.SetLanguage("en");

    public static TheoryData<string> TranslatedLanguages()
    {
        var data = new TheoryData<string>();
        foreach (var language in Loc.Languages.Where(l => l.Tag != "en"))
        {
            data.Add(language.Tag);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(TranslatedLanguages))]
    public void EveryTranslatedLanguage_HasAFile_AndKeepsEachPlaceholder(string tag)
    {
        var strings = LoadFile(tag);
        Assert.NotEmpty(strings);

        var broken = strings
            .Where(pair => !string.IsNullOrEmpty(pair.Value))
            .Where(pair => pair.Value.Split('|').Any(form => !Placeholders(pair.Key).SequenceEqual(Placeholders(form))))
            .Select(pair => pair.Key)
            .ToList();

        Assert.Empty(broken);
    }

    [Theory]
    [MemberData(nameof(TranslatedLanguages))]
    public void EveryLanguage_TranslatesTheSameTexts(string tag)
    {
        // Dutch is the measure: a text added in one language only would show in English in the others.
        var dutch = LoadFile("nl");
        var strings = LoadFile(tag);

        Assert.Empty(dutch.Keys.Except(strings.Where(pair => pair.Value.Length > 0).Select(pair => pair.Key)));
        Assert.Empty(strings.Keys.Except(dutch.Keys));
    }

    [Fact]
    public void Russian_HasThreeForms_ForACount()
    {
        Loc.SetLanguage("ru");

        Assert.Equal("1 месяц", Loc.Plural(1, "{0} month", "{0} months"));
        Assert.Equal("3 месяца", Loc.Plural(3, "{0} month", "{0} months"));
        Assert.Equal("6 месяцев", Loc.Plural(6, "{0} month", "{0} months"));
        Assert.Equal("21 месяц", Loc.Plural(21, "{0} month", "{0} months"));
    }

    [Theory]
    [InlineData("fr", "0 jour")]
    [InlineData("pt-BR", "0 dia")]
    [InlineData("es", "0 días")]
    public void Zero_IsSingular_InFrenchAndPortuguese(string tag, string expected)
    {
        Loc.SetLanguage(tag);

        Assert.Equal(expected, Loc.Plural(0, "{0} day", "{0} days"));
    }

    [Theory]
    [InlineData("de-AT", "de")]
    [InlineData("nl-BE", "nl")]
    [InlineData("pt-BR", "pt-BR")]
    [InlineData("pt-PT", "pt-BR")]
    [InlineData("zh-CN", "zh-Hans")]
    [InlineData("zh-SG", "zh-Hans")]
    [InlineData("zh-TW", "en")]
    [InlineData("ja-JP", "ja")]
    [InlineData("pl-PL", "en")]
    public void ADevice_StartsInItsOwnLanguage_WhenSaldoSpeaksIt(string device, string expected)
    {
        Assert.Equal(expected, Loc.FromDevice(CultureInfo.GetCultureInfo(device)).Tag);
    }

    [Fact]
    public void Indonesian_CanBeChosen_AndIsSpoken()
    {
        Loc.SetLanguage("id");

        Assert.Equal("id", Loc.Current.Tag);
        Assert.Equal("Tambah catatan", Loc.T("Add entry"));
        Assert.Equal("Dana darurat", Loc.T("Emergency fund"));
    }

    [Fact]
    public void Indonesian_HasOneFormForEveryCount()
    {
        Loc.SetLanguage("id");

        Assert.Equal("1 bulan", Loc.Plural(1, "{0} month", "{0} months"));
        Assert.Equal("6 bulan", Loc.Plural(6, "{0} month", "{0} months"));
    }

    [Fact]
    public void ADeviceInIndonesian_StartsInIndonesian()
    {
        Assert.Equal("id", Loc.FromDevice(CultureInfo.GetCultureInfo("id-ID")).Tag);
    }

    [Fact]
    public void TheBuiltInInvestmentCategory_IsRecognised_InIndonesian()
    {
        Assert.Contains("Investasi", Loc.EveryTranslation("Investment"));
        Assert.Contains("Pensiun", Loc.EveryTranslation("Pension"));
    }

    [Fact]
    public void EveryLanguage_HasAFlagTheAppDraws()
    {
        // The drawings are in the Avalonia UI; this reads the file they are in from the source tree.
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "src", "Saldo.UI", "Themes", "Flags.axaml")))
        {
            folder = folder.Parent;
        }

        Assert.NotNull(folder);
        var flags = File.ReadAllText(Path.Combine(folder.FullName, "src", "Saldo.UI", "Themes", "Flags.axaml"));

        var missing = Loc.Languages
            .Where(l => !FlagCodePattern().IsMatch(l.Flag) || !flags.Contains($"x:Key=\"Flag.{l.Flag}\"", StringComparison.Ordinal))
            .Select(l => $"{l.Tag} ({l.Flag})")
            .ToList();

        Assert.Empty(missing);
    }

    [GeneratedRegex("^[A-Z]{2}$")]
    private static partial Regex FlagCodePattern();

    private static Dictionary<string, string> LoadFile(string tag)
    {
        var name = $"Saldo.Presentation.Localization.Strings.{tag}.json";
        using var stream = typeof(Loc).Assembly.GetManifestResourceStream(name);
        Assert.NotNull(stream);
        return JsonSerializer.Deserialize<Dictionary<string, string>>(stream) ?? [];
    }

    private static List<string> Placeholders(string text) =>
        [.. PlaceholderPattern().Matches(text).Select(m => m.Value).Order(StringComparer.Ordinal)];

    [GeneratedRegex(@"\{\d+\}")]
    private static partial Regex PlaceholderPattern();
}
