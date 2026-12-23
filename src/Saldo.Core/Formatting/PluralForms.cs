namespace Saldo.Core.Formatting;

/// <summary>
/// Which plural form a number takes in a language. English and Dutch have two ("1 month",
/// "6 months"); Russian has three and Arabic six. A
/// translation that needs more than two forms lists them all, separated by '|', in the order
/// given here, and <see cref="Index"/> picks one.
/// </summary>
public static class PluralForms
{
    /// <summary>
    /// The position of the form for <paramref name="count"/> among the forms a language has:
    /// <list type="bullet">
    /// <item>Russian — one | few | many: "{0} месяц|{0} месяца|{0} месяцев";</item>
    /// <item>Arabic — zero | one | two | few | many | other;</item>
    /// <item>French and Portuguese — one | other, where zero counts as one: "0 mois", "0 entrée";</item>
    /// <item>any other language — one | other.</item>
    /// </list>
    /// </summary>
    public static int Index(string? languageTag, int count)
    {
        var n = Math.Abs((long)count);
        var language = (languageTag ?? string.Empty).Split('-')[0].ToLowerInvariant();

        switch (language)
        {
            case "ru":
                if (n % 10 == 1 && n % 100 != 11)
                {
                    return 0;
                }

                return n % 10 is >= 2 and <= 4 && n % 100 is not (>= 12 and <= 14) ? 1 : 2;

            case "ar":
                return n switch
                {
                    0 => 0,
                    1 => 1,
                    2 => 2,
                    _ when n % 100 is >= 3 and <= 10 => 3,
                    _ when n % 100 is >= 11 and <= 99 => 4,
                    _ => 5,
                };

            case "fr" or "pt":
                return n <= 1 ? 0 : 1;

            default:
                return n == 1 ? 0 : 1;
        }
    }
}
