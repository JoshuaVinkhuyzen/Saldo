using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Saldo.Core.Enums;
using Saldo.Core.Formatting;
using Saldo.Core.Services;
using Saldo.Core.Transfer;
using Saldo.Presentation.Localization;
using Saldo.Presentation.Services;

namespace Saldo.Presentation.ViewModels;

/// <summary>The import dialog's two steps.</summary>
public enum ImportStep
{
    /// <summary>A spreadsheet: which sheet, where the column names are, what each column holds.</summary>
    Columns,

    /// <summary>What will come in, what not and why, and where each category goes.</summary>
    Preview,
}

/// <summary>Which rows the preview lists.</summary>
public enum ImportRowFilter
{
    ToAdd,
    NeedsALook,
    All,
}

/// <summary>A choice in a drop-down whose label is already in the interface language.</summary>
public sealed record ImportOption<T>(T Value, string Label)
{
    public override string ToString() => Label;
}

/// <summary>One column of the sheet in the mapping step: its name, a few of its values, and its role.</summary>
public sealed partial class ImportColumnViewModel(int index, string name, string samples, IReadOnlyList<ImportOption<ColumnRole>> roles, Action<ImportColumnViewModel, ColumnRole> changed)
    : ObservableObject
{
    private bool _quiet;

    public int Index { get; } = index;

    public string Name { get; } = name;

    /// <summary>The first few values under it, so the user sees what it holds.</summary>
    public string Samples { get; } = samples;

    public IReadOnlyList<ImportOption<ColumnRole>> Roles { get; } = roles;

    [ObservableProperty]
    private ImportOption<ColumnRole>? _role;

    /// <summary>Shows a role the mapping gave it, without that counting as the user's choice.</summary>
    public void Show(ColumnRole role)
    {
        _quiet = true;
        try
        {
            Role = Roles.First(r => r.Value == role);
        }
        finally
        {
            _quiet = false;
        }
    }

    partial void OnRoleChanged(ImportOption<ColumnRole>? value)
    {
        if (!_quiet && value is not null)
        {
            changed(this, value.Value);
        }
    }
}

/// <summary>A category from the file in the preview, and where its rows go.</summary>
public sealed partial class ImportCategoryViewModel(PlannedCategory planned, string count, IReadOnlyList<ImportOption<int?>> options, Action changed) : ObservableObject
{
    private bool _quiet = true;

    public PlannedCategory Planned { get; } = planned;

    public string Name => Planned.Incoming.Name;

    /// <summary>"12 entries", and the subcategories it would make.</summary>
    public string Detail { get; } = count;

    public IReadOnlyList<ImportOption<int?>> Options { get; } = options;

    [ObservableProperty]
    private ImportOption<int?>? _selected;

    public void Show(int? existingId)
    {
        _quiet = true;
        Selected = Options.FirstOrDefault(o => o.Value == existingId) ?? Options[0];
        _quiet = false;
    }

    partial void OnSelectedChanged(ImportOption<int?>? value)
    {
        if (!_quiet)
        {
            changed();
        }
    }
}

/// <summary>One row of the file in the preview: ticked to come in, or why not.</summary>
public sealed partial class ImportRowViewModel : ObservableObject
{
    private readonly Action<ImportRowViewModel> _ticked;

    public ImportRowViewModel(PlannedEntry planned, IValueFormatter formatter, Action<ImportRowViewModel> ticked)
    {
        _ticked = ticked;
        Planned = planned;
        var incoming = planned.Incoming;
        var readable = incoming.Problem is null || incoming.Category is not null && incoming.Amount != 0;
        Date = incoming.Problem is null ? formatter.FormatDate(incoming.Date) : string.Empty;
        Amount = incoming.Problem is null ? formatter.FormatSignedMoney(incoming.Type == EntryType.Income ? incoming.Amount : -incoming.Amount) : string.Empty;
        IsIncome = incoming.Type == EntryType.Income;
        Description = readable && incoming.Problem is null ? incoming.Description ?? string.Empty : incoming.Raw ?? string.Empty;
        Where = planned.Where;
        Note = planned.Note is { } note ? ImportViewModel.Describe(note, formatter) : null;
        Status = planned.Status switch
        {
            PlannedStatus.LikelyDuplicate => Loc.T("Likely duplicate"),
            PlannedStatus.AlreadyThere => Loc.T("Already in Saldo"),
            PlannedStatus.Skipped => Loc.T("Skipped"),
            _ => null,
        };
        _isIncluded = planned.Included;
    }

