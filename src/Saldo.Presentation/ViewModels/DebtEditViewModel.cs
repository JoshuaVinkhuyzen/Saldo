using Saldo.Presentation.Localization;
using Saldo.Presentation.Services;
using Saldo.Core;
using Saldo.Core.Dtos;
using Saldo.Core.Entities;
using Saldo.Core.Formatting;
using Saldo.Core.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Saldo.Presentation.ViewModels;

/// <summary>
/// The Add debt and Edit debt dialog. A new debt is a name, what was owed and since when (its
/// first balance update), and the loan's yearly rate. Editing changes the name and the rate; what
/// is owed changes through balance updates and repayments.
/// </summary>
public partial class DebtEditViewModel : ObservableObject, IClosableDialog
{
    private readonly IDebtService _debts;
    private readonly IDialogService _dialogs;
    private readonly IValueFormatter _format;
    private readonly IDateTimeProvider _clock;
    private readonly DebtSummary? _editing;

    public event EventHandler<bool>? RequestClose;

    public DebtEditViewModel(IDebtService debts, IDialogService dialogs, IValueFormatter formatter, IDateTimeProvider clock, DebtSummary? toEdit = null, IEnumerable<string>? existingNames = null)
    {
        _debts = debts;
        _dialogs = dialogs;
        _format = formatter;
        _clock = clock;
        _editing = toEdit;
        Since = clock.Today;

        // A name already in use is not offered again (polish, 0.4.0).
        var taken = new HashSet<string>(existingNames ?? [], StringComparer.CurrentCultureIgnoreCase);
        Suggestions = [.. new[] { Loc.T("Student loan"), Loc.T("Car loan"), Loc.T("Mortgage"), Loc.T("Credit card") }.Where(n => !taken.Contains(n))];
        if (toEdit is not null)
        {
            Name = toEdit.Name;
            RateText = toEdit.YearlyRate is { } rate ? formatter.FormatNumber(rate, 2) : string.Empty;
        }
    }

    public bool IsNew => _editing is null;

    public string Title => IsNew ? Loc.T("Add debt") : Loc.T("Edit debt");

    /// <summary>Names a new debt might have. Suggestions only: two car loans are two debts, named by the user.</summary>
    public IReadOnlyList<string> Suggestions { get; }

    /// <summary>The debt that was added, so the page can offer to take it back.</summary>
    public Subcategory? Created { get; private set; }

    [ObservableProperty]
    private string _name = string.Empty;

    [ObservableProperty]
    private bool _nameInvalid;

    [ObservableProperty]
    private string _owedText = string.Empty;

    [ObservableProperty]
    private string? _owedPreview;

    [ObservableProperty]
    private bool _owedInvalid;

    [ObservableProperty]
    private DateOnly? _since;

    [ObservableProperty]
    private bool _sinceInvalid;

    [ObservableProperty]
    private string _rateText = string.Empty;

    [ObservableProperty]
    private bool _rateInvalid;

    [ObservableProperty]
    private string? _errorMessage;

    public string AmountHint => _format.FormatAmountForEditing(0m);

    public string RateHint => _format.FormatNumber(0m, 1);

    partial void OnNameChanged(string value) => NameInvalid = false;

    partial void OnRateTextChanged(string value) => RateInvalid = false;

    partial void OnOwedTextChanged(string value)
    {
        OwedInvalid = false;
        OwedPreview = _format.TryParseAmount(value, out var amount) && amount > 0m
            ? "= " + _format.FormatMoney(Money.Round(amount))
            : null;
    }

    [RelayCommand]
    private void Suggest(string name) => Name = name;

    [RelayCommand]
    private async Task SaveAsync()
    {
        ErrorMessage = null;
        if (string.IsNullOrWhiteSpace(Name))
        {
            NameInvalid = true;
            ErrorMessage = Loc.T("Give the debt a name, such as Car loan.");
            return;
        }

        // The rate may be left empty: a debt without one is projected without interest, and says so.
        decimal? rate = null;
        if (!string.IsNullOrWhiteSpace(RateText))
        {
            if (!_format.TryParseNumber(RateText, out var typed) || !new YearlyRate(typed).IsWithin(YearlyRate.LowestDebtRate, YearlyRate.HighestDebtRate))
            {
                RateInvalid = true;
                ErrorMessage = Loc.F("Enter the rate as a percentage between {0} and {1}.", YearlyRate.LowestDebtRate, YearlyRate.HighestDebtRate);
                return;
            }

            rate = typed;
        }

        try
        {
            if (_editing is { } debt)
            {
                await _debts.UpdateDebtAsync(debt.Id, Name, rate);
                RequestClose?.Invoke(this, true);
                return;
            }

            if (!_format.TryParseAmount(OwedText, out var owed) || Money.Round(owed) <= 0m)
            {
                OwedInvalid = true;
                ErrorMessage = Loc.T("Enter what you owe, from the lender's latest statement.");
                return;
            }

            if (SinceInvalid || Since is not { } since)
            {
                SinceInvalid = true;
                ErrorMessage = Loc.F("Enter the date like {0}.", _format.FormatDate(_clock.Today));
                return;
            }

            if (since > _clock.Today)
            {
                var keep = await _dialogs.ConfirmAsync(
                    Loc.T("A date in the future"),
                    Loc.F("{0} has not happened yet. The debt is not counted until that day. Save it with that date?", _format.FormatLongDate(since)),
                    Loc.T("Save it"),
                    Loc.T("Change the date"));
                if (!keep)
                {
                    return;
                }
            }

            Created = await _debts.AddDebtAsync(Name, owed, since, rate);
            RequestClose?.Invoke(this, true);
        }
        catch (Exception ex)
        {
            ErrorMessage = Errors.Describe(ex);
        }
    }

    [RelayCommand]
    private void Cancel() => RequestClose?.Invoke(this, false);
}
