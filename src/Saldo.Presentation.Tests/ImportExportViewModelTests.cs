using Saldo.Core.Diagnostics;
using Saldo.Core.Services;
using Saldo.Core.Tests.TestSupport;
using Saldo.Core.Transfer;
using Saldo.Presentation.Localization;
using Saldo.Presentation.Services;
using Saldo.Presentation.Tests.TestSupport;
using Saldo.Presentation.ViewModels;

namespace Saldo.Presentation.Tests;

/// <summary>
/// Settings → Your data (0.5.0) and the import dialog: export, the mapping step, the preview, import,
/// and undo, driven as the user would with the real services under them.
/// </summary>
public sealed class ImportExportViewModelTests : ViewModelTest
{
    private const string Bank =
        "Datum;Naam / Omschrijving;Af Bij;Bedrag (EUR);Categorie\r\n" +
        "20260502;Albert Heijn;Af;23,45;Food\r\n" +
        "20260503;Salaris;Bij;3.100,00;Inkomen\r\n" +
        "20260504;Bakker;Af;4,10;\r\n";

    private ImportService Import => new(Db.ContextFactory, Clock);

    private async Task<SettingsViewModel> PageAsync()
    {
        var page = new SettingsViewModel(
            new FormatSettingsService(Db.Settings), Format, Db.Settings, Db.Backups, Dialogs, Platform, Theme,
            Db.Paths, new StartupState(), NullLog.Instance, Clock, new CategoryManagementViewModel(Db.Categories),
            transfer: new DataTransfer(Import, Db.Categories, Db.Entries));
        await page.ActivateAsync();
        return page;
    }

    private string File(string name, string text)
    {
        var path = Path.Combine(Db.TempDirectory, name);
        System.IO.File.WriteAllText(path, text);
        return path;
    }

    private ImportViewModel Dialog(string csv) =>
        ImportViewModel.ForSpreadsheet(Import, Db.Categories, Format, "bank.csv", SheetReader.Read(System.Text.Encoding.UTF8.GetBytes(csv), "bank.csv"), ledgerIsEmpty: false);

    [Fact]
    public async Task The_mapping_step_shows_the_guess_and_follows_a_correction()
    {
        var dialog = Dialog(Bank);
        await dialog.InitializeAsync();

        Assert.True(dialog.IsColumnsStep);
        Assert.Equal(["Datum", "Naam / Omschrijving", "Af Bij", "Bedrag (EUR)", "Categorie"], dialog.Columns.Select(c => c.Name));
        Assert.Equal(
            [Core.Transfer.ColumnRole.Date, Core.Transfer.ColumnRole.Description, Core.Transfer.ColumnRole.Direction, Core.Transfer.ColumnRole.Amount, Core.Transfer.ColumnRole.Category],
            dialog.Columns.Select(c => c.Role!.Value));
        Assert.Equal("3 rows read as entries.", dialog.ReadSummary);
        Assert.Contains("Albert Heijn", dialog.Example);

        // Taking the date away says what is missing, and Next waits for it.
        dialog.Columns[0].Role = dialog.RoleOptions.First(r => r.Value == Core.Transfer.ColumnRole.Ignore);
        Assert.Equal("Choose which column holds the date.", dialog.MappingProblem);
        Assert.False(dialog.NextCommand.CanExecute(null));

        // Giving the date to another column takes it from the one that had it.
        dialog.Columns[0].Role = dialog.RoleOptions.First(r => r.Value == Core.Transfer.ColumnRole.Date);
        Assert.Null(dialog.MappingProblem);
        Assert.True(dialog.NextCommand.CanExecute(null));
    }

    [Fact]
    public async Task The_preview_lists_categories_duplicates_and_what_will_come_in()
    {
        var food = await CategoryAsync("Food");
        await EntryAsync(food, 23.45m, date: new DateOnly(2026, 5, 2), description: "Albert Heijn");
        var dialog = Dialog(Bank);
        await dialog.InitializeAsync();

        await dialog.NextCommand.ExecuteAsync(null);

        Assert.True(dialog.IsPreviewStep);
        Assert.Contains("2 entries will be added.", dialog.Summary);
        Assert.Contains(dialog.Summary, s => s.StartsWith("1 looks like an entry Saldo already has", StringComparison.Ordinal));
        Assert.Equal(["Inkomen", "Imported"], dialog.CategoryChoices.Where(c => c.Selected?.Value is null).Select(c => c.Name));
        Assert.Equal("Import 2 entries", dialog.ImportText);

        // Ticking the duplicate adds it to the count.
        var duplicate = dialog.Rows.Single(r => r.Planned.Status == PlannedStatus.LikelyDuplicate);
        Assert.Equal("Likely duplicate", duplicate.Status);
        duplicate.IsIncluded = true;
        Assert.Equal("Import 3 entries", dialog.ImportText);
    }

    [Fact]
    public async Task Putting_a_category_into_one_the_ledger_has_plans_again()
    {
        var food = await CategoryAsync("Food");
        var dialog = Dialog(Bank);
        await dialog.InitializeAsync();
        await dialog.NextCommand.ExecuteAsync(null);

        var imported = dialog.CategoryChoices.Single(c => c.Name == "Imported");
        imported.Selected = imported.Options.Single(o => o.Value == food.Id);
        await Until.TrueAsync(dialog, () => !dialog.IsBusy && dialog.Rows.Single(r => r.Description == "Bakker").Where == "Food", "the plan again");

        Assert.Equal("Food", dialog.Rows.Single(r => r.Description == "Bakker").Where);
    }

