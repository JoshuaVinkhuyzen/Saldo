using System.Collections.ObjectModel;
using Saldo.Presentation.Localization;
using Saldo.Presentation.Services;
using Saldo.Core;
using Saldo.Core.Dtos;
using Saldo.Core.Entities;
using Saldo.Core.Formatting;
using Saldo.Core.Rates;
using Saldo.Core.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Saldo.Presentation.ViewModels;

/// <summary>
/// The Add/Edit valuation dialog, the Investments counterpart of the entry dialog: which holding,
/// on what date, worth how much, with an optional note. "Save and add another" keeps the date and
/// moves to the next holding, so one statement date can be entered for every holding in a row.
/// </summary>
public partial class ValuationEditViewModel : ObservableObject, IClosableDialog
{
    private readonly IInvestmentService _investmentService;
    private readonly IDialogService _dialogs;
    private readonly IValueFormatter _format;
    private readonly IDateTimeProvider _clock;
    private readonly int? _editingId;
    private DateOnly? _confirmedFutureDate;

    public event EventHandler<bool>? RequestClose;

    /// <summary>Raised after "Save and add another", so the view can put the caret back in Value.</summary>
    public event EventHandler? ReadyForNext;

    public string Title => _editingId is null ? Loc.T("Add valuation") : Loc.T("Edit valuation");

    public bool CanAddAnother => _editingId is null;

    public ObservableCollection<HoldingOption> Holdings { get; }

    /// <summary>Saved this time, including "Save and add another" — the page reloads if any were.</summary>
    public int SavedCount => _saves.Count + (Edited ? 1 : 0);

    /// <summary>Once something has been saved there is nothing left to cancel: the button then says Close.</summary>
    public string CancelText => _saves.Count > 0 ? Loc.T("Close") : Loc.T("Cancel");

    /// <summary>True once an edit was saved; the page offers to put <see cref="Original"/> back.</summary>
    public bool Edited { get; private set; }

    private readonly List<(ValuationSaved Saved, string Description)> _saves = [];

    /// <summary>Every add still standing, oldest first, each with how to undo it and what it was.</summary>
    public IReadOnlyList<(ValuationSaved Saved, string Description)> Saves => _saves;

    /// <summary>The valuation as it was before editing, so the page can offer to put it back.</summary>
    public PortfolioValuation? Original { get; }

    /// <summary>"Broker B: € 8.100,00" — what the dialog last saved, for the page's undo toast.</summary>
    public string? LastDescription { get; private set; }

    [ObservableProperty]
    private bool _canUndoLast;

    /// <summary>
    /// Shown for a holding with nothing booked in the Ledger yet: its first value would otherwise
    /// count entirely as profit. Ticked by default.
    /// </summary>
    [ObservableProperty]
    private bool _showOpeningBalance;

    [ObservableProperty]
    private bool _bookOpeningBalance = true;

    [ObservableProperty]
    private string? _openingBalanceNote;

    [ObservableProperty]
    private HoldingOption? _selectedHolding;

    [ObservableProperty]
    private DateOnly? _date;

    /// <summary>Set by the date field while its text cannot be read as a date.</summary>
    [ObservableProperty]
    private bool _dateInvalid;

    [ObservableProperty]
    private string? _dateNote;

    /// <summary>Typed text, read only on Save, so typing is never rewritten under the caret.</summary>
    [ObservableProperty]
    private string _valueText = string.Empty;

    /// <summary>What the value is in, and the rate when that isn't the main currency.</summary>
    public AmountCurrencyViewModel Currency { get; }

    /// <summary>"= € 8.100,00": what the typed text was understood as — and, for nothing, what that means.</summary>
    [ObservableProperty]
    private string? _valuePreview;

    [ObservableProperty]
    private bool _valueInvalid;

    [ObservableProperty]
    private string? _notes;

    [ObservableProperty]
    private string? _errorMessage;

    [ObservableProperty]
    private string? _addedMessage;

    public string ValueHint => _format.FormatAmountForEditing(0m);

