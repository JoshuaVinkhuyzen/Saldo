using CommunityToolkit.Mvvm.ComponentModel;
using Saldo.Core;
using Saldo.Core.Entities;
using Saldo.Core.Formatting;
using Saldo.Core.Rates;
using Saldo.Presentation.Localization;
using Saldo.Presentation.Services;

namespace Saldo.Presentation.ViewModels;

/// <summary>
/// The currency of the amount in a dialog: the main one until another is picked. With another, the
/// rate shows: the European Central Bank's for the amount's day, which can be typed over (a bank
/// charges its own). The dialog keeps the amount's text; this turns the amount into the main
/// currency. Used by the entry and the valuation dialogs.
/// </summary>
public partial class AmountCurrencyViewModel : ObservableObject
{
    /// <summary>A rate worth less than this is shown the other way round: "1 EUR = 19500 IDR", not "1 IDR = 0,0000513 EUR".</summary>
    private const decimal TurnBelow = 0.01m;

    private const int RateDigits = 6;

    private const decimal LargestRate = 1_000_000_000m;

    private readonly IExchangeRates? _rates;
    private readonly IValueFormatter _format;

    // The row being edited, as it was: while nothing about the amount changes, neither does what it
    // was converted to, though the rate shown is rounded.
    private readonly IConvertedAmount? _stored;
    private readonly DateOnly? _storedDate;
    private DateOnly? _date;
    private int _load;
    private bool _fillingRate;
    private bool _rateTyped;
    private bool _rateIsStored;

    public AmountCurrencyViewModel(IExchangeRates? rates, IValueFormatter formatter, DateOnly? date, IConvertedAmount? stored = null)
    {
        _rates = rates;
        _format = formatter;
        _date = date;
        _currencyCode = OwnCode ?? string.Empty;
        _currencySymbol = formatter.Settings.CurrencySymbol;

        if (stored is { OriginalCurrency: { } code, OriginalAmount: { } original } && Currencies.FindByCode(code) is { } currency)
        {
            _stored = stored;
            _storedDate = stored.Date;
            _currencyCode = currency.Code;
            _currencySymbol = currency.Symbol;
            if (IsForeign && original > 0m && stored.MainAmount > 0m)
            {
                ShowRate(stored.MainAmount / original);
                RateNote = Loc.T("The rate it was saved with.");
                _rateIsStored = true;
            }
            else
            {
                Ready = LoadRateAsync();
            }
        }
    }

    /// <summary>The amount in the main currency may have changed: the dialog's preview follows.</summary>
    public event EventHandler? Changed;

    /// <summary>The rate lookup under way, or the last one.</summary>
    public Task Ready { get; private set; } = Task.CompletedTask;

    /// <summary>The main currency's code; null for a symbol of the user's own, which has no rates.</summary>
    private string? OwnCode => _format.Settings.ListedCurrency?.Code;

    private string OwnName => OwnCode ?? _format.Settings.CurrencySymbol;

    /// <summary>Whether another currency can be picked at all.</summary>
    public bool CanChoose => _rates is not null && OwnCode is not null;

    /// <summary>The amount is in another currency than the main one.</summary>
    public bool IsForeign => CurrencyCode.Length > 0 && CurrencyCode != OwnCode;

