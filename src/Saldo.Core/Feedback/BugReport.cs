using System.Text;

namespace Saldo.Core.Feedback;

/// <summary>
/// What someone writes in "Report a bug", with what Saldo adds itself: the version, the system
/// and, when they agree, the last lines of the log (which holds no amounts or names).
/// </summary>
/// <param name="Title">The issue's title.</param>
/// <param name="WhatHappened">What went wrong, in their own words.</param>
/// <param name="Steps">How to make it happen again; may be empty.</param>
/// <param name="Expected">What they expected instead; may be empty.</param>
/// <param name="About">Lines about Saldo and the device: "Saldo 0.5.0", "Windows 10.0.22631 (X64)".</param>
/// <param name="LogTail">The last lines of the log, or null to leave it out.</param>
public sealed record BugReport(
    string Title,
    string WhatHappened,
    string Steps,
    string Expected,
    IReadOnlyList<string> About,
    IReadOnlyList<string>? LogTail);

/// <summary>
/// Turns a <see cref="BugReport"/> into a link to GitHub's "New issue" page, filled in (Joshua,
/// 2026-12-06; the direction in docs/plans.md, "Bug reports"). Nothing is sent by Saldo: the
/// browser opens the page, and the person reads it and presses Submit there, signed in with their
/// own GitHub account. So the app carries no token and no server is run.
/// </summary>
public static class IssueLink
{
    /// <summary>
    /// The public repository that takes reports, as "owner/name": the one with the code and the
    /// downloads (since 1.0.0; Saldo-releases before, which GitHub sends on to this one).
    /// </summary>
    public const string Repository = "JoshuaVinkhuyzen/Saldo";

    /// <summary>
    /// The longest link made. GitHub refuses a request line much past 8 KB, so the log is cut from
    /// its oldest line first, then left out, then the longest text is shortened.
    /// </summary>
    public const int MaxLength = 7500;

    /// <summary>How many of the log's last lines are offered.</summary>
    public const int LogLines = 40;

    public static Uri NewIssuePage { get; } = new($"https://github.com/{Repository}/issues/new");

    /// <summary>The issue's title: the person's, trimmed, at most 200 characters.</summary>
    public static string Title(BugReport report) => Cut(report.Title.Trim(), 200);

    /// <summary>The "New issue" page with the title and body filled in, never longer than <see cref="MaxLength"/>.</summary>
    public static Uri For(BugReport report)
    {
        var log = report.LogTail?.ToList();
        var fields = new[] { report.WhatHappened.Trim(), report.Steps.Trim(), report.Expected.Trim() };
        var title = Title(report);
        while (true)
        {
            var link = Build(title, fields, report.About, log);
            if (link.Length <= MaxLength)
            {
                return new Uri(link);
            }

            if (log is { Count: > 0 })
            {
                log.RemoveAt(0);
                if (log.Count == 0)
                {
                    log = null;
                }

                continue;
            }

            // No log left: shorten the longest text by a quarter, keeping a little of each.
            var longest = Array.IndexOf(fields, fields.MaxBy(f => f.Length));
            if (fields[longest].Length <= 50)
            {
                return new Uri(link[..MaxLength]);
            }

            fields[longest] = Cut(fields[longest], fields[longest].Length * 3 / 4);
        }
    }

    /// <summary>The body, as the issue shows it: headings in English, whatever the language, since Joshua reads them.</summary>
    public static string Body(IReadOnlyList<string> fields, IReadOnlyList<string> about, IReadOnlyList<string>? log)
    {
        var body = new StringBuilder();
        Section("What happened", fields[0]);
        Section("Steps to make it happen again", fields[1]);
        Section("What I expected", fields[2]);
        body.Append("### Saldo and device\n\n");
        foreach (var line in about)
        {
            body.Append("- ").Append(line).Append('\n');
        }

        if (log is { Count: > 0 })
        {
            body.Append("\n<details><summary>The last lines of Saldo's log</summary>\n\n```text\n");
            foreach (var line in log)
            {
                // A fence in the log would end the block early.
                body.Append(line.Replace("```", "'''", StringComparison.Ordinal)).Append('\n');
            }

            body.Append("```\n\n</details>\n");
        }

        return body.ToString();

        void Section(string heading, string text)
        {
            body.Append("### ").Append(heading).Append("\n\n")
                .Append(string.IsNullOrWhiteSpace(text) ? "_Not given._" : text).Append("\n\n");
        }
    }

    /// <summary>
    /// The last <paramref name="count"/> lines of the log, reaching into the one before it
    /// (<c>saldo.log.1</c>) when the log was just started afresh. Empty when there is none.
    /// </summary>
    public static IReadOnlyList<string> ReadLogTail(string logPath, int count = LogLines)
    {
        var lines = new List<string>();
        foreach (var part in new[] { logPath + ".1", logPath })
        {
            try
            {
                if (!File.Exists(part))
                {
                    continue;
                }

                // The log may be written to while it is read.
                using var stream = new FileStream(part, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream);
                while (reader.ReadLine() is { } line)
                {
                    lines.Add(line);
                }
            }
            catch (IOException)
            {
                // A log that can't be read is left out; the report goes without it.
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        return lines.Count <= count ? lines : lines[^count..];
    }

    private static string Build(string title, IReadOnlyList<string> fields, IReadOnlyList<string> about, IReadOnlyList<string>? log) =>
        $"{NewIssuePage}?title={Uri.EscapeDataString(title)}&body={Uri.EscapeDataString(Body(fields, about, log))}";

    private static string Cut(string text, int length)
    {
        if (text.Length <= length)
        {
            return text;
        }

        var end = Math.Max(0, length - 1);
        if (end > 0 && char.IsHighSurrogate(text[end - 1]))
        {
            end--; // never half an emoji, which the link could not carry
        }

        return text[..end].TrimEnd() + "…";
    }
}
