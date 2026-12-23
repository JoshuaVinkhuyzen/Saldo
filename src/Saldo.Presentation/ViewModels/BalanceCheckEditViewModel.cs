using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Saldo.Core.Entities;
using Saldo.Core.Formatting;
using Saldo.Core.Rates;
using Saldo.Core.Services;
using Saldo.Presentation.Localization;
using Saldo.Presentation.Messages;
using Saldo.Presentation.Services;

namespace Saldo.Presentation.ViewModels;

/// <summary>
/// The balance check dialog (0.5.0): "on this date all my money together is € X". While it is typed
/// it says what Saldo counts for that day, and whether a check on that day would be replaced. Once
/// saved it stays open to say what the check changed, with Undo, and Done closes it.
/// Opened from the Ledger's running total, the Emergency fund's "What you have saved" and the list
/// of checks.
/// </summary>
public partial class BalanceCheckEditViewModel : ObservableObject, IClosableDialog
{
    private readonly IBalanceCheckService _checks;
    private readonly IValueFormatter _format;
    private readonly IDateTimeProvider _clock;
    private readonly IExchangeRates? _rates;
    private readonly int? _editingId;
    private int _previewVersion;
    private decimal? _counted;

    public event EventHandler<bool>? RequestClose;

    public BalanceCheckEditViewModel(
        IBalanceCheckService checks,
        IValueFormatter formatter,
        IDateTimeProvider clock,
        BalanceCheckInfo? existing = null,
        DateOnly? date = null,
        IExchangeRates? rates = null,
        IReadOnlyList<SavingsPlace>? remembered = null)
    {
        _rates = rates;
        _checks = checks;
        _format = formatter;
        _clock = clock;
        _editingId = existing?.Id;
        IsEditing = existing is not null;
        _date = existing?.Date ?? date ?? clock.Today;
        if (existing is { Places.Count: 0 })
        {
            Add(new SavingsPlace { Amount = existing.Amount, OriginalAmount = existing.OriginalAmount, OriginalCurrency = existing.OriginalCurrency, Date = existing.Date }, isStored: true);
        }

        foreach (var place in existing?.Places ?? remembered ?? [])
        {
            Add(place, isStored: existing is not null);
        }

        if (Places.Count == 0)
        {
            Add();
        }

        _ = PreviewAsync();
    }

    /// <summary>
    /// Opens the dialog for a new check (on <paramref name="date"/>, or today) or for changing one,
    /// and says to every page when it changed anything. True when a check was saved and kept.
    /// </summary>
    public static async Task<bool> OpenAsync(
        IBalanceCheckService checks,
        IDialogService dialogs,
        IValueFormatter formatter,
        IDateTimeProvider clock,
        BalanceCheckInfo? existing = null,
        DateOnly? date = null,
        IExchangeRates? rates = null)
    {
        // A new check starts from the places of the last one: only what moved is typed again.
        var remembered = existing is null ? (await checks.GetAllAsync()).FirstOrDefault()?.Places : null;
        var dialog = new BalanceCheckEditViewModel(checks, formatter, clock, existing, date, rates, remembered);
        await dialogs.ShowAsync(dialog);
        if (dialog.Saved is null && !dialog._undone)
        {
            return false;
        }

        // It is part of the Ledger's running total, so everything that reads that reloads.
        WeakReferenceMessenger.Default.Send(new DataChangedMessage(DataKind.Entries));
        return dialog.Saved is not null;
    }

    public bool IsEditing { get; }

    public string Title => IsEditing ? Loc.T("Change balance check") : Loc.T("Check your balance");

    [ObservableProperty]
    private DateOnly? _date;

    [ObservableProperty]
    private bool _dateInvalid;

    /// <summary>Where the money was: always at least one; a single one without a name is a plain total.</summary>
    public ObservableCollection<SavingsPlaceViewModel> Places { get; } = [];

