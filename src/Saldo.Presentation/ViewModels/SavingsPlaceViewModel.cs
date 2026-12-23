using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Saldo.Core;
using Saldo.Core.Entities;
using Saldo.Core.Formatting;
using Saldo.Core.Rates;

namespace Saldo.Presentation.ViewModels;

/// <summary>
/// One place in the balance check dialog: its name, what was in it and in which currency. A check
/// that is one plain total has a single one, without a name.
/// </summary>
public partial class SavingsPlaceViewModel : ObservableObject
{
    private readonly IValueFormatter _format;
    private readonly Action<SavingsPlaceViewModel> _remove;

    /// <param name="place">What to start from: a check's own place, or one remembered from the last check.</param>
    /// <param name="isStored">The place belongs to the check being changed: it keeps the rate it was saved with. Otherwise the rate is the day's own.</param>
    public SavingsPlaceViewModel(
        IValueFormatter formatter, IExchangeRates? rates, DateOnly? date, Action<SavingsPlaceViewModel> remove, SavingsPlace? place = null, bool isStored = false)
    {
        _format = formatter;
        _remove = remove;
        Currency = new AmountCurrencyViewModel(rates, formatter, date, isStored ? place : null);
        if (place is not null)
        {
            _name = place.Name;
            if (!isStored && Currency.CanChoose && Currencies.FindByCode(place.OriginalCurrency ?? string.Empty) is { } currency)
            {
                Currency.CurrencySymbol = currency.Symbol;
                Currency.CurrencyCode = currency.Code;
            }

            _amountText = formatter.FormatAmountForEditing(Currency.IsForeign && place.OriginalAmount is { } given ? given : place.Amount);
        }

        UpdatePreview();
        Currency.Changed += (_, _) =>
        {
            UpdatePreview();
            Changed?.Invoke(this, EventArgs.Empty);
        };
    }

    /// <summary>What it is worth may have changed: the dialog's total follows.</summary>
    public event EventHandler? Changed;

    /// <summary>What the amount is in, and the rate when that isn't the main currency.</summary>
    public AmountCurrencyViewModel Currency { get; }

    [ObservableProperty]
    private string _name = string.Empty;

    [ObservableProperty]
    private bool _nameInvalid;

    [ObservableProperty]
    private string _amountText = string.Empty;

    [ObservableProperty]
    private bool _amountInvalid;

    /// <summary>What was understood: "= € 5.230,00", or "£ 40,00 = € 46,00".</summary>
    [ObservableProperty]
    private string? _amountPreview;

    /// <summary>The name shows once there is more than one place, or this one has a name.</summary>
    [ObservableProperty]
    private bool _showsName;

    [ObservableProperty]
    private bool _canRemove;

    public string AmountHint => _format.FormatAmountForEditing(0m);

    partial void OnNameChanged(string value) => NameInvalid = false;

    partial void OnAmountTextChanged(string value)
    {
        AmountInvalid = false;
        UpdatePreview();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The amount typed, in its own currency: zero or more, whole cents.</summary>
    public bool TryAmount(out decimal amount)
    {
        if (_format.TryParseAmount(AmountText, out var typed) && typed >= 0m)
        {
            amount = Money.Round(typed);
            return true;
        }

        amount = 0m;
        return false;
    }

    /// <summary>The amount in the main currency; null while it can't be read or has no usable rate. Nothing is nothing in every currency.</summary>
    public decimal? InMain() => !TryAmount(out var amount) ? null : amount == 0m ? 0m : Currency.ToMain(amount);

    /// <summary>The place to save, once <see cref="InMain"/> gives an amount.</summary>
    public SavingsPlace ToPlace()
    {
        TryAmount(out var amount);
        return new SavingsPlace
        {
            Name = Name.Trim(),
            Amount = InMain() ?? 0m,
            OriginalAmount = Currency.IsForeign ? amount : null,
            OriginalCurrency = Currency.IsForeign ? Currency.CurrencyCode : null,
        };
    }

    private void UpdatePreview() => AmountPreview = TryAmount(out var amount) ? Currency.Describe(amount) : null;

    [RelayCommand]
    private void Remove() => _remove(this);
}
