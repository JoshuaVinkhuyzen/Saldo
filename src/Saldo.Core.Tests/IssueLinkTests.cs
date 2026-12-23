using Saldo.Core.Feedback;

namespace Saldo.Core.Tests;

/// <summary>
/// "Report a bug" (0.6.0): a link to GitHub's New issue page on the public repository,
/// filled in, never too long to open, and carrying nothing the person did not see in the dialog.
/// </summary>
public sealed class IssueLinkTests
{
    private static readonly string[] About = ["Saldo 0.6.0", "Microsoft Windows 10.0.26100 (X64)", "Language: Dutch"];

    private static BugReport Report(string whatHappened = "The filter forgets the year.", IReadOnlyList<string>? log = null) =>
        new("Filter forgets the year", whatHappened, "1. Open the Ledger\n2. Filter", "", About, log);

    private static (string Title, string Body) Read(Uri link)
    {
        var query = link.Query.TrimStart('?').Split('&').Select(p => p.Split('=', 2))
            .ToDictionary(p => p[0], p => Uri.UnescapeDataString(p[1]));
        return (query["title"], query["body"]);
    }

    [Fact]
    public void TheLink_GoesToThePublicRepository_NewIssuePage()
    {
        var link = IssueLink.For(Report());

        Assert.Equal("https", link.Scheme);
        Assert.Equal("github.com", link.Host);
        Assert.Equal("/JoshuaVinkhuyzen/Saldo/issues/new", link.AbsolutePath);
    }

    [Fact]
    public void TitleAndBody_CarryWhatWasWritten_AndWhatSaldoAdds()
    {
        var (title, body) = Read(IssueLink.For(Report(log: ["2026-12-06 10:00 Info Started", "2026-12-06 10:01 Error Boom"])));

        Assert.Equal("Filter forgets the year", title);
        Assert.Contains("### What happened\n\nThe filter forgets the year.", body);
        Assert.Contains("1. Open the Ledger\n2. Filter", body);
        Assert.Contains("### What I expected\n\n_Not given._", body);
        Assert.Contains("- Saldo 0.6.0", body);
        Assert.Contains("- Microsoft Windows 10.0.26100 (X64)", body);
        Assert.Contains("2026-12-06 10:01 Error Boom", body);
    }

    [Fact]
    public void WithoutALog_ThereIsNoLogSection()
    {
        var (_, body) = Read(IssueLink.For(Report()));

        Assert.DoesNotContain("log", body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ALongLog_IsCutFromItsOldestLine_SoTheLinkFits()
    {
        var log = Enumerable.Range(1, 400).Select(i => $"line {i:000} " + new string('x', 60)).ToList();

        var link = IssueLink.For(Report(log: log));
        var (_, body) = Read(link);

        Assert.True(link.AbsoluteUri.Length <= IssueLink.MaxLength);
        Assert.Contains("line 400", body);
        Assert.DoesNotContain("line 001", body);
        Assert.Contains("The filter forgets the year.", body);
    }

    [Fact]
    public void AVeryLongText_IsShortened_SoTheLinkStillOpens()
    {
        var link = IssueLink.For(Report(whatHappened: string.Concat(Enumerable.Repeat("Ä é 🙂 ", 3000))));

        Assert.True(link.AbsoluteUri.Length <= IssueLink.MaxLength);
        Assert.Contains("…", Read(link).Body);
    }

    [Fact]
    public void AFenceInTheLog_CannotEndTheBlockEarly()
    {
        var (_, body) = Read(IssueLink.For(Report(log: ["before ``` after"])));

        Assert.Contains("before ''' after", body);
    }

    [Fact]
    public void ReadLogTail_TakesTheLastLines_ReachingIntoTheOneBefore()
    {
        var folder = Path.Combine(Path.GetTempPath(), "saldo-tests-issue", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var log = Path.Combine(folder, "saldo.log");
        File.WriteAllLines(log + ".1", ["old 1", "old 2", "old 3"]);
        File.WriteAllLines(log, ["new 1", "new 2"]);

        Assert.Equal(["old 2", "old 3", "new 1", "new 2"], IssueLink.ReadLogTail(log, 4));
        Assert.Empty(IssueLink.ReadLogTail(Path.Combine(folder, "none.log")));
    }
}
