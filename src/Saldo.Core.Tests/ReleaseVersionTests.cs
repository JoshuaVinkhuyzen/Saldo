using Saldo.Core.Updates;

namespace Saldo.Core.Tests;

/// <summary>A release tag as a version, and which of two is newer (0.5.0 update check).</summary>
public sealed class ReleaseVersionTests
{
    [Theory]
    [InlineData("v0.5.0", 0, 5, 0)]
    [InlineData("0.5.0", 0, 5, 0)]
    [InlineData("V1.2.3", 1, 2, 3)]
    [InlineData("0.5", 0, 5, 0)]
    [InlineData(" v10.0.1 ", 10, 0, 1)]
    public void ReadsATagAsAVersion(string text, int major, int minor, int build)
    {
        Assert.True(ReleaseVersion.TryParse(text, out var version));
        Assert.Equal(new Version(major, minor, build, 0), version);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("v")]
    [InlineData("latest")]
    [InlineData("v1")]
    [InlineData("v0.5.0-beta")]
    [InlineData("v0.5.0+build7")]
    [InlineData("0..5")]
    [InlineData("v0.5.x")]
    [InlineData("1.2.3.4.5")]
    [InlineData("-1.0.0")]
    [InlineData("v99999999.0.0")]
    public void RefusesWhatIsNotPlainNumbers(string? text)
    {
        Assert.False(ReleaseVersion.TryParse(text, out _));
    }

    [Theory]
    [InlineData("v0.10.0", "0.9.0")]
    [InlineData("v0.5.1", "0.5.0")]
    [InlineData("v1.0.0", "0.99.99")]
    [InlineData("v0.5.0.1", "0.5.0")]
    public void ComparesNumberByNumber_NotLetterByLetter(string newer, string older)
    {
        Assert.True(ReleaseVersion.TryParse(newer, out var a));
        Assert.True(ReleaseVersion.TryParse(older, out var b));
        Assert.True(a > b, $"{newer} should be newer than {older}");
    }

    [Fact]
    public void AMissingNumberCountsAsZero_SoTheSameVersionIsEqual()
    {
        Assert.True(ReleaseVersion.TryParse("v0.5", out var short1));
        Assert.True(ReleaseVersion.TryParse("0.5.0", out var long1));
        Assert.Equal(long1, short1);
    }

    [Fact]
    public void WritesAVersionAsPeopleSayIt()
    {
        Assert.Equal("0.5.0", ReleaseVersion.Format(new Version(0, 5, 0, 0)));
        Assert.Equal("0.5.0.1", ReleaseVersion.Format(new Version(0, 5, 0, 1)));
    }

    [Theory]
    [InlineData("https://github.com/x/y/releases/tag/v1", "https://api.github.com/repos/x/y/releases/latest", true)]
    [InlineData("http://github.com/x/y", "https://api.github.com/repos/x/y/releases/latest", false)]
    [InlineData("javascript:alert(1)", "https://api.github.com/repos/x/y/releases/latest", false)]
    [InlineData("file:///C:/Windows/System32/calc.exe", "https://api.github.com/repos/x/y/releases/latest", false)]
    [InlineData("http://localhost:5000/release", "http://localhost:5000/latest", true)]
    [InlineData("http://example.com/release", "http://localhost:5000/latest", true)]
    public void OnlyAWebPageIsOpenedForTheUser(string link, string endpoint, bool expected)
    {
        var source = new UpdateSource(new Uri(endpoint), new Uri("https://github.com/x/y/releases/latest"));

        Assert.Equal(expected, source.IsSafeToOpen(new Uri(link)));
    }

    [Fact]
    public void TheDefaultSourceIsThePublicRepository()
    {
        Assert.Equal($"https://api.github.com/repos/{UpdateSource.Repository}/releases/latest", UpdateSource.Default.LatestRelease.AbsoluteUri);
        Assert.Equal($"https://github.com/{UpdateSource.Repository}/releases/latest", UpdateSource.Default.ReleasesPage.AbsoluteUri);
    }
}
