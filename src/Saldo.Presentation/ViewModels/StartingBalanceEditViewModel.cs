using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Saldo.Core;
using Saldo.Core.Entities;
using Saldo.Core.Formatting;
using Saldo.Core.Services;
using Saldo.Presentation.Localization;
using Saldo.Presentation.Messages;
using Saldo.Presentation.Services;

namespace Saldo.Presentation.ViewModels;

/// <summary>
/// The Starting balance dialog: what the user had saved on a date, which the running total starts
/// from. Neither income nor expense, so no category and no row in the Ledger. Opened from the
/// running total, the empty Ledger and the Emergency fund page; it adds one, changes it, or
/// removes it.
/// </summary>
public partial class StartingBalanceEditViewModel : ObservableObject, IClosableDialog
{
    private readonly IStartingBalanceService _balances;
    private readonly IValueFormatter _format;
    private readonly IDateTimeProvider _clock;

    public event EventHandler<bool>? RequestClose;

    public StartingBalanceEditViewModel(
        IStartingBalanceService balances,
        IValueFormatter formatter,
        IDateTimeProvider clock,
        StartingBalance? existing,
        DateOnly suggestedDate)
    {
        _balances = balances;
        _format = formatter;
        _clock = clock;
        IsEditing = existing is not null;
        _date = existing?.Date ?? suggestedDate;
        _amountText = existing is null ? string.Empty : formatter.FormatAmountForEditing(existing.Amount);
        UpdatePreview();
    }

    /// <summary>
    /// Opens the dialog on the ledger's starting balance (or a new one) and, when it was saved or
    /// removed, says so to every page. True when something changed.
    /// </summary>
    public static async Task<bool> OpenAsync(IStartingBalanceService balances, IDialogService dialogs, IValueFormatter formatter, IDateTimeProvider clock)
    {
        var existing = await balances.GetAsync();
        var suggested = existing?.Date ?? await balances.SuggestDateAsync();
        var dialog = new StartingBalanceEditViewModel(balances, formatter, clock, existing, suggested);
        if (!await dialogs.ShowAsync(dialog))
        {
            return false;
        }

        // It is part of the Ledger's running total, so everything that reads that reloads.
        WeakReferenceMessenger.Default.Send(new DataChangedMessage(DataKind.Entries));
        return true;
    }

    /// <summary>True when the ledger already has one: the dialog then changes it, and can remove it.</summary>
    public bool IsEditing { get; }

    public string Title => IsEditing ? Loc.T("Change starting balance") : Loc.T("Add starting balance");

    [ObservableProperty]
    private DateOnly? _date;

    [ObservableProperty]
    private bool _dateInvalid;

    [ObservableProperty]
    private string _amountText;

    /// <summary>What was understood: "= € 4.000,00".</summary>
    [ObservableProperty]
    private string? _amountPreview;

    [ObservableProperty]
    private bool _amountInvalid;

    [ObservableProperty]
    private string? _errorMessage;

    public string AmountHint => _format.FormatAmountForEditing(0m);

    partial void OnAmountTextChanged(string value)
    {
        AmountInvalid = false;
        UpdatePreview();
    }

    private void UpdatePreview() =>
        AmountPreview = _format.TryParseAmount(AmountText, out var amount) && amount >= 0m
            ? "= " + _format.FormatMoney(Money.Round(amount))
            : null;

    [RelayCommand]
    private async Task SaveAsync()
    {
        ErrorMessage = null;
        if (string.IsNullOrWhiteSpace(AmountText) || !_format.TryParseAmount(AmountText, out var amount) || amount < 0m)
        {
            AmountInvalid = true;
            ErrorMessage = Loc.T("Enter what you had saved on that date: zero or more.");
            return;
        }

        if (DateInvalid || Date is not { } date)
        {
            ErrorMessage = Loc.F("Enter the date like {0}.", _format.FormatDate(_clock.Today));
            return;
        }

        try
        {
            await _balances.SetAsync(amount, date);
            RequestClose?.Invoke(this, true);
        }
        catch (Exception ex)
        {
            ErrorMessage = Errors.Describe(ex);
        }
    }

    [RelayCommand]
    private async Task RemoveAsync()
    {
        ErrorMessage = null;
        try
        {
            await _balances.RemoveAsync();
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