    public PlannedEntry Planned { get; }

    public int Line => Planned.Incoming.Line;

    public string LineText => Loc.F("Row {0}", Line);

    public string Date { get; }

    public string Amount { get; }

    public bool IsIncome { get; }

    public string Description { get; }

    public string Where { get; }

    /// <summary>Why it is skipped or wants a look; null when there is nothing to say.</summary>
    public string? Note { get; }

    /// <summary>"Likely duplicate", "Skipped", or null for a plain new row.</summary>
    public string? Status { get; }

    public bool CanTick => Planned.CanTick;

    public bool NeedsALook => Planned.Status != PlannedStatus.New || Planned.Note is not null;

    [ObservableProperty]
    private bool _isIncluded;

    partial void OnIsIncludedChanged(bool value) => _ticked(this);
}

/// <summary>
/// The import dialog (0.5.0): one screen for CSV, Excel and Saldo's own export. A spreadsheet first
/// goes through the mapping step, where Saldo's guess at each column can be corrected; Saldo's export
/// needs none. The preview then shows what will come in, what will not and why, likely duplicates
/// (unticked), and where each category goes. Nothing is saved before Import, and the whole import can
/// be undone from Settings for 30 days (data-safety rule 4).
/// </summary>
public sealed partial class ImportViewModel : ObservableObject, IClosableDialog
{
    private readonly IImportService _import;
    private readonly ICategoryService _categories;
    private readonly IValueFormatter _formatter;
    private readonly IReadOnlyList<ImportSheet> _sheets;
    private readonly string _fallbackCategory;
    private readonly ImportChoices _choices = new();
    private ColumnMapping? _mapping;
    private IncomingData? _data;
    private IReadOnlyList<ImportOption<int?>> _existing = [];
    private List<ImportRowViewModel> _allRows = [];
    private int _planVersion;

    public event EventHandler<bool>? RequestClose;

    private ImportViewModel(IImportService import, ICategoryService categories, IValueFormatter formatter, string fileName, IReadOnlyList<ImportSheet> sheets, IncomingData? export, bool ledgerIsEmpty)
    {
        _import = import;
        _categories = categories;
        _formatter = formatter;
        _sheets = sheets;
        _data = export;
        _fallbackCategory = Loc.T("Imported");
        FileName = fileName;
        IsSaldoExport = export is not null;
        _choices.ApplySettings = ledgerIsEmpty;
        _applySettings = ledgerIsEmpty;
        _step = export is null ? ImportStep.Columns : ImportStep.Preview;

        RoleOptions =
        [
            new(ColumnRole.Ignore, Loc.T("Not imported")),
            new(ColumnRole.Date, Loc.T("Date")),
            new(ColumnRole.Amount, Loc.T("Amount (minus is an expense)")),
            new(ColumnRole.Income, Loc.T("Income amount")),
            new(ColumnRole.Expense, Loc.T("Expense amount")),
            new(ColumnRole.Direction, Loc.T("Income or expense")),
            new(ColumnRole.Category, Loc.T("Category")),
            new(ColumnRole.Subcategory, Loc.T("Subcategory")),
            new(ColumnRole.Description, Loc.T("Description")),
        ];
        Sheets = sheets.Select((s, i) => new ImportOption<int>(i, s.Name)).ToList();
    }

