namespace Saldo.Core.Cloud;

/// <summary>
/// A file was locked with a key this passphrase does not give: a wrong passphrase, or one made with
/// an earlier passphrase or on another device. Never a damaged file (<see cref="CloudFileException"/>).
/// </summary>
public sealed class WrongPassphraseException() : Exception("The file was locked with another passphrase.");

/// <summary>What is wrong with an encrypted file, when the key is not the problem.</summary>
public enum CloudFileFault
{
    /// <summary>The right key, but the file is not as it was written: cut off, or changed.</summary>
    Damaged,

    /// <summary>Not one of Saldo's encrypted files at all.</summary>
    NotSaldo,

    /// <summary>Written by a newer Saldo in a format this one cannot read.</summary>
    FromNewerVersion,
}

public sealed class CloudFileException(CloudFileFault fault, string message, Exception? inner = null) : Exception(message, inner)
{
    public CloudFileFault Fault { get; } = fault;
}

/// <summary>Why the cloud could not be reached or used. Each is said differently, and only some are worth trying again.</summary>
public enum CloudProblem
{
    /// <summary>No connection, a time-out, or the service is down for a while: it waits and tries again later.</summary>
    Offline,

    /// <summary>The sign-in was withdrawn or expired: the user has to sign in again.</summary>
    NotSignedIn,

    /// <summary>The storage is full.</summary>
    Full,

    /// <summary>The file asked for is not there.</summary>
    NotFound,

    /// <summary>Anything else the storage refused.</summary>
    Refused,

    /// <summary>The user's own server showed a certificate that isn't trusted: renewed since, or another network's.</summary>
    Untrusted,
}

/// <summary>Something between Saldo and the storage went wrong. The message is for the log only: plain English, no names or amounts.</summary>
public sealed class CloudStorageException(CloudProblem problem, string message, Exception? inner = null) : Exception(message, inner)
{
    public CloudProblem Problem { get; } = problem;
}
