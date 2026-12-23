using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Saldo.Presentation.Tests.TestSupport;
using Saldo.Presentation.ViewModels;

namespace Saldo.Presentation.Tests;

/// <summary>Saldo's licence (GPL 3.0) and those of the font and the libraries, inside the app.</summary>
public sealed class LicencesTests : ViewModelTest
{
    [Fact]
    public void EachText_IsBuiltIn()
    {
        Assert.Contains("Copyright (C) 2026 Joshua van Saarloos Vinkhuyzen", LicencesViewModel.Read(LicenceText.Saldo));
        Assert.Contains("Google Play services", LicencesViewModel.Read(LicenceText.Saldo));
        Assert.Contains("Version 3, 29 June 2007", LicencesViewModel.Read(LicenceText.Gpl));
        Assert.Contains("SIL OPEN FONT LICENSE", LicencesViewModel.Read(LicenceText.ThirdParty));
    }

    [Fact]
    public void ChoosingAnotherText_ShowsIt()
    {
        var dialog = new LicencesViewModel();
        Assert.Equal("Saldo", dialog.Paragraphs[0]);
        Assert.Contains(dialog.Paragraphs, p => p.StartsWith("- Google Play services", StringComparison.Ordinal) && p.Split('\n').Length == 3);

        var changed = new List<string?>();
        dialog.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        dialog.Shown = LicenceText.Gpl;

        Assert.Contains(nameof(LicencesViewModel.Paragraphs), changed);
        Assert.Contains("GNU GENERAL PUBLIC LICENSE", dialog.Paragraphs[0]);
        // A paragraph of full lines is one line, so a phone wraps it once.
        Assert.Contains(dialog.Paragraphs, p => p.StartsWith("The GNU General Public License is a free, copyleft license for", StringComparison.Ordinal) && !p.Contains('\n'));
    }

    /// <summary>A package added without <c>python tools/notices.py</c> would ship without its licence.</summary>
    [Fact]
    public void EveryPackageThatShips_IsInTheNotices()
    {
        var notices = LicencesViewModel.Read(LicenceText.ThirdParty);
        var source = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(ThisFile())!, ".."));
        // Design is for building only; the bundled SQLite of Microsoft's is left out of the Android app.
        string[] notShipped = ["Microsoft.EntityFrameworkCore.Design", "SQLitePCLRaw.lib.e_sqlite3.android"];
        // A package that only brings others in is not in a build itself.
        string[] onlyBringsOthers = ["Microsoft.EntityFrameworkCore.Sqlite"];

        var missing = Directory.GetFiles(source, "*.csproj", SearchOption.AllDirectories)
            .Where(project => !project.EndsWith(".Tests.csproj", StringComparison.Ordinal))
            .SelectMany(project => Regex.Matches(File.ReadAllText(project), "<PackageReference Include=\"([^\"]+)\"").Select(m => m.Groups[1].Value))
            .Except([.. notShipped, .. onlyBringsOthers])
            .Where(package => !Regex.IsMatch(notices, $"^{Regex.Escape(package)} [0-9]", RegexOptions.Multiline))
            .ToList();

        Assert.True(missing.Count == 0, $"Run python tools/notices.py (see its top): {string.Join(", ", missing)}");
    }

    private static string ThisFile([CallerFilePath] string path = "") => path;
}