    public ValuationEditViewModel(
        IInvestmentService investmentService,
        IDialogService dialogs,
        IValueFormatter formatter,
        IDateTimeProvider clock,
        IEnumerable<HoldingOption> holdings,
        HoldingOption? preselect,
        PortfolioValuation? toEdit = null,
        IExchangeRates? rates = null)
    {
        _investmentService = investmentService;
        _dialogs = dialogs;
        _format = formatter;
        _clock = clock;
        Holdings = new ObservableCollection<HoldingOption>(holdings);
        Currency = new AmountCurrencyViewModel(rates, formatter, toEdit?.Date ?? clock.Today, toEdit);
        Currency.Changed += (_, _) => UpdateValuePreview();
        Date = toEdit?.Date ?? clock.Today;

        if (toEdit is not null)
        {
            _editingId = toEdit.Id;
            Original = toEdit;
            ValueText = formatter.FormatAmountForEditing(Currency.IsForeign && toEdit.OriginalAmount is { } given ? given : toEdit.Value);
            Notes = toEdit.Notes;
            preselect = Holdings.FirstOrDefault(h => h.CategoryId == toEdit.CategoryId && h.SubcategoryId == toEdit.SubcategoryId);
        }

        SelectedHolding = Holdings.FirstOrDefault(h => h == preselect) ?? Holdings.FirstOrDefault();
    }

    partial void OnSelectedHoldingChanged(HoldingOption? value) => _ = CheckOpeningBalanceAsync(value);

    partial void OnDateChanged(DateOnly? value)
    {
        Currency.Date = value;
        DateNote = value is { } date && date > _clock.Today
            ? Loc.F("{0} is in the future. A valuation dated ahead is not counted until that day.", _format.FormatLongDate(date))
            : null;
    }

    partial void OnValueTextChanged(string value) => UpdateValuePreview();

    private void UpdateValuePreview()
    {
        ValueInvalid = false;
        ValuePreview = !_format.TryParseAmount(ValueText, out var amount) || amount < 0m ? null
            : Money.Round(amount) == 0m ? Loc.T("= nothing. Save this only when the holding is empty.")
            : Currency.Describe(amount);
    }

    private async Task CheckOpeningBalanceAsync(HoldingOption? holding)
    {
        if (_editingId is not null || holding is null)
        {
            ShowOpeningBalance = false;
            return;
        }

        bool hasEntries;
        try
        {
            hasEntries = await _investmentService.HoldingHasEntriesAsync(holding.CategoryId, holding.SubcategoryId);
        }
        catch (Exception ex)
        {
            ErrorMessage = Errors.Describe(ex);
            return;
        }

        // The answer comes back later; by then another holding may have been picked.
        if (holding != SelectedHolding)
        {
            return;
        }

        ShowOpeningBalance = !hasEntries;
        BookOpeningBalance = true;
        OpeningBalanceNote = Loc.F("Nothing has been paid into {0} in the Ledger yet. Booked as an opening balance, this value counts as money you put in; otherwise all of it counts as profit.", holding.Name);
    }

    /// <summary>Takes back the last save made in this dialog.</summary>
    [RelayCommand]
    private async Task UndoLastAsync()
    {
        if (_saves.Count == 0)
        {
            return;
        }

        var (saved, description) = _saves[^1];
        try
        {
            await _investmentService.UndoValuationSaveAsync(saved);
            _saves.RemoveAt(_saves.Count - 1);
            AddedMessage = Loc.F("Undone: {0}.", description);
            CanUndoLast = false;
            OnPropertyChanged(nameof(CancelText));
            await CheckOpeningBalanceAsync(SelectedHolding);
        }
        catch (Exception ex)
        {
            ErrorMessage = Errors.Describe(ex);
        }
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (await SaveCoreAsync())
        {
            RequestClose?.Invoke(this, true);
        }
    }

    /// <summary>Saves, then clears the value and note and moves on to the next holding.</summary>
    [RelayCommand]
    private async Task SaveAndAddAnotherAsync()
    {
        var holding = SelectedHolding;
        if (!await SaveCoreAsync())
        {
            return;
        }

        AddedMessage = SavedCount == 1
            ? Loc.F("Saved {0}.", LastDescription)
            : Loc.F("Saved {0}. {1} saved so far.", LastDescription, SavedCount);
        CanUndoLast = true;
        OnPropertyChanged(nameof(CancelText));

        var next = Holdings.IndexOf(holding!) + 1;
        SelectedHolding = next < Holdings.Count ? Holdings[next] : Holdings[0];
        ValueText = string.Empty;
        Notes = null;
        ReadyForNext?.Invoke(this, EventArgs.Empty);
    }

