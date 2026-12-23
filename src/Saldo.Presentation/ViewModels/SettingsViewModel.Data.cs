using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Saldo.Core.Services;
using Saldo.Core.Transfer;
using Saldo.Presentation.Localization;
using Saldo.Presentation.Messages;
using Saldo.Presentation.Services;
using Saldo.Presentation.Startup;

namespace Saldo.Presentation.ViewModels;

/// <summary>What the Your data card needs, in one piece so Settings takes one more service, not three.</summary>
public sealed record DataTransfer(IImportService Import, ICategoryService Categories, IEntryService Entries);

/// <summary>An import in the list of recent ones, with its Undo.</summary>
public sealed record ImportRecordRow(ImportRecord Record, string Title, string Detail)
{
    public override string ToString() => Title;
}

/// <summary>
/// Settings → Data → Your data (0.5.0): export everything as one zip of CSV files, import a CSV,
/// Excel or Saldo export through the import dialog, and undo a recent import. An import can be
/// undone for 30 days (<see cref="Saldo.Core.Entities.ImportBatch.UndoableFor"/>); Undo removes what
/// it added and puts back the settings it changed, but keeps anything changed or used since.
/// </summary>
public partial class SettingsViewModel
{
    private DataTransfer? _transfer;

    /// <summary>Whether the card is shown: the services are there (not in tests that leave them out).</summary>
    public bool HasDataTransfer => _transfer is not null;

    public ObservableCollection<ImportRecordRow> RecentImports { get; } = [];

    public bool HasRecentImports => RecentImports.Count > 0;

    /// <summary>What an export, import or undo just did.</summary>
    [ObservableProperty]
    private string? _dataDone;

    /// <summary>What went wrong with one.</summary>
    [ObservableProperty]
    private string? _dataProblem;

    private string ExportName() => $"Saldo export {Stamp()}.zip";

    private async Task ShowImportsAsync()
    {
        if (_transfer is null)
        {
            return;
        }

        var records = await _transfer.Import.RecentAsync();
        RecentImports.Clear();
        foreach (var record in records)
        {
            var when = _formatter.FormatMediumDate(DateOnly.FromDateTime(record.ImportedUtc.ToLocalTime()));
            var parts = new List<string> { Loc.Plural(record.Entries, "{0} entry", "{0} entries") };
            if (record.Others > 0)
            {
                parts.Add(Loc.Plural(record.Others, "{0} other row", "{0} other rows"));
            }

            if (record.ChangedSettings)
            {
                parts.Add(Loc.T("settings"));
            }

            var until = _formatter.FormatMediumDate(DateOnly.FromDateTime(record.UndoableUntilUtc.ToLocalTime()));
            RecentImports.Add(new ImportRecordRow(
                record,
                $"{when} · {record.FileName}",
                string.Join(", ", parts) + "  ·  " + Loc.F("can be undone until {0}", until)));
        }

        OnPropertyChanged(nameof(HasRecentImports));
    }

    [RelayCommand]
    private async Task ExportAsync()
    {
        DataDone = DataProblem = null;
        if (_transfer is null)
        {
            return;
        }

        try
        {
            ExportSummary? summary = null;
            if (await _platform.SaveExportAsync(ExportName(), async path => summary = await _transfer.Import.ExportAsync(path, _platform.Version)) is { } savedAs)
            {
                DataDone = Loc.F("Exported {0} as {1}.", Loc.Plural(summary?.Entries ?? 0, "{0} entry", "{0} entries"), savedAs);
            }
        }
        catch (Exception ex)
        {
            DataProblem = Errors.Describe(ex);
        }
    }

    /// <summary>A phone: the export handed to the share sheet (mail, a chat, Drive).</summary>
    [RelayCommand]
    private async Task ShareExportAsync()
    {
        DataDone = DataProblem = null;
        if (_transfer is null)
        {
            return;
        }

        try
        {
            await _platform.ShareFileAsync(ExportName(), "application/zip", path => _transfer.Import.ExportAsync(path, _platform.Version));
        }
        catch (Exception ex)
        {
            DataProblem = Errors.Describe(ex);
        }
    }

