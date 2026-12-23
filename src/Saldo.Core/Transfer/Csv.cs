using System.Text;

namespace Saldo.Core.Transfer;

/// <summary>
/// Comma-separated values as RFC 4180 has them: a field holding the separator, a quote or a line
/// break is quoted, and a quote inside is doubled. Saldo writes UTF-8 with a byte-order mark (so
/// Excel shows accents right), commas and CRLF line ends; it reads whatever separator a file uses
/// (comma, semicolon, tab or bar), with or without the mark.
/// </summary>
public static class Csv
{
    /// <summary>What Saldo writes with: UTF-8, with the mark Excel looks for.</summary>
    public static readonly Encoding Encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true);

    /// <summary>The separators a file may use, in the order a tie is settled.</summary>
    private static readonly char[] Separators = [',', ';', '\t', '|'];

    /// <summary>Writes one line: the fields, quoted where they must be, and a CRLF.</summary>
    public static void WriteLine(TextWriter writer, IEnumerable<string?> fields)
    {
        var first = true;
        foreach (var field in fields)
        {
            if (!first)
            {
                writer.Write(',');
            }

            first = false;
            writer.Write(Quote(field ?? string.Empty));
        }

        writer.Write("\r\n");
    }

    /// <summary>The field as written: quoted only when it holds a comma, a quote, a line break or edge spaces.</summary>
    public static string Quote(string field) =>
        field.AsSpan().IndexOfAny(",\"\r\n") >= 0 || (field.Length > 0 && (char.IsWhiteSpace(field[0]) || char.IsWhiteSpace(field[^1])))
            ? "\"" + field.Replace("\"", "\"\"", StringComparison.Ordinal) + "\""
            : field;

    /// <summary>Reads every line of a CSV text, finding its separator first. Empty lines are left out.</summary>
    public static List<string[]> Read(string text)
    {
        if (text.Length > 0 && text[0] == '\uFEFF')
        {
            text = text[1..];
        }

        var separator = FindSeparator(text);
        var rows = new List<string[]>();
        var fields = new List<string>();
        var field = new StringBuilder();
        var quoted = false;
        var i = 0;

        void EndField()
        {
            fields.Add(field.ToString());
            field.Clear();
        }

        void EndRow()
        {
            EndField();
            if (fields.Count > 1 || fields[0].Length > 0)
            {
                rows.Add([.. fields]);
            }

            fields.Clear();
        }

        while (i < text.Length)
        {
            var c = text[i];
            if (quoted)
            {
                if (c == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"')
                    {
                        field.Append('"');
                        i += 2;
                        continue;
                    }

                    quoted = false;
                }
                else
                {
                    field.Append(c);
                }

                i++;
                continue;
            }

            if (c == '"' && field.Length == 0)
            {
                quoted = true;
            }
            else if (c == separator)
            {
                EndField();
            }
            else if (c is '\r' or '\n')
            {
                EndRow();
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
                {
                    i++;
                }
            }
            else
            {
                field.Append(c);
            }

            i++;
        }

        if (field.Length > 0 || fields.Count > 0)
        {
            EndRow();
        }

        return rows;
    }

    /// <summary>
    /// The separator the first lines agree on: the one that splits them into the same number of
    /// fields, more than one, most often. Quoted text is not counted. A comma when nothing tells.
    /// </summary>
    public static char FindSeparator(string text)
    {
        var lines = FirstLines(text, 20);
        var best = ',';
        var bestScore = 0;
        foreach (var separator in Separators)
        {
            var counts = lines.Select(line => CountOutsideQuotes(line, separator)).Where(n => n > 0).ToList();
            if (counts.Count == 0)
            {
                continue;
            }

            // The most common count, weighted by how many lines have it: a separator that splits
            // every line the same way wins over one that turns up here and there in the text.
            var score = counts.GroupBy(n => n).Max(g => g.Count() * 100 + g.Key);
            if (score > bestScore)
            {
                best = separator;
                bestScore = score;
            }
        }

        return best;
    }

    private static List<string> FirstLines(string text, int count)
    {
        var lines = new List<string>();
        using var reader = new StringReader(text);
        while (lines.Count < count && reader.ReadLine() is { } line)
        {
            if (line.Length > 0)
            {
                lines.Add(line);
            }
        }

        return lines;
    }

    private static int CountOutsideQuotes(string line, char separator)
    {
        var count = 0;
        var quoted = false;
        foreach (var c in line)
        {
            if (c == '"')
            {
                quoted = !quoted;
            }
            else if (c == separator && !quoted)
            {
                count++;
            }
        }

        return count;
    }

    /// <summary>
    /// Reads a file's bytes as text: UTF-8 when they are valid UTF-8 (with or without the mark),
    /// otherwise Windows-1252, what Excel and older bank exports write in western Europe.
    /// </summary>
    public static string Decode(byte[] bytes)
    {
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
        {
            return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        }

        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
        {
            return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
        }

        try
        {
            return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            SheetReader.RegisterCodePages();
            return Encoding.GetEncoding(1252).GetString(bytes);
        }
    }
}
