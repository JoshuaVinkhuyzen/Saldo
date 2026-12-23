using System.Globalization;
using System.Text;
using Saldo.Core.Entities;

namespace Saldo.Core;

/// <summary>
/// What was typed into a search box, ready to match: its words, folded to lower case without
/// accents, so "Café" finds "cafe" and "ALBERT" finds "Albert Heijn". Every word must be found,
/// anywhere, as part of a word or whole: "alb hei" finds "Albert Heijn" too.
/// </summary>
/// <remarks>
/// An entry is searched in its description, its subcategory's name and its category's name
/// (<see cref="Matches(Entry)"/>). Not the amount or the date: Year, Group by and the filter's
/// amount range choose those.
/// </remarks>
public sealed class TextQuery : IEquatable<TextQuery>
{
    public static TextQuery None { get; } = new(string.Empty);

    private readonly string[] _words;

    private TextQuery(string text)
    {
        Text = text;
        _words = Fold(text).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
    }

    /// <summary>What was typed, its ends trimmed: what the page says it searched for.</summary>
    public string Text { get; }

    /// <summary>Nothing to look for, so everything matches.</summary>
    public bool IsEmpty => _words.Length == 0;

    public static TextQuery Parse(string? text)
    {
        var trimmed = text?.Trim() ?? string.Empty;
        return trimmed.Length == 0 ? None : new TextQuery(trimmed);
    }

    /// <summary>Whether every word is found in one of the texts (each word may be in another of them).</summary>
    public bool Matches(params string?[] texts)
    {
        if (IsEmpty)
        {
            return true;
        }

        var haystack = Fold(string.Join('\n', texts));
        return _words.All(word => haystack.Contains(word, StringComparison.Ordinal));
    }

    /// <summary>
    /// Whether an entry's description, subcategory or category holds every word. The category
    /// and subcategory must be loaded with the entry; one that is not is left out.
    /// </summary>
    public bool Matches(Entry entry) =>
        IsEmpty || Matches(entry.Description, entry.Subcategory?.Name, entry.Category?.Name);

    /// <summary>The entries that match, in their order; all of them when there is nothing to look for.</summary>
    public IEnumerable<Entry> Apply(IEnumerable<Entry> entries)
    {
        if (IsEmpty)
        {
            return entries;
        }

        // A category's name is folded once, not once per entry: a ledger has thousands of entries
        // and a few dozen names.
        var names = new Dictionary<(int, int?), string>();
        return entries.Where(entry =>
        {
            var key = (entry.CategoryId, entry.SubcategoryId);
            if (!names.TryGetValue(key, out var folded))
            {
                folded = Fold($"{entry.Subcategory?.Name}\n{entry.Category?.Name}");
                names[key] = folded;
            }

            var description = Fold(entry.Description);
            return _words.All(word =>
                description.Contains(word, StringComparison.Ordinal) || folded.Contains(word, StringComparison.Ordinal));
        });
    }

    public override string ToString() => Text;

    // Two searches for the same text are the same search, so a filter holding one compares by value.
    public bool Equals(TextQuery? other) => other is not null && string.Equals(Text, other.Text, StringComparison.Ordinal);

    public override bool Equals(object? obj) => Equals(obj as TextQuery);

    public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(Text);

    /// <summary>Lower case without accents, so a search ignores both.</summary>
    public static string Fold(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(text.Length);
        foreach (var ch in text.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark)
            {
                builder.Append(char.ToLowerInvariant(ch));
            }
        }

        // ł, đ and ø have no decomposition; fold them by hand. ß is written ss.
        return builder.ToString().Replace('ł', 'l').Replace('đ', 'd').Replace('ø', 'o').Replace("ß", "ss", StringComparison.Ordinal);
    }
}