    [RelayCommand]
    private async Task ImportAsync()
    {
        DataDone = DataProblem = null;
        if (_transfer is null)
        {
            return;
        }

        try
        {
            if (await _platform.PickImportFileAsync() is not { } file)
            {
                return;
            }

            var bytes = await Task.Run(() => File.ReadAllBytes(file.Path));
            var ledgerIsEmpty = await _transfer.Entries.GetDateBoundsAsync() is null;
            ImportViewModel dialog;
            if (SaldoExport.IsExport(bytes))
            {
                var data = await Task.Run(() => SaldoExport.Read(bytes, file.Name));
                dialog = ImportViewModel.ForExport(_transfer.Import, _transfer.Categories, _formatter, file.Name, data, ledgerIsEmpty);
            }
            else
            {
                var sheets = await Task.Run(() => SheetReader.Read(bytes, file.Name));
                if (sheets.All(s => s.Rows.Count == 0))
                {
                    DataProblem = Loc.T("That file has no rows to import.");
                    return;
                }

                dialog = ImportViewModel.ForSpreadsheet(_transfer.Import, _transfer.Categories, _formatter, file.Name, sheets, ledgerIsEmpty);
            }

            await dialog.InitializeAsync();
            if (!await _dialogs.ShowAsync(dialog) || dialog.Result is not { } result)
            {
                return;
            }

            DataDone = Loc.F("Imported {0} from {1}. It can be undone below for 30 days.", Loc.Plural(result.Entries, "{0} entry", "{0} entries"), file.Name);
            await AfterChangeAsync(dialog.TookSettings);
        }
        catch (Exception ex)
        {
            DataProblem = Errors.Describe(ex);
        }
    }

    [RelayCommand]
    private async Task UndoImportAsync(ImportRecordRow? row)
    {
        DataDone = DataProblem = null;
        if (_transfer is null || row is null)
        {
            return;
        }

        var confirmed = await _dialogs.ConfirmAsync(
            Loc.T("Undo this import?"),
            Loc.F("Everything {0} added is removed, and settings it changed are put back. Anything you have changed or used since is kept.", row.Record.FileName),
            Loc.T("Undo import"));
        if (!confirmed)
        {
            return;
        }

        try
        {
            var undone = await _transfer.Import.UndoAsync(row.Record.Id);
            var kept = undone.EntriesKept + undone.OthersKept;
            DataDone = Loc.Plural(undone.EntriesRemoved, "Removed {0} entry.", "Removed {0} entries.")
                + (kept > 0 ? " " + Loc.Plural(kept, "{0} row you changed or used since was kept.", "{0} rows you changed or used since were kept.") : string.Empty);
            await AfterChangeAsync(undone.ChangedSettings);
        }
        catch (Exception ex)
        {
            DataProblem = Errors.Describe(ex);
        }
    }

    /// <summary>Every page is out of date; and settings the import or undo changed are applied at once.</summary>
    private async Task AfterChangeAsync(bool settingsChanged)
    {
        if (settingsChanged)
        {
            await ApplyStoredPreferencesAsync();
        }

        WeakReferenceMessenger.Default.Send(new DataChangedMessage(DataKind.Categories));
        WeakReferenceMessenger.Default.Send(new DataChangedMessage(DataKind.Entries));
        WeakReferenceMessenger.Default.Send(new DataChangedMessage(DataKind.Valuations));
        await ShowImportsAsync();
        await Categories.LoadAsync();
    }

    /// <summary>The look, the language and the formats as stored now, applied as the start-up applies them.</summary>
    private async Task ApplyStoredPreferencesAsync()
    {
        _themes.Apply(SaldoStartup.ParseTheme(await _settings.GetAsync(SettingKeys.Theme)));

        var formats = await _store.LoadAsync();
        _formatter.Update(formats);

        if (await _settings.GetAsync(SettingKeys.Language) is { } tag && Loc.Find(tag) is { } language && language != Loc.Current)
        {
            _formatter.SetLanguage(language.Tag);
            Loc.SetLanguage(language.Tag);
        }

        WeakReferenceMessenger.Default.Send(new DataChangedMessage(DataKind.Formats));
        LoadDraft(_formatter.Settings);
        ShowLook();
    }
}
