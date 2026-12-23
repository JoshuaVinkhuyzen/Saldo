using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Saldo.Core;
using Saldo.Core.Formatting;
using Saldo.Core.Services;
using Saldo.Presentation.Localization;
using Saldo.Presentation.Services;

namespace Saldo.Presentation.ViewModels;

/// <summary>
/// The Change date dialog: several entries picked in the Ledger, all moved to one date,
/// for entries saved on the wrong day. Only the date changes. All of them move in one
/// transaction, or none; what each had before is kept in <see cref="PreviousDates"/> for Undo.
/// </summary>
public partial class ChangeDatesViewModel : ObservableObject, IClosableDialog
{
    private readonly IEntryService _entries;
    private readonly IDialogService _dialogs;
    private readonly IValueFormatter _format;
    private readonly IDateTimeProvider _clock;
    private readonly IReadOnlyList<int> _ids;

    // A date in the future is asked about once; the same date again in this dialog is not.
    private DateOnly? _confirmedFutureDate;

    public event EventHandler<bool>? RequestClose;

    public ChangeDatesViewModel(
        IEntryService entries,
        IDialogService dialogs,
        IValueFormatter formatter,
        IDateTimeProvider clock,
        IReadOnlyCollection<EntryRow> rows)
    {
        _entries = entries;
        _dialogs = dialogs;
        _format = formatter;
        _clock = clock;
        _ids = rows.Select(r => r.Id).Distinct().ToList();
        Count = _ids.Count;

        // Where they are now, when they share a day (the wrong one, most likely); else today.
        var dates = rows.Select(r => r.Date).Distinct().ToList();
        CurrentDatesText = dates.Count == 1
            ? Loc.F("Now on {0}.", _format.FormatLongDate(dates[0]))
            : Loc.F("Now from {0} to {1}.", _format.FormatLongDate(dates.Min()), _format.FormatLongDate(dates.Max()));
        _date = dates.Count == 1 ? dates[0] : clock.Today;
    }

    public int Count { get; }

    public string Title => Loc.Plural(Count, "Change the date of {0} entry", "Change the date of {0} entries");

    /// <summary>"Now on 5 December 2026." or "Now from … to …."</summary>
    public string CurrentDatesText { get; }

    [ObservableProperty]
    private DateOnly? _date;

    [ObservableProperty]
    private bool _dateInvalid;

    [ObservableProperty]
    private string? _errorMessage;

    /// <summary>The date each moved entry had before, once saved: what Undo puts back.</summary>
    public IReadOnlyDictionary<int, DateOnly> PreviousDates { get; private set; } = new Dictionary<int, DateOnly>();

    /// <summary>The date they were moved to, once saved.</summary>
    public DateOnly? SavedDate { get; private set; }

    [RelayCommand]
    private async Task SaveAsync()
    {
        ErrorMessage = null;
        if (DateInvalid || Date is not { } date)
        {
            ErrorMessage = Loc.F("Enter the date like {0}.", _format.FormatDate(_clock.Today));
            return;
        }

        if (date > _clock.Today && date != _confirmedFutureDate)
        {
            var keep = await _dialogs.ConfirmAsync(
                Loc.T("A date in the future"),
                Loc.F("{0} has not happened yet. Move the entries to that date?", _format.FormatLongDate(date)),
                Loc.T("Move them"),
                Loc.T("Change the date"));
            if (!keep)
            {
                return;
            }

            _confirmedFutureDate = date;
        }

        try
        {
            PreviousDates = await _entries.SetDatesAsync(_ids.ToDictionary(id => id, _ => date));
            SavedDate = date;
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