    [ObservableProperty]
    private string _currencySymbol;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsForeign), nameof(RateBefore), nameof(RateAfter))]
    private string _currencyCode;

    [ObservableProperty]
    private string _rateText = string.Empty;

    [ObservableProperty]
    private bool _rateInvalid;

    /// <summary>True while the rate says what one of the main currency is worth in the other.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RateBefore), nameof(RateAfter))]
    private bool _isTurned;

    /// <summary>Where the rate comes from and of which day, or why there is none.</summary>
    [ObservableProperty]
    private string? _rateNote;

    /// <summary>"1 GBP =" before the rate box, and "EUR" after it.</summary>
    public string RateBefore => $"1 {(IsTurned ? OwnName : CurrencyCode)} =";

    public string RateAfter => IsTurned ? CurrencyCode : OwnName;

    /// <summary>The day the amount is of. Another day is another rate, unless one was typed.</summary>
    public DateOnly? Date
    {
        get => _date;
        set
        {
            if (_date == value)
            {
                return;
            }

            _date = value;
            if (IsForeign && !_rateTyped && value is not null)
            {
                Ready = LoadRateAsync();
            }
        }
    }

    partial void OnCurrencyCodeChanged(string value) => Ready = LoadRateAsync();

    partial void OnRateTextChanged(string value)
    {
        RateInvalid = false;
        if (!_fillingRate)
        {
            _rateTyped = true;
            _rateIsStored = false;
            RateNote = Loc.T("Your own rate.");
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void FillRate(string text)
    {
        _fillingRate = true;
        RateText = text;
        _fillingRate = false;
    }

    private void ShowRate(decimal rate)
    {
        IsTurned = rate < TurnBelow;
        FillRate(Write(IsTurned ? 1m / rate : rate));
    }

    private async Task LoadRateAsync()
    {
        var load = ++_load;
        _rateTyped = false;
        _rateIsStored = false;
        RateNote = null;
        IsTurned = false;
        FillRate(string.Empty);
        Changed?.Invoke(this, EventArgs.Empty);
        if (!IsForeign)
        {
            return;
        }

        if (_rates is null || OwnCode is not { } own || Date is not { } date)
        {
            RateNote = Loc.T("Type the rate.");
            return;
        }

        RateNote = Loc.T("Getting the rate…");
        RateResult result;
        try
        {
            result = await _rates.GetAsync(CurrencyCode, own, date);
        }
        catch (Exception ex)
        {
            Errors.Note("An exchange rate could not be read.", ex);
            result = new RateResult(RateOutcome.NoConnection);
        }

        // Another currency or day was picked, or a rate typed, before the answer came.
        if (load != _load || _rateTyped)
        {
            return;
        }

        switch (result.Outcome)
        {
            case RateOutcome.Found:
                ShowRate(result.Rate);
                RateNote = result.IsOld
                    ? Loc.F("The European Central Bank's rate of {0}, the newest Saldo has while you are offline. You can type over it.", _format.FormatMediumDate(result.Date))
                    : Loc.F("The European Central Bank's rate of {0}. You can type over it, with your bank's rate for instance.", _format.FormatMediumDate(result.Date));
                break;
            case RateOutcome.NotPublished:
                RateNote = Loc.F("The European Central Bank has no rate for {0} on that day. Type the rate yourself.", CurrencyCode);
                break;
            default:
                RateNote = Loc.T("Saldo could not get the rate. Type it yourself, or try again when you are online.");
                break;
        }
    }

    /// <summary>A rate as it is typed: six figures that count, no grouping, no zeros at the end.</summary>
    private string Write(decimal rate)
    {
        var decimals = RateDigits - 1;
        for (var size = rate; size >= 10m && decimals > 0; size /= 10m)
        {
            decimals--;
        }

        for (var size = rate; size < 1m && decimals < 12; size *= 10m)
        {
            decimals++;
        }

        var text = _format.FormatNumber(rate, decimals);
        if (_format.Settings.GroupSeparator is { Length: > 0 } group)
        {
            text = text.Replace(group, string.Empty, StringComparison.Ordinal);
        }

        return decimals > 0 ? text.TrimEnd('0').TrimEnd(_format.Settings.DecimalSeparator[0]) : text;
    }

    /// <summary>
    /// What <paramref name="amount"/> is in the main currency, in whole cents: itself when that is
    /// its currency. Null while there is no usable rate, or when the outcome is one Saldo can't keep.
    /// </summary>
    public decimal? ToMain(decimal amount)
    {
        if (!IsForeign)
        {
            return amount;
        }

        if (_rateIsStored && _stored is { } stored && stored.OriginalAmount == Money.Round(amount) && stored.OriginalCurrency == CurrencyCode && Date == _storedDate)
        {
            return stored.MainAmount;
        }

        if (!_format.TryParseNumber(RateText, out var rate) || rate is <= 0m or > LargestRate)
        {
            return null;
        }

        try
        {
            var converted = Money.Round(IsTurned ? amount / rate : amount * rate);
            return converted > Money.Largest || (converted == 0m && amount > 0m) ? null : converted;
        }
        catch (OverflowException)
        {
            return null;
        }
    }

    /// <summary>
    /// What a dialog says under its amount: "= € 12,50", or "£ 40,00 = € 46,00". Null while there is
    /// nothing to say.
    /// </summary>
    public string? Describe(decimal amount) =>
        !IsForeign ? "= " + _format.FormatMoney(Money.Round(amount))
        : ToMain(amount) is { } main ? $"{_format.FormatMoneyIn(amount, CurrencyCode)} = {_format.FormatMoney(main)}"
        : null;

    /// <summary>Marks the rate and says what is wrong with it, after <see cref="ToMain"/> gave nothing.</summary>
    public string Complain()
    {
        RateInvalid = true;
        return _format.TryParseNumber(RateText, out var rate) && rate > 0m
            ? Loc.T("With that rate the amount is too small or too large for Saldo. Check the rate.")
            : Loc.T("Enter the exchange rate: a number above zero.");
    }
}
