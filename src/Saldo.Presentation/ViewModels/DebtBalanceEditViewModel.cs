using System.Collections.ObjectModel;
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

/// <summary>A debt in a list to choose from.</summary>
public sealed record DebtOption(int Id, string Name)
{
    public override string ToString() => Name;
}

/// <summary>
/// The Add/Edit balance update dialog, the debt's counterpart of a valuation: on this date the
/// lender says this much is owed. It is how interest and fees reach Saldo. Repayments do not go
/// here: they are expenses in the Ledger.
/// </summary>
public partial class DebtBalanceEditViewModel : ObservableObject, IClosableDialog
{
    private readonly IDebtService _debts;
    private readonly IDialogService _dialogs;
    private readonly IValueFormatter _format;
    private readonly IDateTimeProvider _clock;
    private readonly int? _editingId;

    public event EventHandler<bool>? RequestClose;

    public DebtBalanceEditViewModel(
        IDebtService debts,
        IDialogService dialogs,
        IValueFormatter formatter,
        IDateTimeProvider clock,
        IEnumerable<DebtOption> options,
        int? preselect,
        PortfolioValuation? toEdit = null)
    {
        _debts = debts;
        _dialogs = dialogs;
        _format = formatter;
        _clock = clock;
        Debts = new ObservableCollection<DebtOption>(options);
        Date = clock.Today;

        if (toEdit is not null)
        {
            _editingId = toEdit.Id;
            Original = toEdit;
            Date = toEdit.Date;
            OwedText = formatter.FormatAmountForEditing(toEdit.Value);
            Notes = toEdit.Notes;
            preselect = toEdit.SubcategoryId;
        }

        SelectedDebt = Debts.FirstOrDefault(d => d.Id == preselect) ?? Debts.FirstOrDefault();
    }

    public string Title => _editingId is null ? Loc.T("Add balance update") : Loc.T("Edit balance update");

    public ObservableCollection<DebtOption> Debts { get; }

    /// <summary>The update as it was before editing, so the page can offer to put it back.</summary>
    public PortfolioValuation? Original { get; }

    /// <summary>What saving an add did, so the page can offer to take it back.</summary>
    public ValuationSaved? Saved { get; private set; }

    /// <summary>"Car loan: € 7.900,00", for the page's undo toast.</summary>
    public string? Description { get; private set; }

    [ObservableProperty]
    private DebtOption? _selectedDebt;

    [ObservableProperty]
    private DateOnly? _date;

    [ObservableProperty]
    private bool _dateInvalid;

    [ObservableProperty]
    private string? _dateNote;

    [ObservableProperty]
    private string _owedText = string.Empty;

    [ObservableProperty]
    private string? _owedPreview;

    [ObservableProperty]
    private bool _owedInvalid;

    [ObservableProperty]
    private string? _notes;

    [ObservableProperty]
    private string? _errorMessage;

    public string AmountHint => _format.FormatAmountForEditing(0m);

    partial void OnDateChanged(DateOnly? value) =>
        DateNote = value is { } date && date > _clock.Today
            ? Loc.F("{0} is in the future. A balance update dated ahead is not counted until that day.", _format.FormatLongDate(date))
            : null;

    partial void OnOwedTextChanged(string value)
    {
        OwedInvalid = false;
        OwedPreview = !_format.TryParseAmount(value, out var amount) || amount < 0m ? null
            : Money.Round(amount) == 0m ? Loc.T("= nothing: the debt is paid off.")
            : "= " + _format.FormatMoney(Money.Round(amount));
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        ErrorMessage = null;
        if (SelectedDebt is not { } debt)
        {
            ErrorMessage = Loc.T("Choose which debt this is for.");
            return;
        }

        if (DateInvalid || Date is not { } date)
        {
            ErrorMessage = Loc.F("Enter the date like {0}.", _format.FormatDate(_clock.Today));
            return;
        }

        if (string.IsNullOrWhiteSpace(OwedText) || !_format.TryParseAmount(OwedText, out var owed) || owed < 0m)
        {
            OwedInvalid = true;
            ErrorMessage = Loc.T("Enter what is owed on that date, as the lender states it.");
            return;
        }

        // Before any question: a date before the debt began is refused, not asked about (W-L5).
        try
        {
            await _debts.CheckBalanceDateAsync(debt.Id, date, _editingId);
        }
        catch (Exception ex)
        {
            ErrorMessage = Errors.Describe(ex);
            return;
        }

        // Nothing owed is right for a debt paid off, and wrong as a slip of the finger.
        if (Money.Round(owed) == 0m)
        {
            var keep = await _dialogs.ConfirmAsync(
                Loc.T("Nothing owed?"),
                Loc.F("Save {0} as paid off on that date?", debt.Name),
                Loc.T("Save it"),
                Loc.T("Change the amount"));
            if (!keep)
            {
                return;
            }
        }

        if (date > _clock.Today)
        {
            var keep = await _dialogs.ConfirmAsync(
                Loc.T("A date in the future"),
                Loc.F("{0} has not happened yet. A balance update dated ahead is kept, but not counted until that day. Save it with that date?", _format.FormatLongDate(date)),
                Loc.T("Save it"),
                Loc.T("Change the date"));
            if (!keep)
            {
                return;
            }
        }

        try
        {
            var notes = string.IsNullOrWhiteSpace(Notes) ? null : Notes.Trim();
            Description = $"{debt.Name}: {_format.FormatMoney(Money.Round(owed))}";
            if (_editingId is { } id)
            {
                await _debts.UpdateBalanceAsync(id, debt.Id, date, owed, notes);
            }
            else
            {
                Saved = await _debts.AddBalanceAsync(debt.Id, date, owed, notes);
            }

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
