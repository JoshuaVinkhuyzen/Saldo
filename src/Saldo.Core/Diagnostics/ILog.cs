namespace Saldo.Core.Diagnostics;

/// <summary>
/// Where Saldo writes down what went wrong, so a fault leaves something to report. Never amounts,
/// descriptions or names from the ledger: only what happened and where in the code.
/// </summary>
public interface ILog
{
    /// <summary>The file being written to, for "Open the log folder".</summary>
    string FilePath { get; }

    void Info(string message);

    void Error(string message, Exception? exception = null);
}
