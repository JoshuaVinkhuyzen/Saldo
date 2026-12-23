namespace Saldo.Core.Formatting;

/// <summary>A currency as the picker shows it: the symbol Saldo writes, its name and ISO code, and words to find it by.</summary>
public sealed record Currency(string Code, string Symbol, string Name, string SearchWords)
{
    /// <summary>"€  Euro (EUR)".</summary>
    public string Label => $"{Symbol}  {Name} ({Code})";

    // What a screen reader announces for the item, rather than the record's code-like default.
    public override string ToString() => $"{Name} ({Code})";
}

/// <summary>
/// The currencies offered in Settings, most used first, each with the symbol people write in that
/// country (so several dollars are just "$" — the name tells them apart) and search words: country
/// names, other spellings and the Dutch name, so "euro", "rupia", "Indonesia" or "IDR" all find
/// what they should. Saldo has one currency and no exchange rates; this only chooses the symbol.
/// </summary>
public static class Currencies
{
    public static IReadOnlyList<Currency> All { get; } =
    [
        new("EUR", "€", "Euro", "eurozone europe netherlands nederland germany duitsland france frankrijk belgium belgie spain italy ireland austria finland portugal greece"),
        new("USD", "$", "US dollar", "united states america usa amerikaanse dollar"),
        new("GBP", "£", "British pound", "pound sterling united kingdom uk britain england brits pond"),
        new("JPY", "¥", "Japanese yen", "japan japanse yen"),
        new("CNY", "¥", "Chinese yuan", "renminbi rmb china chinese yuan"),
        new("INR", "₹", "Indian rupee", "india indiase roepie rupia rupees"),
        new("IDR", "Rp", "Indonesian rupiah", "indonesia indonesische roepia rupia rupiah"),
        new("CHF", "CHF", "Swiss franc", "switzerland zwitserland zwitserse frank"),
        new("CAD", "$", "Canadian dollar", "canada canadese dollar"),
        new("AUD", "$", "Australian dollar", "australia australische dollar"),
        new("NZD", "$", "New Zealand dollar", "new zealand nieuw-zeeland kiwi"),
        new("SEK", "kr", "Swedish krona", "sweden zweden zweedse kroon kronor"),
        new("NOK", "kr", "Norwegian krone", "norway noorwegen noorse kroon kroner"),
        new("DKK", "kr.", "Danish krone", "denmark denemarken deense kroon kroner"),
        new("ISK", "kr", "Icelandic króna", "iceland ijsland ijslandse kroon"),
        new("PLN", "zł", "Polish złoty", "poland polen poolse zloty"),
        new("CZK", "Kč", "Czech koruna", "czech republic tsjechie tsjechische kroon"),
        new("HUF", "Ft", "Hungarian forint", "hungary hongarije hongaarse forint"),
        new("RON", "lei", "Romanian leu", "romania roemenie roemeense leu"),
        new("BGN", "лв", "Bulgarian lev", "bulgaria bulgarije bulgaarse lev"),
        new("RSD", "дин.", "Serbian dinar", "serbia servie servische dinar"),
        new("TRY", "₺", "Turkish lira", "turkey turkije turkse lira"),
        new("RUB", "₽", "Russian rouble", "russia rusland russische roebel ruble"),
        new("UAH", "₴", "Ukrainian hryvnia", "ukraine oekraine oekraiense hryvnia grivna"),
        new("ILS", "₪", "Israeli new shekel", "israel israelische sjekel shekel"),
        new("AED", "د.إ", "UAE dirham", "united arab emirates verenigde arabische emiraten dubai dirham"),
        new("SAR", "﷼", "Saudi riyal", "saudi arabia saoedi-arabie saoedische rial riyal"),
        new("QAR", "﷼", "Qatari riyal", "qatar qatarese rial riyal"),
        new("EGP", "E£", "Egyptian pound", "egypt egypte egyptisch pond"),
        new("MAD", "د.م.", "Moroccan dirham", "morocco marokko marokkaanse dirham"),
        new("NGN", "₦", "Nigerian naira", "nigeria nigeriaanse naira"),
        new("KES", "KSh", "Kenyan shilling", "kenya kenia keniaanse shilling"),
        new("ZAR", "R", "South African rand", "south africa zuid-afrika zuid-afrikaanse rand"),
        new("GHS", "₵", "Ghanaian cedi", "ghana ghanese cedi"),
        new("BRL", "R$", "Brazilian real", "brazil brazilie braziliaanse real reais"),
        new("MXN", "$", "Mexican peso", "mexico mexicaanse peso"),
        new("ARS", "$", "Argentine peso", "argentina argentinie argentijnse peso"),
        new("CLP", "$", "Chilean peso", "chile chili chileense peso"),
        new("COP", "$", "Colombian peso", "colombia colombiaanse peso"),
        new("PEN", "S/", "Peruvian sol", "peru peruaanse sol"),
        new("SRD", "$", "Surinamese dollar", "suriname surinaamse dollar"),
        new("ANG", "ƒ", "Netherlands Antillean guilder", "curacao curaçao sint maarten antilliaanse gulden"),
        new("AWG", "ƒ", "Aruban florin", "aruba arubaanse florin gulden"),
        new("KRW", "₩", "South Korean won", "south korea zuid-korea koreaanse won"),
        new("TWD", "NT$", "New Taiwan dollar", "taiwan taiwanese dollar"),
        new("HKD", "HK$", "Hong Kong dollar", "hong kong dollar"),
        new("SGD", "S$", "Singapore dollar", "singapore singaporese dollar"),
        new("MYR", "RM", "Malaysian ringgit", "malaysia maleisie maleisische ringgit"),
        new("THB", "฿", "Thai baht", "thailand thaise baht"),
        new("VND", "₫", "Vietnamese đồng", "vietnam vietnamese dong"),
        new("PHP", "₱", "Philippine peso", "philippines filipijnen filipijnse peso"),
        new("PKR", "Rs", "Pakistani rupee", "pakistan pakistaanse roepie rupia rupees"),
        new("BDT", "৳", "Bangladeshi taka", "bangladesh bengaalse taka"),
        new("LKR", "Rs", "Sri Lankan rupee", "sri lanka srilankaanse roepie rupia"),
        new("NPR", "Rs", "Nepalese rupee", "nepal nepalese roepie rupia"),
        new("IRR", "﷼", "Iranian rial", "iran iraanse rial"),
        new("KZT", "₸", "Kazakhstani tenge", "kazakhstan kazachstan tenge"),
    ];

