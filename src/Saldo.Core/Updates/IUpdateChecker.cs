namespace Saldo.Core.Updates;

public enum UpdateOutcome
{
    /// <summary>The newest release is the version running, or older.</summary>
    UpToDate,

    /// <summary>A newer release is published.</summary>
    Available,

    /// <summary>No answer: offline, no route, or too slow. Said when the user asked; silent on start.</summary>
    NoConnection,

    /// <summary>An answer that could not be used: an error status, text that is not a release, a tag that is not a version.</summary>
    Failed,
}

/// <summary>What a check found. <paramref name="LatestVersion"/> and <paramref name="ReleasePage"/> are set only when <see cref="UpdateOutcome.Available"/>.</summary>
public sealed record UpdateCheckResult(UpdateOutcome Outcome, string? LatestVersion = null, string? ReleasePage = null);

/// <summary>Asks where the newest Saldo is. It never installs anything and never throws for a network or an answer that goes wrong.</summary>
public interface IUpdateChecker
{
    /// <summary>Compares <paramref name="currentVersion"/> ("0.5.0") with the newest published release.</summary>
    Task<UpdateCheckResult> CheckAsync(string currentVersion, CancellationToken ct = default);
}