    /// <summary>For a CSV or Excel file: the mapping step comes first.</summary>
    public static ImportViewModel ForSpreadsheet(IImportService import, ICategoryService categories, IValueFormatter formatter, string fileName, IReadOnlyList<ImportSheet> sheets, bool ledgerIsEmpty) =>
        new(import, categories, formatter, fileName, sheets, null, ledgerIsEmpty);

    /// <summary>For Saldo's own export: straight to the preview.</summary>
    public static ImportViewModel ForExport(IImportService import, ICategoryService categories, IValueFormatter formatter, string fileName, IncomingData data, bool ledgerIsEmpty) =>
        new(import, categories, formatter, fileName, [], data, ledgerIsEmpty);

    public string FileName { get; }

    public string Title => Loc.F("Import {0}", FileName);

    public bool IsSaldoExport { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsColumnsStep), nameof(IsPreviewStep), nameof(CanGoBack), nameof(StepCaption))]
    private ImportStep _step;

    public bool IsColumnsStep => Step == ImportStep.Columns;

    public bool IsPreviewStep => Step == ImportStep.Preview;

    public bool CanGoBack => IsPreviewStep && !IsSaldoExport;

    public string StepCaption => IsSaldoExport
        ? Loc.T("A Saldo export: everything in it is known, so there is nothing to match. Check what will come in, then import.")
        : IsColumnsStep
            ? Loc.T("Step 1 of 2. Saldo has guessed what each column holds. Correct anything it got wrong.")
            : Loc.T("Step 2 of 2. Check what will come in. Nothing is saved until you import, and an import can be undone.");

    /// <summary>A problem to show: the file, the plan or the import went wrong.</summary>
    [ObservableProperty]
    private string? _error;

    [ObservableProperty]
    private bool _isBusy;

    /// <summary>What was imported, once it was; Settings reads it after the dialog closes.</summary>
    public ImportResult? Result { get; private set; }

    /// <summary>Whether the import took the file's settings, which the app must then apply.</summary>
    public bool TookSettings { get; private set; }

    /// <summary>Loads what both steps need: the ledger's categories, and the first guess or the first plan.</summary>
    public async Task InitializeAsync()
    {
        var tree = await _categories.GetCategoryTreeAsync(includeArchived: true);
        _existing = tree
            .Select(n => new ImportOption<int?>(n.Category.Id, n.Category.IsArchived ? Loc.F("Into “{0}” (archived)", n.Category.Name) : Loc.F("Into “{0}”", n.Category.Name)))
            .ToList();

        if (IsSaldoExport)
        {
            await PlanAsync();
        }
        else
        {
            _mapping = ColumnGuess.Guess(_sheets, _formatter.Settings);
            ShowSheet(_mapping);
        }
    }

    // ---- step 1: the columns ------------------------------------------------------------------

    public IReadOnlyList<ImportOption<ColumnRole>> RoleOptions { get; }

    public IReadOnlyList<ImportOption<int>> Sheets { get; }

    public bool HasSeveralSheets => Sheets.Count > 1;

    [ObservableProperty]
    private ImportOption<int>? _selectedSheet;

    public ObservableCollection<ImportOption<int?>> HeaderRows { get; } = [];

    [ObservableProperty]
    private ImportOption<int?>? _selectedHeaderRow;

    public ObservableCollection<ImportColumnViewModel> Columns { get; } = [];

    /// <summary>What is missing before rows can be read; null when nothing is.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(NextCommand))]
    private string? _mappingProblem;

    /// <summary>"118 rows read as entries. 2 can't be read; the preview says why."</summary>
    [ObservableProperty]
    private string? _readSummary;

    /// <summary>The first row as Saldo reads it, to check the guess against: "5 January 2026 · Supermarket · -€ 54,37 · Groceries".</summary>
    [ObservableProperty]
    private string? _example;

    private bool _showingSheet;

    private void ShowSheet(ColumnMapping mapping)
    {
        _showingSheet = true;
        try
        {
            var sheet = _sheets[mapping.SheetIndex];
            SelectedSheet = Sheets[mapping.SheetIndex];

            HeaderRows.Clear();
            HeaderRows.Add(new ImportOption<int?>(null, Loc.T("No column names")));
            for (var r = 0; r < Math.Min(sheet.Rows.Count, 20); r++)
            {
                var cells = sheet.Rows[r].Select(c => c.Text.Trim()).Where(t => t.Length > 0).Take(4).ToList();
                var text = string.Join(", ", cells);
                HeaderRows.Add(new ImportOption<int?>(r, Loc.F("Row {0}", r + 1) + (text.Length > 0 ? ": " + Shorten(text, 48) : string.Empty)));
            }

            SelectedHeaderRow = HeaderRows.FirstOrDefault(h => h.Value == mapping.HeaderRow) ?? HeaderRows[0];

            Columns.Clear();
            for (var c = 0; c < sheet.ColumnCount; c++)
            {
                var name = mapping.HeaderRow is { } header && sheet.Cell(header, c).Text.Trim() is { Length: > 0 } named
                    ? named
                    : Loc.F("Column {0}", ColumnLetter(c));
                var samples = string.Join("  ·  ", sheet.Rows.Skip(mapping.FirstDataRow)
                    .Select(r => c < r.Length ? r[c] : ImportCell.Empty)
                    .Where(x => !x.IsEmpty)
                    .Take(3)
                    .Select(x => Shorten(x.Text.Trim(), 28)));
                var column = new ImportColumnViewModel(c, name, samples, RoleOptions, OnColumnRoleChosen);
                column.Show(mapping.RoleOf(c));
                Columns.Add(column);
            }

            _mapping = mapping with { Roles = Enumerable.Range(0, sheet.ColumnCount).Select(mapping.RoleOf).ToList() };
        }
        finally
        {
            _showingSheet = false;
        }

        OnPropertyChanged(nameof(HasSeveralSheets));
        Reread();
    }

    partial void OnSelectedSheetChanged(ImportOption<int>? value)
    {
        if (!_showingSheet && value is not null)
        {
            ShowSheet(ColumnGuess.Guess(_sheets, value.Value, _formatter.Settings));
        }
    }

    partial void OnSelectedHeaderRowChanged(ImportOption<int?>? value)
    {
        if (!_showingSheet && value is not null && _mapping is not null)
        {
            ShowSheet(ColumnGuess.Guess(_sheets[_mapping.SheetIndex], _mapping.SheetIndex, value.Value, _formatter.Settings));
        }
    }

    private void OnColumnRoleChosen(ImportColumnViewModel column, ColumnRole role)
    {
        if (_mapping is null)
        {
            return;
        }

        _mapping = _mapping.With(column.Index, role);
        foreach (var other in Columns.Where(c => c != column))
        {
            if (other.Role?.Value != _mapping.RoleOf(other.Index))
            {
                other.Show(_mapping.RoleOf(other.Index));
            }
        }

        Reread();
    }

    /// <summary>Reads the rows with the mapping as it stands, for the summary and the example.</summary>
    private void Reread()
    {
        if (_mapping is null)
        {
            return;
        }

        MappingProblem = _mapping.Missing() is { } missing ? Loc.T(missing) : null;
        if (MappingProblem is not null)
        {
            ReadSummary = Example = null;
            return;
        }

        var data = ReadSpreadsheet();
        var good = data.Entries.Count(e => e.Problem is null);
        var bad = data.Entries.Count - good;
        ReadSummary = Loc.Plural(good, "{0} row reads as an entry.", "{0} rows read as entries.")
            + (bad > 0 ? " " + Loc.Plural(bad, "{0} can't be read; the next step says why.", "{0} can't be read; the next step says why.") : string.Empty);
        Example = data.Entries.FirstOrDefault(e => e.Problem is null) is { } first
            ? string.Join("  ·  ", new[]
            {
                _formatter.FormatMediumDate(first.Date),
                first.Description ?? string.Empty,
                _formatter.FormatSignedMoney(first.Type == EntryType.Income ? first.Amount : -first.Amount),
                first.Category?.Name ?? string.Empty,
            }.Where(t => t.Length > 0))
            : null;
    }

    private IncomingData ReadSpreadsheet() =>
        SpreadsheetImport.Read(_sheets[_mapping!.SheetIndex], _mapping, _formatter.Settings, FileName, _fallbackCategory);

    private bool CanGoNext() => MappingProblem is null && !IsBusy;

    [RelayCommand(CanExecute = nameof(CanGoNext))]
    private async Task NextAsync()
    {
        if (_mapping?.Missing() is not null)
        {
            return;
        }

        // A new reading of the file: earlier choices were about other rows.
        _data = ReadSpreadsheet();
        _choices.Categories.Clear();
        _choices.Ticked.Clear();
        Step = ImportStep.Preview;
        await PlanAsync();
    }

    [RelayCommand]
    private void Back()
    {
        Error = null;
        Step = ImportStep.Columns;
    }

    // ---- step 2: the preview ------------------------------------------------------------------

    public ObservableCollection<string> Summary { get; } = [];

    public ObservableCollection<ImportCategoryViewModel> CategoryChoices { get; } = [];

    public bool HasCategoryChoices => CategoryChoices.Count > 0;

    public ObservableCollection<ImportRowViewModel> Rows { get; } = [];

    [ObservableProperty]
    private ImportRowFilter _filter = ImportRowFilter.ToAdd;

    [ObservableProperty]
    private string _toAddLabel = string.Empty;

    [ObservableProperty]
    private string _needsALookLabel = string.Empty;

    [ObservableProperty]
    private string _allLabel = string.Empty;

    /// <summary>Whether the file has settings, or built-in names, that differ from the ledger's.</summary>
    [ObservableProperty]
    private bool _canApplySettings;

    [ObservableProperty]
    private string? _settingsDetail;

    [ObservableProperty]
    private bool _applySettings;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ImportCommand))]
    private bool _hasAnything;

    [ObservableProperty]
    private string _importText = string.Empty;

    private ImportPlan? _plan;

    partial void OnApplySettingsChanged(bool value)
    {
        _choices.ApplySettings = value;
        ShowCounts();
    }

    partial void OnFilterChanged(ImportRowFilter value) => ShowRows();

    private async Task PlanAsync()
    {
        if (_data is null)
        {
            return;
        }

        var version = ++_planVersion;
        IsBusy = true;
        Error = null;
        try
        {
            var plan = await _import.PlanAsync(_data, _choices);
            if (version != _planVersion)
            {
                return;
            }

            _plan = plan;
            ShowPlan(plan);
        }
        catch (Exception ex)
        {
            Error = Errors.Describe(ex);
        }
        finally
        {
            if (version == _planVersion)
            {
                IsBusy = false;
                NextCommand.NotifyCanExecuteChanged();
                ImportCommand.NotifyCanExecuteChanged();
            }
        }
    }

    private void ShowPlan(ImportPlan plan)
    {
        CategoryChoices.Clear();
        foreach (var planned in plan.Categories.Where(c => c.IsChoice && (c.EntryCount > 0 || IsSaldoExport)))
        {
            var options = new List<ImportOption<int?>>();
            if (planned.CanCreate)
            {
                options.Add(new ImportOption<int?>(null, Loc.T("New category")));
            }

            options.AddRange(_existing);
            var detail = Loc.Plural(planned.EntryCount, "{0} entry", "{0} entries")
                + (planned.NewSubcategories.Count > 0 ? "  ·  " + Loc.F("new subcategories: {0}", string.Join(", ", planned.NewSubcategories)) : string.Empty);
            var choice = new ImportCategoryViewModel(planned, detail, options, () => _ = ChooseCategoriesAsync());
            choice.Show(planned.ExistingId);
            CategoryChoices.Add(choice);
        }

        OnPropertyChanged(nameof(HasCategoryChoices));

        CanApplySettings = IsSaldoExport && plan.Changes.Count > 0;
        SettingsDetail = CanApplySettings
            ? Loc.T("Its look, language, formats and the pages' choices, and its names and colours for Investment, Pension and Debt. Undo puts yours back.")
            : null;

        _allRows = plan.Entries.Select(e => new ImportRowViewModel(e, _formatter, OnRowTicked)).ToList();
        ShowCounts();
        ShowRows();
    }

    private async Task ChooseCategoriesAsync()
    {
        foreach (var choice in CategoryChoices)
        {
            _choices.Categories[choice.Planned.Incoming] = choice.Selected?.Value is { } id ? Saldo.Core.Transfer.CategoryChoice.Into(id) : Saldo.Core.Transfer.CategoryChoice.Create;
        }

        await PlanAsync();
    }

    private void OnRowTicked(ImportRowViewModel row)
    {
        _choices.Ticked[row.Line] = row.IsIncluded;
        // The row stays in the list until the filter changes, so an untick can be taken back.
        ShowCounts();
    }

    /// <summary>The summary lines, the filter pills' counts and the Import button, from the plan and the ticks.</summary>
    private void ShowCounts()
    {
        if (_plan is not { } plan)
        {
            return;
        }

        var toAdd = _allRows.Count(r => r.IsIncluded);
        var duplicates = plan.Entries.Count(e => e.Status == PlannedStatus.LikelyDuplicate);
        var duplicatesTicked = _allRows.Count(r => r.Planned.Status == PlannedStatus.LikelyDuplicate && r.IsIncluded);
        var already = plan.Count(PlannedStatus.AlreadyThere);
        var skipped = plan.Count(PlannedStatus.Skipped);

        Summary.Clear();
        Summary.Add(Loc.Plural(toAdd, "{0} entry will be added.", "{0} entries will be added."));
        if (duplicates > 0)
        {
            Summary.Add(Loc.Plural(duplicates, "{0} looks like an entry Saldo already has, so it is not ticked.", "{0} look like entries Saldo already has, so they are not ticked.")
                + (duplicatesTicked > 0 ? " " + Loc.Plural(duplicatesTicked, "You ticked {0}.", "You ticked {0}.") : string.Empty));
        }

        if (already > 0)
        {
            Summary.Add(Loc.Plural(already, "{0} is already in Saldo.", "{0} are already in Saldo."));
        }

        if (skipped > 0)
        {
            Summary.Add(Loc.Plural(skipped, "{0} row can't be imported; the list says why.", "{0} rows can't be imported; the list says why."));
        }

        if (plan.CategoriesToCreate > 0)
        {
            Summary.Add(Loc.Plural(plan.CategoriesToCreate, "{0} new category.", "{0} new categories."));
        }

        if (plan.SubcategoriesToCreate > 0)
        {
            Summary.Add(Loc.Plural(plan.SubcategoriesToCreate, "{0} new subcategory.", "{0} new subcategories."));
        }

        if (plan.Valuations.Count > 0)
        {
            var parts = new List<string>();
            if (plan.ValuationsToAdd > 0)
            {
                parts.Add(Loc.Plural(plan.ValuationsToAdd, "{0} valuation or balance update will be added.", "{0} valuations and balance updates will be added."));
            }

            if (plan.Valuations.Count > plan.ValuationsToAdd)
            {
                parts.Add(Loc.Plural(plan.Valuations.Count - plan.ValuationsToAdd, "{0} valuation or balance update is already there or kept as you have it.", "{0} valuations and balance updates are already there or kept as you have them."));
            }

            Summary.Add(string.Join(" ", parts));
        }

        if (plan.StartingBalance is { } balance)
        {
            Summary.Add(balance == PlannedStatus.New
                ? Loc.T("The starting balance will be added.")
                : balance == PlannedStatus.Skipped && plan.StartingBalanceNote is { } note ? Describe(note, _formatter) : Loc.T("The starting balance is already in Saldo."));
        }

        if (plan.BalanceChecks.Count > 0)
        {
            var parts = new List<string>();
            if (plan.BalanceChecksToAdd > 0)
            {
                parts.Add(Loc.Plural(plan.BalanceChecksToAdd, "{0} balance check will be added.", "{0} balance checks will be added."));
            }

            if (plan.BalanceChecks.Count > plan.BalanceChecksToAdd)
            {
                parts.Add(Loc.Plural(plan.BalanceChecks.Count - plan.BalanceChecksToAdd, "{0} balance check is already there or left out.", "{0} balance checks are already there or left out."));
            }

            Summary.Add(string.Join(" ", parts));
        }

        ToAddLabel = Loc.F("To add ({0})", toAdd);
        NeedsALookLabel = Loc.F("Needs a look ({0})", _allRows.Count(r => r.NeedsALook));
        AllLabel = Loc.F("All ({0})", _allRows.Count);

        var others = plan.ValuationsToAdd + (plan.StartingBalance == PlannedStatus.New ? 1 : 0) + plan.BalanceChecksToAdd + plan.CategoriesToCreate + plan.SubcategoriesToCreate;
        HasAnything = toAdd > 0 || others > 0 || (ApplySettings && plan.Changes.Count > 0);
        ImportText = toAdd > 0 ? Loc.Plural(toAdd, "Import {0} entry", "Import {0} entries") : Loc.T("Import");

        // A file with nothing new (Saldo's own export, imported again) says so first.
        if (!HasAnything)
        {
            Summary.Insert(0, Loc.T("There is nothing new in that file to import."));
        }
    }

    private void ShowRows()
    {
        Rows.Clear();
        foreach (var row in _allRows.Where(r => Filter switch
                 {
                     ImportRowFilter.ToAdd => r.IsIncluded || r.CanTick,
                     ImportRowFilter.NeedsALook => r.NeedsALook,
                     _ => true,
                 }))
        {
            Rows.Add(row);
        }
    }

    private bool CanImport() => HasAnything && !IsBusy;

    [RelayCommand(CanExecute = nameof(CanImport))]
    private async Task ImportAsync()
    {
        if (_data is null)
        {
            return;
        }

        IsBusy = true;
        Error = null;
        ImportCommand.NotifyCanExecuteChanged();
        try
        {
            Result = await _import.ApplyAsync(_data, _choices);
            TookSettings = _choices.ApplySettings && Result.Changes > 0;
            RequestClose?.Invoke(this, true);
        }
        catch (Exception ex)
        {
            Error = Errors.Describe(ex);
        }
        finally
        {
            IsBusy = false;
            ImportCommand.NotifyCanExecuteChanged();
        }
    }

    partial void OnIsBusyChanged(bool value)
    {
        NextCommand.NotifyCanExecuteChanged();
        ImportCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand]
    private void Cancel() => RequestClose?.Invoke(this, false);

    // ---- helpers ------------------------------------------------------------------------------

    /// <summary>A note in the interface language, its amounts and dates written the user's way.</summary>
    public static string Describe(ImportNote note, IValueFormatter formatter) =>
        Loc.F(note.Key, note.Args.Select(a => a switch
        {
            decimal amount => formatter.FormatMoney(amount),
            DateOnly date => formatter.FormatDate(date),
            _ => a,
        }).ToArray());

    private static string Shorten(string text, int length) => text.Length <= length ? text : text[..(length - 1)].TrimEnd() + "…";

    /// <summary>A, B, …, Z, AA: as a spreadsheet names its columns.</summary>
    public static string ColumnLetter(int index)
    {
        var name = string.Empty;
        for (var n = index + 1; n > 0; n = (n - 1) / 26)
        {
            name = (char)('A' + (n - 1) % 26) + name;
        }

        return name;
    }
}