    /// <summary>The currency with this ISO 4217 code ("EUR"), or null when it is not in the list.</summary>
    public static Currency? FindByCode(string? code) =>
        All.FirstOrDefault(c => string.Equals(c.Code, code?.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>The currency whose symbol is <paramref name="symbol"/>, preferring the earlier (more used) one; null for a symbol not in the list.</summary>
    public static Currency? FindBySymbol(string? symbol) =>
        All.FirstOrDefault(c => string.Equals(c.Symbol, symbol?.Trim(), StringComparison.Ordinal));

    /// <summary>
    /// Every currency whose name, code, symbol or search words contain each word typed, ignoring
    /// case and accents ("Rupia" finds the rupiah, "zloty" finds złoty). Empty text returns all.
    /// Best matches first: the code itself, then a word of the name starting with what was typed,
    /// then anything else — so "rupia" puts the Indonesian rupiah above the rupees that merely
    /// list "rupia" as another spelling.
    /// </summary>
    public static IReadOnlyList<Currency> Search(string? text)
    {
        var words = Fold(text).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0)
        {
            return All;
        }

        return All
            .Where(c =>
            {
                var haystack = Fold($"{c.Name} {c.Code} {c.Symbol} {c.SearchWords}");
                return words.All(haystack.Contains);
            })
            .OrderBy(c => Rank(c, words))
            .ToList();
    }

    private static int Rank(Currency currency, string[] words)
    {
        if (words.Length == 1 && Fold(currency.Code) == words[0])
        {
            return 0;
        }

        var nameWords = Fold(currency.Name).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.All(w => nameWords.Any(n => n.StartsWith(w, StringComparison.Ordinal))))
        {
            return 1;
        }

        return Fold(currency.Name).Contains(words[0], StringComparison.Ordinal) ? 2 : 3;
    }

    /// <summary>Lower case without accents, so search ignores both: the same folding as every search in Saldo.</summary>
    private static string Fold(string? text) => TextQuery.Fold(text);
}
