using System.Collections.ObjectModel;
using Saldo.Presentation.Localization;
using Saldo.Presentation.Messages;
using Saldo.Presentation.Services;
using Saldo.Core;
using Saldo.Core.Appearance;
using Saldo.Core.Dtos;
using Saldo.Core.Entities;
using Saldo.Core.Enums;
using Saldo.Core.Formatting;
using Saldo.Core.Rates;
using Saldo.Core.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;

namespace Saldo.Presentation.ViewModels;

/// <summary>
/// A category in the entry dialog's list. An archived one is only there because the entry being
/// edited has it. <see cref="IsPortfolio"/> is Investment or Pension (an opening balance is
/// offered); <see cref="IsDebt"/> is the built-in Debt (a debt must be chosen).
/// </summary>
public sealed record CategoryChoice(int Id, string Name, bool IsPortfolio, bool IsArchived = false, bool IsDebt = false)
{
    public string Label => IsArchived ? Loc.F("{0} (archived)", Name) : Name;

    // What a screen reader announces for the item.
    public override string ToString() => Label;
}

public sealed record SubcategoryChoice(int Id, string Name, bool IsArchived = false)
{
    public string Label => IsArchived ? Loc.F("{0} (archived)", Name) : Name;

    public override string ToString() => Label;
}

public partial class EntryEditViewModel : ObservableObject, IClosableDialog
{
    // What the last entry added was given, offered again for the next new one — entering a week
    // of receipts should not mean re-picking the day and the category each time. In memory only,
    // so it is back to today, and to no category, when the app starts again.
    private static DateOnly? _lastAddedDate;
    private static int? _lastCategoryId;

    private readonly IEntryService _entryService;
    private readonly ICategoryService _categoryService;
    private readonly IDialogService _dialogService;
    private readonly IValueFormatter _format;
    private readonly IDateTimeProvider _clock;
    private readonly Entry? _editing;
    private bool _initialized;
    private int _subcategoryLoad;

    // A date in the future is asked about once; the same date again in this dialog is not.
    private DateOnly? _confirmedFutureDate;

    // The last entry added here, so "Save and add another" can be taken back.
    private int? _lastAddedId;
    private string _lastAddedText = string.Empty;

    private readonly List<int> _addedIds = [];

    /// <summary>
    /// The entries added in this dialog and still standing (one taken back by Undo is not), so the
    /// Ledger can offer to take them back once it closes (Ctrl+Z).
    /// </summary>
    public IReadOnlyList<int> AddedIds => _addedIds;

    /// <summary>True once an edit has been saved.</summary>
    public bool EditSaved { get; private set; }

    /// <summary>"€ 12,50 · Food › Lunch": the entry last saved here, for the Ledger's Undo bar.</summary>
    public string SavedText { get; private set; } = string.Empty;

    public event EventHandler<bool>? RequestClose;

    /// <summary>Raised after "Save and add another", so the view can put the caret back in Amount.</summary>
    public event EventHandler? ReadyForNext;

    /// <summary>
    /// Raised after every save and every undo, while the dialog is still open, with the entry to
    /// point out (null after an undo). The Ledger behind reloads on it, so what was just added is
    /// seen at once rather than when the dialog closes.
    /// </summary>
    public event EventHandler<int?>? EntriesChanged;

    /// <summary>Entries added in this dialog and still standing.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CancelText))]
    private int _addedCount;

    /// <summary>"Save and add another" only makes sense for a new entry.</summary>
    public bool CanAddAnother => _editing is null;

    /// <summary>Once something has been added there is nothing left to cancel: the button then says Close.</summary>
    public string CancelText => AddedCount > 0 ? Loc.T("Close") : Loc.T("Cancel");

    /// <summary>Confirms the last "Save and add another", e.g. "Added € 12,50 · Food. 2 added so far."</summary>
    [ObservableProperty]
    private string? _addedMessage;

    [ObservableProperty]
    private bool _canUndoLast;

    public string Title => _editing is null ? Loc.T("Add entry") : Loc.T("Edit entry");

    public ObservableCollection<CategoryChoice> AvailableCategories { get; } = [];

    /// <summary>Subcategories of <see cref="SelectedCategory"/> only; empty when it has none.</summary>
    public ObservableCollection<SubcategoryChoice> AvailableSubcategories { get; } = [];

    public IReadOnlyList<EntryType> EntryTypes { get; } = Enum.GetValues<EntryType>();

