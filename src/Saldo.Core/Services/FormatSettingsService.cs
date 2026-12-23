using Saldo.Core.Formatting;

namespace Saldo.Core.Services;

public class FormatSettingsService(ISettingsService settings) : IFormatSettingsService
{
    private const string Prefix = "Format.";

    public async Task<FormatSettings> LoadAsync(CancellationToken ct = default) =>
        await LoadStoredAsync(ct) ?? FormatSettings.Default;

    public async Task<FormatSettings?> LoadStoredAsync(CancellationToken ct = default)
    {
        var stored = await settings.GetAllAsync(Prefix, ct);
        if (stored.Count == 0)
        {
            return null;
        }

        var loaded = FromStored(stored);

        // A hand-edited or outdated database must not stop the app from starting.
        return Validate(loaded) is null ? loaded : FormatSettings.Default;
    }

    /// <summary>The formats as stored, one <c>Format.*</c> key per part, a missing part its default. Not yet validated.</summary>
    public static FormatSettings FromStored(IReadOnlyDictionary<string, string> stored)
    {
        var defaults = FormatSettings.Default;
        string? Text(string key) => stored.GetValueOrDefault(key);

        var symbol = Text(SettingKeys.CurrencySymbol) ?? defaults.CurrencySymbol;
        return new FormatSettings
        {
            CurrencySymbol = symbol,
            CurrencyCode = Text(SettingKeys.CurrencyCode) ?? Currencies.FindBySymbol(symbol)?.Code ?? string.Empty,
            SymbolBeforeAmount = SettingsService.Parse(Text(SettingKeys.SymbolBeforeAmount), defaults.SymbolBeforeAmount),
            SpaceBetweenSymbolAndAmount = SettingsService.Parse(Text(SettingKeys.SpaceBetweenSymbolAndAmount), defaults.SpaceBetweenSymbolAndAmount),
            DecimalSeparator = Text(SettingKeys.DecimalSeparator) ?? defaults.DecimalSeparator,

            // Empty is a real value here ("no grouping"), so only a missing key means default.
            GroupSeparator = Text(SettingKeys.GroupSeparator) ?? defaults.GroupSeparator,
            DateFormat = Text(SettingKeys.DateFormat) ?? defaults.DateFormat,

            // Missing in every ledger from before 0.5.0, which keeps the Monday it always had. A
            // value Saldo does not offer falls back on its own, without taking the other parts with it.
            FirstDayOfWeek = ParseFirstDay(Text(SettingKeys.FirstDayOfWeek)) ?? defaults.FirstDayOfWeek,
        };
    }

    public async Task SaveAsync(FormatSettings value, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(value);

        if (Validate(value) is { } problem)
        {
            throw new UserErrorException(problem);
        }

        // One write: the parts only make sense together.
        await settings.SetManyAsync(
            new Dictionary<string, string>
            {
                [SettingKeys.CurrencySymbol] = value.CurrencySymbol.Trim(),
                [SettingKeys.CurrencyCode] = value.CurrencyCode,
                [SettingKeys.SymbolBeforeAmount] = SettingsService.ToText(value.SymbolBeforeAmount),
                [SettingKeys.SpaceBetweenSymbolAndAmount] = SettingsService.ToText(value.SpaceBetweenSymbolAndAmount),
                [SettingKeys.DecimalSeparator] = value.DecimalSeparator,
                [SettingKeys.GroupSeparator] = value.GroupSeparator,
                [SettingKeys.DateFormat] = value.DateFormat,
                [SettingKeys.FirstDayOfWeek] = value.FirstDayOfWeek.ToString(),
            },
            ct);
    }

    /// <summary>Null when the settings can be used; otherwise an English sentence (a translation key) to show the user.</summary>
    public static string? Validate(FormatSettings value)
    {
        if (string.IsNullOrWhiteSpace(value.CurrencySymbol))
        {
            return "Enter a currency symbol.";
        }

        if (value.CurrencySymbol.Trim().Length > 5)
        {
            return "Keep the currency symbol to five characters or fewer.";
        }

        if (value.CurrencySymbol.Any(char.IsDigit))
        {
            return "The currency symbol can't contain digits.";
        }

        if (value.DecimalSeparator is not ("," or "."))
        {
            return "The decimal separator must be a comma or a full stop.";
        }

        if (value.GroupSeparator.Length > 1 || value.GroupSeparator.Any(char.IsDigit))
        {
            return "The thousands separator must be a single character, or none.";
        }

        // Otherwise "1.000" would be ambiguous and typed amounts could not be read back.
        if (value.GroupSeparator == value.DecimalSeparator)
        {
            return "The thousands separator can't be the same as the decimal separator.";
        }

        if (!DateFormats.IsSupported(value.DateFormat))
        {
            return "Choose one of the listed date formats.";
        }

        if (!Weeks.IsOffered(value.FirstDayOfWeek))
        {
            return "Choose one of the listed first days of the week.";
        }

        return null;
    }

    /// <summary>A stored first day of the week ("Sunday"), or null when it is not one Saldo offers. Numbers are not read as days.</summary>
    public static DayOfWeek? ParseFirstDay(string? text) =>
        Weeks.FirstDays.Select(d => (DayOfWeek?)d)
            .FirstOrDefault(d => string.Equals(d.ToString(), text?.Trim(), StringComparison.OrdinalIgnoreCase));
}