    private async Task<bool> SaveCoreAsync()
    {
        ErrorMessage = null;
        ValueInvalid = false;

        var saved = await TrySaveAsync();
        if (!saved)
        {
            // An old "Saved …" line above a new error reads as if the failed save had worked.
            AddedMessage = null;
            CanUndoLast = false;
        }

        return saved;
    }

    private async Task<bool> TrySaveAsync()
    {
        if (SelectedHolding is not { } holding)
        {
            ErrorMessage = Loc.T("Choose which holding this is for.");
            return false;
        }

        if (DateInvalid || Date is not { } date)
        {
            ErrorMessage = Loc.F("Enter the date like {0}.", _format.FormatDate(_clock.Today));
            return false;
        }

        if (string.IsNullOrWhiteSpace(ValueText))
        {
            ValueInvalid = true;
            ErrorMessage = Loc.T("Enter what it was worth.");
            return false;
        }

        if (!_format.TryParseAmount(ValueText, out var value))
        {
            ValueInvalid = true;
            ErrorMessage = Loc.T("That is not an amount Saldo can read. Use digits, with a comma or a full stop before the cents.");
            return false;
        }

        if (value < 0m)
        {
            ValueInvalid = true;
            ErrorMessage = Loc.T("A holding cannot be worth less than nothing.");
            return false;
        }

        // The rate may still be on its way. Nothing is nothing in every currency.
        await Currency.Ready;
        if ((Money.Round(value) == 0m ? 0m : Currency.ToMain(value)) is not { } inMain)
        {
            ErrorMessage = Currency.Complain();
            return false;
        }

        decimal? original = Currency.IsForeign ? value : null;
        var originalCurrency = Currency.IsForeign ? Currency.CurrencyCode : null;

        // Nothing at all is the right answer only for a holding that was emptied. As a slip of
        // the finger it wipes out what the holding is worth, so it is asked about each time.
        if (Money.Round(value) == 0m)
        {
            var keep = await _dialogs.ConfirmAsync(
                Loc.T("Worth nothing?"),
                Loc.F("Save {0} as worth {1}? That is right only when the holding has been emptied.", holding.Name, _format.FormatMoney(0m)),
                Loc.T("Save it"),
                Loc.T("Change the value"));
            if (!keep)
            {
                return false;
            }
        }

        // A year mistyped into the future used to become "worth now" at once.
        if (date > _clock.Today && date != _confirmedFutureDate)
        {
            var keep = await _dialogs.ConfirmAsync(
                Loc.T("A date in the future"),
                Loc.F("{0} has not happened yet. A valuation dated ahead is kept, but not counted until that day. Save it with that date?", _format.FormatLongDate(date)),
                Loc.T("Save it"),
                Loc.T("Change the date"));
            if (!keep)
            {
                return false;
            }

            _confirmedFutureDate = date;
        }

        try
        {
            var notes = string.IsNullOrWhiteSpace(Notes) ? null : Notes.Trim();
            LastDescription = $"{holding.Name}: {_format.FormatMoney(inMain)}";
            if (_editingId is { } id)
            {
                await _investmentService.UpdateValuationAsync(id, holding.CategoryId, holding.SubcategoryId, date, inMain, notes, original, originalCurrency);
                Edited = true;
            }
            else
            {
                var opening = ShowOpeningBalance && BookOpeningBalance;
                var saved = await _investmentService.AddValuationAsync(
                    holding.CategoryId, holding.SubcategoryId, date, inMain, notes, bookOpeningBalance: opening, originalValue: original, originalCurrency: originalCurrency);
                if (saved.OpeningEntryId is not null)
                {
                    LastDescription += Loc.T(", with an opening balance");
                }

                _saves.Add((saved, LastDescription));
            }

            return true;
        }
        catch (Exception ex)
        {
            ErrorMessage = Errors.Describe(ex);
            return false;
        }
    }

    [RelayCommand]
    private void Cancel() => RequestClose?.Invoke(this, false);
}
