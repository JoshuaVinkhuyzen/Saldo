using System.Globalization;
using System.Text;

namespace Saldo.Core.Diagnostics;

/// <summary>
/// A plain text log in the data folder. One line per event, an exception's type, message and stack
/// underneath. Kept small: past <see cref="MaxBytes"/> the file becomes "saldo.log.1" (replacing
/// the previous one) and a new file starts. Writing never throws — a log that can take the app
/// down is worse than none.
/// </summary>
public sealed class FileLog : ILog
{
    private const long MaxBytes = 512 * 1024;

    private readonly object _gate = new();

    public FileLog(string directory)
    {
        FilePath = Path.Combine(directory, "saldo.log");
    }

    public string FilePath { get; }

    public void Info(string message) => Write("INFO ", message, null);

    public void Error(string message, Exception? exception = null) => Write("ERROR", message, exception);

    private void Write(string level, string message, Exception? exception)
    {
        try
        {
            var text = new StringBuilder()
                .Append(DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss'Z'", CultureInfo.InvariantCulture))
                .Append(' ').Append(level).Append(' ').AppendLine(message);

            if (exception is not null)
            {
                text.AppendLine(exception.ToString());
            }

            lock (_gate)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                var file = new FileInfo(FilePath);
                if (file.Exists && file.Length > MaxBytes)
                {
                    File.Move(FilePath, FilePath + ".1", overwrite: true);
                }

                File.AppendAllText(FilePath, text.ToString(), Encoding.UTF8);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            // Nowhere left to say so.
        }
    }
}

/// <summary>A log that keeps nothing: for tests and tools.</summary>
public sealed class NullLog : ILog
{
    public static NullLog Instance { get; } = new();

    public string FilePath => string.Empty;

    public void Info(string message)
    {
    }

    public void Error(string message, Exception? exception = null)
    {
    }
}
