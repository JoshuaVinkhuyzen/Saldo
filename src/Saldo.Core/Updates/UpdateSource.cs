namespace Saldo.Core.Updates;

/// <summary>
/// Where Saldo looks for the newest version: the latest release of the public
/// repository. <see cref="Repository"/> is the one constant to change if it is named otherwise.
/// Up to 0.6.0 it was called Saldo-releases, and those versions still ask there: GitHub sends them
/// on to the new name, so never make another repository with the old one.
/// </summary>
/// <param name="LatestRelease">The address that answers with the newest published release, as GitHub's API does.</param>
/// <param name="ReleasesPage">The page people download from, for when an answer names none we can use.</param>
public sealed record UpdateSource(Uri LatestRelease, Uri ReleasesPage)
{
    /// <summary>The repository the downloads are attached to, as "owner/name".</summary>
    public const string Repository = "JoshuaVinkhuyzen/Saldo";

    /// <summary>Points the check somewhere else, a stand-in on this computer for instance, to try the notice without a real release.</summary>
    public const string OverrideVariable = "SALDO_UPDATE_URL";

    public static UpdateSource Default { get; } = new(
        new Uri($"https://api.github.com/repos/{Repository}/releases/latest"),
        new Uri($"https://github.com/{Repository}/releases/latest"));

    /// <summary>The default, or the address in <see cref="OverrideVariable"/> when that is an http or https address.</summary>
    public static UpdateSource FromEnvironment()
    {
        var text = Environment.GetEnvironmentVariable(OverrideVariable);
        return Uri.TryCreate(text, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https"
            ? new UpdateSource(uri, uri)
            : Default;
    }

    /// <summary>
    /// Whether a link out of an answer may be opened for the user: https, or http when the check
    /// itself talks to this computer (a stand-in). Anything else is not followed.
    /// </summary>
    public bool IsSafeToOpen(Uri link) =>
        link.IsAbsoluteUri && (link.Scheme == "https" || (link.Scheme == "http" && LatestRelease.IsLoopback));
}
