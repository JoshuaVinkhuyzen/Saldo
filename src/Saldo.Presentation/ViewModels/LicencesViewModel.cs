using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Saldo.Presentation.Services;

namespace Saldo.Presentation.ViewModels;

/// <summary>Which text the Licences dialog shows.</summary>
public enum LicenceText
{
    /// <summary>NOTICE.md: whose Saldo is, its licence in short, and the added permission.</summary>
    Saldo,

    /// <summary>LICENSE: the GNU General Public License 3.0.</summary>
    Gpl,

    /// <summary>THIRD-PARTY-NOTICES.txt: the font and every library, each with its licence.</summary>
    ThirdParty,
}

/// <summary>
/// Settings → Help → Licences (after 0.6.0). The GPL, the Open Sans licence and most libraries ask
/// that their text travels with every copy of the app, and an exe or an APK has no files beside it:
/// so the repository's own three files are built in and shown here. They are legal texts, and stay
/// in English in every language.
/// </summary>
public partial class LicencesViewModel : ObservableObject, IClosableDialog
{
    public event EventHandler<bool>? RequestClose;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Paragraphs))]
    private LicenceText _shown = LicenceText.Saldo;

    /// <summary>The text shown, a paragraph at a time: the third-party one has thousands of lines, so the list draws only what is in sight.</summary>
    public IReadOnlyList<string> Paragraphs => Split(Read(Shown));

    [RelayCommand]
    private void Close() => RequestClose?.Invoke(this, true);

    /// <summary>One of the texts, whole, as it is in the repository.</summary>
    public static string Read(LicenceText text)
    {
        var name = text switch
        {
            LicenceText.Saldo => "NOTICE.md",
            LicenceText.Gpl => "LICENSE",
            _ => "THIRD-PARTY-NOTICES.txt",
        };
        using var stream = typeof(LicencesViewModel).Assembly.GetManifestResourceStream($"Saldo.Presentation.Licences.{name}")
            ?? throw new InvalidOperationException($"{name} is not built in.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd().ReplaceLineEndings("\n");
    }

    // Blank lines part the paragraphs; Markdown's heading marks and drawn rules say nothing here.
    private static List<string> Split(string text) =>
        text.Split("\n\n", StringSplitOptions.RemoveEmptyEntries)
            .Select(paragraph => string.Join('\n', paragraph.Split('\n')
                .Where(line => line.Trim() is not { Length: > 9 } rule || rule.Any(c => c is not ('=' or '#' or '-' or '*' or '_')))
                .Select(line => (line.StartsWith('#') ? line.TrimStart('#', ' ') : line.TrimStart('\f')).TrimEnd())).Trim('\n'))
            .Where(paragraph => !string.IsNullOrWhiteSpace(paragraph))
            .Select(Unwrap)
            .ToList();

    /// <summary>
    /// Licences are written in lines of about 75 characters, which a phone would break a second time.
    /// A paragraph of nothing but full lines (and not a list) is joined, so it wraps to the window instead.
    /// </summary>
    private static string Unwrap(string paragraph)
    {
        var lines = paragraph.Split('\n');
        return lines.Length > 1 && !lines.Any(line => line.TrimStart().StartsWith("- ", StringComparison.Ordinal))
            && lines[..^1].All(line => line.Trim().Length >= 50)
            ? string.Join(' ', lines.Select(line => line.Trim()))
            : paragraph;
    }
}