    /// <summary>More than one place: their total is shown.</summary>
    [ObservableProperty]
    private bool _hasSeveral;

    /// <summary>What the places add up to, in the main currency; a dash while one can't be used.</summary>
    [ObservableProperty]
    private string _totalText = string.Empty;

    /// <summary>"Saldo counts € 5.110,00 for 24 November 2026." for the date chosen.</summary>
    [ObservableProperty]
    private string _countedText = string.Empty;

    /// <summary>How the figure typed stands against Saldo's count: "€ 120,00 more than Saldo counts."</summary>
    [ObservableProperty]
    private string _differenceText = string.Empty;

    /// <summary>"You have a check on this day already (€ 5.000,00): saving replaces it."; empty when there is none.</summary>
    [ObservableProperty]
    private string _replaceText = string.Empty;

    [ObservableProperty]
    private string? _errorMessage;

    /// <summary>True once saved: the dialog then says what changed, with Undo and Done.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEditingForm))]
    private bool _isSaved;

    public bool IsEditingForm => !IsSaved;

    /// <summary>"Saldo counted € 5.110 for 24 November 2026; your check says € 5.230 (+€ 120)."</summary>
    [ObservableProperty]
    private string _resultText = string.Empty;

    /// <summary>What a gap most likely means, and what follows the check now.</summary>
    [ObservableProperty]
    private string _resultHint = string.Empty;

    /// <summary>The save, while it stands; null once undone.</summary>
    public BalanceCheckSaved? Saved { get; private set; }

    private bool _undone;

    partial void OnDateChanged(DateOnly? value)
    {
        foreach (var place in Places)
        {
            place.Currency.Date = value;
        }

        _ = PreviewAsync();
    }

    private void Add(SavingsPlace? place = null, bool isStored = false)
    {
        var added = new SavingsPlaceViewModel(_format, _rates, Date, Remove, place, isStored);
        added.Changed += (_, _) => UpdateTotal();
        Places.Add(added);
        PlacesChanged();
    }

    [RelayCommand]
    private void AddPlace() => Add();

    private void Remove(SavingsPlaceViewModel place)
    {
        if (Places.Count > 1)
        {
            Places.Remove(place);
            PlacesChanged();
        }
    }

    private void PlacesChanged()
    {
        foreach (var place in Places)
        {
            place.CanRemove = Places.Count > 1;
            place.ShowsName = Places.Count > 1 || place.Name.Length > 0;
        }

        HasSeveral = Places.Count > 1;
        UpdateTotal();
    }

    /// <summary>What the places add up to in the main currency; null while any can't be used.</summary>
    private decimal? Total()
    {
        var sum = 0m;
        foreach (var place in Places)
        {
            if (place.InMain() is not { } amount)
            {
                return null;
            }

            sum += amount;
        }

        return sum;
    }

    private void UpdateTotal()
    {
        TotalText = Total() is { } total ? _format.FormatMoney(total) : "–";
        UpdateDifference();
    }

    /// <summary>What Saldo counts for the date chosen, and the check already on it, read afresh for every date.</summary>
    private async Task PreviewAsync()
    {
        var version = ++_previewVersion;
        if (Date is not { } date || date > _clock.Today || date.Year < 1900)
        {
            _counted = null;
            CountedText = ReplaceText = string.Empty;
            UpdateDifference();
            return;
        }

        try
        {
            var preview = await _checks.PreviewAsync(date, _editingId);
            if (version != _previewVersion)
            {
                return;
            }

            _counted = preview.Counted;
            CountedText = Loc.F("Saldo counts {0} for {1}.", _format.FormatMoney(preview.Counted), _format.FormatMediumDate(date));
            ReplaceText = preview.Existing is { } existing
                ? Loc.F("You have a check on this day already ({0}): saving replaces it.", _format.FormatMoney(existing.Amount))
                : string.Empty;
            UpdateDifference();
        }
        catch (Exception ex)
        {
            Errors.Note("What Saldo counts for a balance check could not be read.", ex);
        }
    }