    [Fact]
    public async Task Import_from_Settings_then_undo_it()
    {
        Platform.ImportFileToPick = new PickedFile(File("bank.csv", Bank), "bank.csv");
        Dialogs.OnShow = async shown =>
        {
            var dialog = Assert.IsType<ImportViewModel>(shown);
            await dialog.NextCommand.ExecuteAsync(null);
            await dialog.ImportCommand.ExecuteAsync(null);
            return dialog.Result is not null;
        };
        var page = await PageAsync();

        await page.ImportCommand.ExecuteAsync(null);

        Assert.Null(page.DataProblem);
        Assert.Equal("Imported 3 entries from bank.csv. It can be undone below for 30 days.", page.DataDone);
        var row = Assert.Single(page.RecentImports);
        Assert.Contains("bank.csv", row.Title);
        Assert.Equal(3, (await Db.Entries.GetEntriesAsync(DateOnly.MinValue, DateOnly.MaxValue)).Count);

        Dialogs.ConfirmAnswer = true;
        await page.UndoImportCommand.ExecuteAsync(row);

        Assert.Equal("Removed 3 entries.", page.DataDone);
        Assert.Empty(page.RecentImports);
        Assert.Empty(await Db.Entries.GetEntriesAsync(DateOnly.MinValue, DateOnly.MaxValue));
    }

    [Fact]
    public async Task Undo_asks_first_and_does_nothing_when_told_no()
    {
        await Import.ApplyAsync(TransferSupport.Read(Bank), new ImportChoices());
        var page = await PageAsync();
        Dialogs.ConfirmAnswer = false;

        await page.UndoImportCommand.ExecuteAsync(page.RecentImports.Single());

        Assert.Equal("Undo this import?", Assert.Single(Dialogs.Questions).Title);
        Assert.Single(page.RecentImports);
        Assert.Equal(3, (await Db.Entries.GetEntriesAsync(DateOnly.MinValue, DateOnly.MaxValue)).Count);
    }

    [Fact]
    public async Task Export_saves_a_Saldo_export_named_for_today()
    {
        var food = await CategoryAsync("Food");
        await EntryAsync(food, 12.5m);
        Platform.ExportDestinationToPick = Path.Combine(Db.TempDirectory, "out.zip");
        var page = await PageAsync();

        await page.ExportCommand.ExecuteAsync(null);

        Assert.Equal($"Saldo export {Today:yyyy-MM-dd}.zip", Platform.SuggestedCopyNames.Last());
        Assert.Equal("Exported 1 entry as out.zip.", page.DataDone);
        var data = SaldoExport.Read(await System.IO.File.ReadAllBytesAsync(Platform.ExportDestinationToPick), "out.zip");
        Assert.Single(data.Entries);
    }

    [Fact]
    public async Task A_Saldo_export_into_an_empty_ledger_takes_its_settings_and_applies_them()
    {
        var source = new SqliteTestDatabase();
        try
        {
            await TransferSupport.SeedAsync(source);
            var zip = Path.Combine(Db.TempDirectory, "saldo.zip");
            await new ImportService(source.ContextFactory, source.Clock).ExportAsync(zip, "test");
            Platform.ImportFileToPick = new PickedFile(zip, "saldo.zip");
            ImportViewModel? seen = null;
            Dialogs.OnShow = async shown =>
            {
                seen = Assert.IsType<ImportViewModel>(shown);
                Assert.True(seen.IsPreviewStep);
                Assert.True(seen.CanApplySettings);
                Assert.True(seen.ApplySettings); // the ledger is empty, so its settings are the file's
                await seen.ImportCommand.ExecuteAsync(null);
                return true;
            };
            var page = await PageAsync();
            var theme = Theme.Current;

            await page.ImportCommand.ExecuteAsync(null);

            Assert.Null(page.DataProblem);
            Assert.True(seen!.TookSettings);
            Assert.Equal(theme, Theme.Current); // the device's own (0.6.0): the file's Midnight isn't in it
            Assert.Equal("US$", Format.Settings.CurrencySymbol);
        }
        finally
        {
            Loc.SetLanguage("en");
            Format.SetLanguage("en");
            source.Dispose();
        }
    }

    [Fact]
    public async Task A_file_Saldo_cannot_read_says_so_on_the_card()
    {
        var path = Path.Combine(Db.TempDirectory, "nonsense.xlsx");
        await System.IO.File.WriteAllBytesAsync(path, [0x50, 0x4B, 0x03, 0x04, 1, 2, 3]);
        Platform.ImportFileToPick = new PickedFile(path, "nonsense.xlsx");
        var page = await PageAsync();

        await page.ImportCommand.ExecuteAsync(null);

        Assert.StartsWith("Saldo can't read that workbook.", page.DataProblem);
        Assert.Empty(Dialogs.Shown);
    }

    [Theory]
    [InlineData(0, "A")]
    [InlineData(25, "Z")]
    [InlineData(26, "AA")]
    [InlineData(27, "AB")]
    public void Columns_are_lettered_as_a_spreadsheet_letters_them(int index, string letter) =>
        Assert.Equal(letter, ImportViewModel.ColumnLetter(index));
}