    [ObservableProperty]
    private DateOnly? _date;

    /// <summary>Set by the date field while its text cannot be read as a date.</summary>
    [ObservableProperty]
    private bool _dateInvalid;

    /// <summary>Under the date: says when it lies in the future, where a mistyped year lands.</summary>
    [ObservableProperty]
    private string? _dateNote;

    /// <summary>Grey "0,00" in the empty amount box: a hint, not a value to delete first.</summary>
    public string AmountHint => _format.FormatAmountForEditing(0m);

    /// <summary>
    /// The amount as typed. Kept as text and read only on Save: bound to a decimal, every keystroke
    /// went through the formatter and back, so typing "12," was rewritten under the caret.
    /// </summary>
    [ObservableProperty]
    private string _amountText = string.Empty;

    /// <summary>What it was paid in, and the rate when that isn't the main currency.</summary>
    public AmountCurrencyViewModel Currency { get; }

    /// <summary>"= € 1.250,00" or "£ 40,00 = € 46,00": what the typed text was understood as, so "12.50" and "1.250" hold no surprises.</summary>
    [ObservableProperty]
    private string? _amountPreview;

    [ObservableProperty]
    private bool _amountInvalid;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsOneOff), nameof(IsExpense), nameof(IsIncome))]
    private EntryType _type = EntryType.Expense;

    /// <summary>
    /// The type as two pills side by side, Expense and Income (0.6.0, feedback-2026-11-27): one
    /// tap, where a drop-down took two. Setting one to false is the other pill's doing, so only
    /// true is acted on.
    /// </summary>
    public bool IsExpense
    {
        get => Type == EntryType.Expense;
        set
        {
            if (value)
            {
                Type = EntryType.Expense;
            }
        }
    }

    /// <inheritdoc cref="IsExpense"/>
    public bool IsIncome
    {
        get => Type == EntryType.Income;
        set
        {
            if (value)
            {
                Type = EntryType.Income;
            }
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsOpeningBalance), nameof(ShowsOneOff), nameof(CanChooseType), nameof(SubcategoryNote), nameof(IsDebt), nameof(SubcategoryLabel))]
    [NotifyCanExecuteChangedFor(nameof(NewSubcategoryCommand))]
    private CategoryChoice? _selectedCategory;

    [ObservableProperty]
    private bool _categoryInvalid;

    [ObservableProperty]
    private SubcategoryChoice? _selectedSubcategory;

    /// <summary>Outlines the subcategory while a debt payment has no debt chosen.</summary>
    [ObservableProperty]
    private bool _subcategoryInvalid;

    partial void OnSelectedSubcategoryChanged(SubcategoryChoice? value) => SubcategoryInvalid = false;

    /// <summary>The built-in Debt: the subcategory is the debt, and must be chosen.</summary>
    public bool IsDebt => SelectedCategory?.IsDebt == true;

    /// <summary>"Debt" over the subcategory list in Debt, where a subcategory is a debt; "Subcategory" elsewhere.</summary>
    public string SubcategoryLabel => IsDebt ? Loc.T("Which debt") : Loc.T("Subcategory");

    [ObservableProperty]
    private string? _description;

    [ObservableProperty]
    private bool _isOneTimeBigExpense;

    /// <summary>Money a holding already held before the ledger began. Only offered on Investment and Pension.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsOneOff), nameof(CanChooseType))]
    private bool _isOpeningBalance;

    public bool ShowsOpeningBalance => SelectedCategory?.IsPortfolio == true;

    private bool IsOpening => ShowsOpeningBalance && IsOpeningBalance;

    /// <summary>A one-off is an expense; an opening balance is neither spending nor a one-off.</summary>
    public bool ShowsOneOff => Type == EntryType.Expense && !IsOpening;

    /// <summary>An opening balance is always money paid in.</summary>
    public bool CanChooseType => !IsOpening;

    [ObservableProperty]
    private string? _errorMessage;

    public EntryEditViewModel(
        IEntryService entryService,
        ICategoryService categoryService,
        IDialogService dialogService,
        IValueFormatter formatter,
        IDateTimeProvider clock,
        Entry? entryToEdit = null,
        IExchangeRates? rates = null)
    {
        _entryService = entryService;
        _categoryService = categoryService;
        _dialogService = dialogService;
        _format = formatter;
        _clock = clock;
        _editing = entryToEdit;
        Currency = new AmountCurrencyViewModel(rates, formatter, entryToEdit?.Date ?? _lastAddedDate ?? clock.Today, entryToEdit);
        Currency.Changed += (_, _) => UpdateAmountPreview();

        if (entryToEdit is not null)
        {
            Date = entryToEdit.Date;
            AmountText = formatter.FormatAmountForEditing(Currency.IsForeign && entryToEdit.OriginalAmount is { } paid ? paid : entryToEdit.Amount);
            Type = entryToEdit.Type;
            Description = entryToEdit.Description;
            IsOneTimeBigExpense = entryToEdit.IsOneTimeBigExpense;
            IsOpeningBalance = entryToEdit.IsOpeningBalance;
        }
        else
        {
            Date = _lastAddedDate ?? clock.Today;
        }
    }

    public async Task InitializeAsync()
    {
        var categories = await _categoryService.GetActiveCategoriesAsync();
        AvailableCategories.Clear();
        foreach (var category in categories)
        {
            AvailableCategories.Add(Choice(category));
        }

        // An entry keeps its category after that category is archived, and must stay editable:
        // the archived one is offered for this entry alone.
        if (_editing?.Category is { } own && AvailableCategories.All(c => c.Id != own.Id))
        {
            AvailableCategories.Add(Choice(own) with { IsArchived = true });
        }

        // A new entry starts on the category last used here, or on none. Never on whichever
        // happens to come first in the alphabet: that put a new user's first entry under Investment.
        var wanted = _editing?.CategoryId ?? _lastCategoryId;
        SelectedCategory = AvailableCategories.FirstOrDefault(c => c.Id == wanted);

        _initialized = true;
        await ReloadSubcategoriesAsync(_editing?.SubcategoryId);
    }

    private static CategoryChoice Choice(Category category) =>
        new(category.Id, category.Name, category.PortfolioCategory.IsPortfolio(), IsDebt: category.PortfolioCategory == PortfolioCategory.Debt);

    partial void OnDateChanged(DateOnly? value)
    {
        Currency.Date = value;
        DateNote = value is { } date && date > _clock.Today
            ? Loc.F("{0} is in the future.", _format.FormatLongDate(date))
            : null;
    }

    partial void OnAmountTextChanged(string value) => UpdateAmountPreview();

    private void UpdateAmountPreview()
    {
        AmountInvalid = false;
        if (!_format.TryParseAmount(AmountText, out var amount) || amount == 0m)
        {
            AmountPreview = null;
        }
        else if (Math.Abs(amount) > Money.Largest)
        {
            // No amount of further typing makes this one right, so it is said at once.
            AmountInvalid = true;
            AmountPreview = Loc.F("That amount is too large. The most Saldo accepts is {0}.", _format.FormatMoney(Money.Largest));
        }
        else
        {
            AmountPreview = Currency.Describe(amount);
        }
    }

    // Changing the category changes which subcategories are valid, so the list is reloaded and
    // any stale selection dropped rather than silently saved against the wrong parent.
    partial void OnSelectedCategoryChanged(CategoryChoice? value)
    {
        CategoryInvalid = false;
        if (_initialized)
        {
            _ = ReloadSubcategoriesAsync(null);
        }
    }

    private async Task ReloadSubcategoriesAsync(int? selectId)
    {
        // The read happens off this thread, so a second change of category can overtake the first.
        var load = ++_subcategoryLoad;
        var category = SelectedCategory;
        IReadOnlyList<Subcategory> subcategories = [];
        try
        {
            if (category is not null)
            {
                subcategories = await _categoryService.GetSubcategoriesAsync(category.Id);
            }
        }
        catch (Exception ex)
        {
            ErrorMessage = Errors.Describe(ex);
        }

        if (load != _subcategoryLoad)
        {
            return;
        }

        AvailableSubcategories.Clear();
        SelectedSubcategory = null;
        foreach (var subcategory in subcategories)
        {
            AvailableSubcategories.Add(new SubcategoryChoice(subcategory.Id, subcategory.Name));
        }

        // The same for a subcategory archived since: it used to vanish from the entry on Save.
        if (_editing?.Subcategory is { } own && category?.Id == _editing.CategoryId && AvailableSubcategories.All(s => s.Id != own.Id))
        {
            AvailableSubcategories.Add(new SubcategoryChoice(own.Id, own.Name, IsArchived: true));
        }

        if (selectId is not null)
        {
            SelectedSubcategory = AvailableSubcategories.FirstOrDefault(s => s.Id == selectId);
        }

        OnPropertyChanged(nameof(HasSubcategories));
    }

    /// <summary>False hides the dropdown in favour of a note, so an empty list is never shown.</summary>
    public bool HasSubcategories => AvailableSubcategories.Count > 0;

    /// <summary>What stands where the list would be while there is nothing to choose from.</summary>
    public string SubcategoryNote => SelectedCategory is null
        ? Loc.T("Choose a category first.")
        : IsDebt
            ? Loc.T("No debts yet. Add one with + New, or on the Debt page.")
            : Loc.T("This category has no subcategories yet.");

    private bool HasCategory => SelectedCategory is not null;

    /// <summary>Opens the New category dialog (name and colour) and selects what it creates.</summary>
    [RelayCommand]
    private async Task NewCategoryAsync()
    {
        ErrorMessage = null;
        Category? created = null;
        var colors = Enumerable.Range(0, 16).Select(CategoryColors.ForIndex).ToList();

        var dialog = new NewNameViewModel(
            Loc.T("New category"),
            null,
            async (name, color) => created = await _categoryService.CreateCategoryAsync(name, color),
            colors,
            colors[AvailableCategories.Count % colors.Count]);

        if (await _dialogService.ShowAsync(dialog) && created is not null)
        {
            var choice = new CategoryChoice(created.Id, created.Name, IsPortfolio: false);
            AvailableCategories.Add(choice);
            SelectedCategory = choice;
            WeakReferenceMessenger.Default.Send(new DataChangedMessage(DataKind.Categories));
        }
    }

    /// <summary>Opens the New subcategory dialog for the chosen category and selects what it creates.</summary>
    [RelayCommand(CanExecute = nameof(HasCategory))]
    private async Task NewSubcategoryAsync()
    {
        ErrorMessage = null;
        if (SelectedCategory is not { } parent)
        {
            CategoryInvalid = true;
            ErrorMessage = Loc.T("Choose a category first.");
            return;
        }

        Subcategory? created = null;
        var dialog = new NewNameViewModel(
            Loc.T("New subcategory"),
            Loc.F("Under {0}", parent.Name),
            async (name, _) => created = await _categoryService.CreateSubcategoryAsync(parent.Id, name));

        if (await _dialogService.ShowAsync(dialog) && created is not null)
        {
            await ReloadSubcategoriesAsync(created.Id);
            WeakReferenceMessenger.Default.Send(new DataChangedMessage(DataKind.Categories));
        }
    }

    [RelayCommand]
    private void ClearSubcategory() => SelectedSubcategory = null;

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (await SaveCoreAsync() is not null)
        {
            RequestClose?.Invoke(this, true);
        }
    }

    /// <summary>
    /// Saves, then clears the amount, description and one-off flag for the next entry. Date, currency, type,
    /// category and subcategory stay: a batch of receipts usually shares them.
    /// </summary>
    [RelayCommand]
    private async Task SaveAndAddAnotherAsync()
    {
        if (await SaveCoreAsync() is not { } saved)
        {
            return;
        }

        _lastAddedId = saved.Id;
        _lastAddedText = SavedText;
        AddedMessage = AddedCount == 1
            ? Loc.F("Added {0}.", _lastAddedText)
            : Loc.F("Added {0}. {1} added so far.", _lastAddedText, AddedCount);
        CanUndoLast = true;

        AmountText = string.Empty;
        Description = null;
        IsOneTimeBigExpense = false;
        ReadyForNext?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Takes back the entry "Save and add another" last added.</summary>
    [RelayCommand]
    private async Task UndoLastAsync()
    {
        if (_lastAddedId is not { } id)
        {
            return;
        }

        try
        {
            await _entryService.DeleteEntryAsync(id);
            _addedIds.Remove(id);
            _lastAddedId = null;
            CanUndoLast = false;
            AddedCount = Math.Max(AddedCount - 1, 0);
            AddedMessage = Loc.F("Taken back: {0}.", _lastAddedText);
            EntriesChanged?.Invoke(this, null);
        }
        catch (Exception ex)
        {
            ErrorMessage = Errors.Describe(ex);
        }
    }

    /// <summary>Checks what was typed, says plainly what is missing, and saves. Null when nothing was saved.</summary>
    private async Task<Entry?> SaveCoreAsync()
    {
        ErrorMessage = null;
        AmountInvalid = CategoryInvalid = SubcategoryInvalid = false;

        var entry = await TrySaveAsync();
        if (entry is null)
        {
            // An old "Added …" line above a new error reads as if the failed save had worked.
            AddedMessage = null;
            CanUndoLast = false;
        }

        return entry;
    }

    private async Task<Entry?> TrySaveAsync()
    {
        if (DateInvalid || Date is not { } date)
        {
            ErrorMessage = Loc.F("Enter the date like {0}.", _format.FormatDate(_clock.Today));
            return null;
        }

        if (string.IsNullOrWhiteSpace(AmountText))
        {
            AmountInvalid = true;
            ErrorMessage = Loc.T("Enter an amount.");
            return null;
        }

        if (!_format.TryParseAmount(AmountText, out var amount))
        {
            AmountInvalid = true;
            ErrorMessage = Loc.T("That is not an amount Saldo can read. Use digits, with a comma or a full stop before the cents.");
            return null;
        }

        // What would be stored: a fraction of a cent rounds to nothing.
        if (Money.Round(amount) <= 0m)
        {
            AmountInvalid = true;
            ErrorMessage = Loc.T("Enter an amount above zero.");
            return null;
        }

        if (amount > Money.Largest)
        {
            AmountInvalid = true;
            ErrorMessage = Loc.F("That amount is too large. The most Saldo accepts is {0}.", _format.FormatMoney(Money.Largest));
            return null;
        }

        // The rate may still be on its way.
        await Currency.Ready;
        if (Currency.ToMain(amount) is not { } inMain)
        {
            ErrorMessage = Currency.Complain();
            return null;
        }

        if (SelectedCategory is not { } category)
        {
            CategoryInvalid = true;
            ErrorMessage = Loc.T("Choose a category.");
            return null;
        }

        // A payment on Debt lowers one debt, so Saldo has to know which.
        if (category.IsDebt && SelectedSubcategory is null)
        {
            SubcategoryInvalid = true;
            ErrorMessage = Loc.T("Choose which debt this is for. Saldo takes a payment off the debt it is made on.");
            return null;
        }

        // A mistyped year is accepted by every check above; 2031 for 2026 then stretches the
        // charts and opens Analytics on an empty year. So a date that has not happened is asked about.
        if (date > _clock.Today && date != _confirmedFutureDate)
        {
            var keep = await _dialogService.ConfirmAsync(
                Loc.T("A date in the future"),
                Loc.F("{0} has not happened yet. Save the entry with that date?", _format.FormatLongDate(date)),
                Loc.T("Save it"),
                Loc.T("Change the date"));
            if (!keep)
            {
                return null;
            }

            _confirmedFutureDate = date;
        }

        var draft = new EntryDraft
        {
            Date = date,
            Amount = inMain,
            OriginalAmount = Currency.IsForeign ? amount : null,
            OriginalCurrency = Currency.IsForeign ? Currency.CurrencyCode : null,
            Type = IsOpening ? EntryType.Expense : Type,
            CategoryId = category.Id,
            SubcategoryId = SelectedSubcategory?.Id,
            Description = Description,
            IsOneTimeBigExpense = ShowsOneOff && IsOneTimeBigExpense,
            IsOpeningBalance = IsOpening,
        };

        try
        {
            Entry saved;
            if (_editing is null)
            {
                saved = await _entryService.AddEntryAsync(draft);
                _lastAddedDate = date;
                _lastCategoryId = category.Id;
                AddedCount++;
                _addedIds.Add(saved.Id);
            }
            else
            {
                await _entryService.UpdateEntryAsync(_editing.Id, draft);
                saved = _editing;
                saved.Amount = Money.Round(inMain);
                EditSaved = true;
            }

            var where = SelectedSubcategory is { } sub ? $"{category.Name} › {sub.Name}" : category.Name;
            SavedText = $"{_format.FormatMoney(Money.Round(inMain))} · {where}";

            EntriesChanged?.Invoke(this, saved.Id);
            return saved;
        }
        catch (Exception ex)
        {
            // Every failure ends here, not just the expected ones: an unexpected one used to take
            // the whole app down from inside this dialog.
            if (ex is UserErrorException && ex.Message.Contains("amount", StringComparison.OrdinalIgnoreCase))
            {
                AmountInvalid = true;
            }

            ErrorMessage = Errors.Describe(ex);
            return null;
        }
    }

    [RelayCommand]
    private void Cancel() => RequestClose?.Invoke(this, false);
}
