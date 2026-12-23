using Saldo.Presentation.Localization;
using Saldo.Core;
using Saldo.Core.Diagnostics;
using Saldo.Core.Formatting;

namespace Saldo.Presentation.Services;

/// <summary>
/// Turns an exception into what the user reads. A <see cref="UserErrorException"/> is something
/// they can put right, and is shown in their language with amounts and dates written their way.
/// Anything else is a fault: it goes to the log, and the screen says only that something went
/// wrong and where the details are — never an exception's own text.
/// </summary>
public static class Errors
{
    /// <summary>Where faults are written. Set at startup; a log that keeps nothing until then.</summary>
    public static ILog Log { get; set; } = NullLog.Instance;

    /// <summary>
    /// What writes the amounts and dates in a message the user's way. Set at startup to the app's
    /// one formatter; the defaults until then, so a message can always be written.
    /// </summary>
    public static IValueFormatter Formatter { get; set; } = new ValueFormatter();

    public static string Describe(Exception exception)
    {
        if (exception is UserErrorException userError)
        {
            return Loc.F(userError.Key, userError.Args.Select(Present).ToArray());
        }

        Log.Error("An operation failed.", exception);
        return Loc.T("Something went wrong, and Saldo wrote down what. The log is under Settings, Help.");
    }

    /// <summary>Notes a fault that the user does not need to hear about.</summary>
    public static void Note(string what, Exception exception) => Log.Error(what, exception);

    private static object? Present(object? argument) => argument switch
    {
        decimal amount => Formatter.FormatMoney(amount),
        DateOnly date => Formatter.FormatDate(date),
        _ => argument,
    };
}