    private void UpdateDifference() =>
        DifferenceText = _counted is { } counted && Total() is { } total
            ? Describe(total - counted)
            : string.Empty;

    /// <summary>How a check stands against Saldo's count, in words.</summary>
    private string Describe(decimal difference) =>
        difference > 0m ? Loc.F("{0} more than Saldo counts.", _format.FormatMoney(difference))
        : difference < 0m ? Loc.F("{0} less than Saldo counts.", _format.FormatMoney(-difference))
        : Loc.T("The same as Saldo counts.");

    [RelayCommand]
    private async Task SaveAsync()
    {
        ErrorMessage = null;
        foreach (var place in Places)
        {
            if (string.IsNullOrWhiteSpace(place.AmountText) || !place.TryAmount(out _))
            {
                place.AmountInvalid = true;
                ErrorMessage = HasSeveral
                    ? Loc.T("Enter what was in each place on that date: zero or more.")
                    : Loc.T("Enter what all your money together was on that date: zero or more.");
                return;
            }

            if (HasSeveral && string.IsNullOrWhiteSpace(place.Name))
            {
                place.NameInvalid = true;
                ErrorMessage = Loc.T("Give every place a name.");
                return;
            }
        }

        if (DateInvalid || Date is not { } date)
        {
            ErrorMessage = Loc.F("Enter the date like {0}.", _format.FormatDate(_clock.Today));
            return;
        }

        foreach (var place in Places)
        {
            // The rate may still be on its way.
            await place.Currency.Ready;
            if (place.InMain() is null)
            {
                ErrorMessage = place.Currency.Complain();
                return;
            }
        }

        try
        {
            Saved = await _checks.SaveAsync(Places.Select(p => p.ToPlace()).ToList(), date, _editingId);
            _undone = false;
            ShowResult(Saved);
            IsSaved = true;
        }
        catch (Exception ex)
        {
            ErrorMessage = Errors.Describe(ex);
        }
    }

    private void ShowResult(BalanceCheckSaved saved)
    {
        var day = _format.FormatMediumDate(saved.Date);
        var replaced = saved.Replaced is { } before
            ? " " + Loc.F("It replaces your check of {0} on that day.", _format.FormatMoney(before.Amount))
            : string.Empty;

        if (saved.Difference == 0m)
        {
            ResultText = Loc.F("Saldo counted {0} for {1}, the same as your check.", _format.FormatMoney(saved.Counted), day) + replaced;
            ResultHint = Loc.T("Your Ledger is complete up to that day.");
            return;
        }

        ResultText = Loc.F(
            "Saldo counted {0} for {1}; your check says {2} ({3}).",
            _format.FormatMoney(saved.Counted),
            day,
            _format.FormatMoney(saved.Amount),
            _format.FormatSignedMoney(saved.Difference)) + replaced;

        // A gap most often means an entry was forgotten: said gently, and what happens if it is added.
        ResultHint = Loc.T("A gap like this usually means an entry is missing. The running total follows your check from that day on, so an entry you add later, dated on or before it, won't be counted twice.");
    }

    /// <summary>Takes the save back and returns to the form, as it was typed.</summary>
    [RelayCommand]
    private async Task UndoAsync()
    {
        if (Saved is not { } saved)
        {
            return;
        }

        ErrorMessage = null;
        try
        {
            await _checks.UndoSaveAsync(saved);
            Saved = null;
            _undone = true;
            IsSaved = false;
            await PreviewAsync();
        }
        catch (Exception ex)
        {
            ErrorMessage = Errors.Describe(ex);
        }
    }

    [RelayCommand]
    private void Done() => RequestClose?.Invoke(this, Saved is not null);

    [RelayCommand]
    private void Cancel() => RequestClose?.Invoke(this, Saved is not null);
}
