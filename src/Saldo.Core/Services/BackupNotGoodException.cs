namespace Saldo.Core.Services;

/// <summary>
/// The backup before an update could not be made, or is not a faithful copy of the data in use.
/// Never shown as it is: it means "no update", which startup tells the user in its own words.
/// </summary>
public sealed class BackupNotGoodException : Exception
{
    public BackupNotGoodException(string message)
        : base(message)
    {
    }

    public BackupNotGoodException(string message, Exception inner)
        : base(message, inner)
    {
    }
}
