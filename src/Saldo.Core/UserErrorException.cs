namespace Saldo.Core;

/// <summary>
/// Something the user can put right: a missing name, an amount that is too large, a name already
/// taken. <see cref="Key"/> is the English sentence with numbered placeholders — which is also its
/// translation key, as everywhere in Saldo — and <see cref="Args"/> what fills them, so the UI can
/// show the sentence in its own language and write amounts and dates its own way.
/// <see cref="Exception.Message"/> is the plain English, for logs and tests.
/// </summary>
/// <remarks>
/// Anything else a service throws is a fault, not a user error: the UI logs it and says that
/// something went wrong, rather than showing an exception's text.
/// </remarks>
public sealed class UserErrorException : Exception
{
    public UserErrorException(string key, params object?[] args)
        : base(args.Length == 0 ? key : string.Format(System.Globalization.CultureInfo.InvariantCulture, key, args))
    {
        Key = key;
        Args = args;
    }

    /// <summary>The English sentence, with {0}-style placeholders. Also the translation key.</summary>
    public string Key { get; }

    public IReadOnlyList<object?> Args { get; }
}
