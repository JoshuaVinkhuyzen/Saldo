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

/// <summary>One balance check in the list: its day, its figure, and how far it moved the running total, and the places it was in.</summary>
public sealed record BalanceCheckRow(BalanceCheckInfo Check, string Date, string Amount, string Moved, string? Places);

/// <summary>
/// Every balance check, newest first (0.5.0): to see them, add one, change one or remove one, with
/// Undo for a removal. Opened from the Ledger's running total.
/// </summary>
public partial class BalanceChecksViewModel : ObservableObject, IClosableDialog
{
    private readonly IBalanceCheckService _checks;
    private readonly IDialogService _dialogs;
    private readonly IValueFormatter _format;
    private readonly IDateTimeProvider _clock;
    private readonly IExchangeRates? _rates;
    private BalanceCheck? _removed;

    public event EventHandler<bool>? RequestClose;

    public BalanceChecksViewModel(IBalanceCheckService checks, IDialogService dialogs, IValueFormatter formatter, IDateTimeProvider clock, IExchangeRates? rates = null)
    {
        _checks = checks;
        _dialogs = dialogs;
        _format = formatter;
        _clock = clock;
        _rates = rates;
    }

    public ObservableCollection<BalanceCheckRow> Checks { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    private bool _hasChecks;

    public bool IsEmpty => !HasChecks;

    /// <summary>"Balance check of 24 November 2026 removed."; shown with Undo after a removal.</summary>
    [ObservableProperty]
    private string _undoMessage = string.Empty;

    [ObservableProperty]
    private bool _showUndo;

    [ObservableProperty]
    private string? _errorMessage;

    /// <summary>Opens the list, loaded.</summary>
    public static async Task OpenAsync(IBalanceCheckService checks, IDialogService dialogs, IValueFormatter formatter, IDateTimeProvider clock, IExchangeRates? rates = null)
    {
        var list = new BalanceChecksViewModel(checks, dialogs, formatter, clock, rates);
        await list.LoadAsync();
        await dialogs.ShowAsync(list);
    }

    public async Task LoadAsync()
    {
        try
        {
            var all = await _checks.GetAllAsync();
            Checks.Clear();
            foreach (var check in all)
            {
                Checks.Add(new BalanceCheckRow(
                    check,
                    _format.FormatMediumDate(check.Date),
                    _format.FormatMoney(check.Amount),
                    check.Difference == 0m
                        ? Loc.T("as Saldo counted")
                        : Loc.F("{0} against Saldo's count", _format.FormatSignedMoney(check.Difference)),
                    check.Places.Count == 0 ? null : string.Join("\n", check.Places.Select(Describe))));
            }

            HasChecks = Checks.Count > 0;
        }
        catch (Exception ex)
        {
            ErrorMessage = Errors.Describe(ex);
        }
    }

    /// <summary>"ING € 1.200,00", or "Wise £ 40,00 (€ 46,00)".</summary>
    private string Describe(SavingsPlace place) => place is { OriginalAmount: { } amount, OriginalCurrency: { } currency }
        ? $"{place.Name} {_format.FormatMoneyIn(amount, currency)} ({_format.FormatMoney(place.Amount)})"
        : $"{place.Name} {_format.FormatMoney(place.Amount)}";

    [RelayCommand]
    private async Task AddAsync()
    {
        ErrorMessage = null;
        await BalanceCheckEditViewModel.OpenAsync(_checks, _dialogs, _format, _clock, rates: _rates);
        await LoadAsync();
    }

    [RelayCommand]
    private async Task ChangeAsync(BalanceCheckRow row)
    {
        ErrorMessage = null;
        await BalanceCheckEditViewModel.OpenAsync(_checks, _dialogs, _format, _clock, row.Check, rates: _rates);
        await LoadAsync();
    }

    [RelayCommand]
    private async Task RemoveAsync(BalanceCheckRow row)
    {
        ErrorMessage = null;
        try
        {
            _removed = await _checks.DeleteAsync(row.Check.Id);
            UndoMessage = Loc.F("Balance check of {0} removed.", row.Date);
            ShowUndo = true;
            Changed();
            await LoadAsync();
        }
        catch (Exception ex)
        {
            ErrorMessage = Errors.Describe(ex);
        }
    }

    [RelayCommand]
    private async Task UndoRemoveAsync()
    {
        if (_removed is not { } removed)
        {
            return;
        }

        ErrorMessage = null;
        try
        {
            await _checks.RestoreAsync(removed);
            _removed = null;
            ShowUndo = false;
            Changed();
            await LoadAsync();
        }
        catch (Exception ex)
        {
            ErrorMessage = Errors.Describe(ex);
        }
    }

    [RelayCommand]
    private void Close() => RequestClose?.Invoke(this, true);

    // The running total follows the checks, so the pages behind reload.
    private static void Changed() => WeakReferenceMessenger.Default.Send(new DataChangedMessage(DataKind.Entries));
}
