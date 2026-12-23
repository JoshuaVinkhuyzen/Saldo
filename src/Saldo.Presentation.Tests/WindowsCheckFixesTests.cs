using System.Text.Json;
using System.Text.RegularExpressions;
using Saldo.Core.Dtos;
using Saldo.Core.Entities;
using Saldo.Core.Enums;
using Saldo.Core.Formatting;
using Saldo.Core.Services;
using Saldo.Presentation.Localization;
using Saldo.Presentation.Services;
using Saldo.Presentation.Startup;
using Saldo.Presentation.Tests.TestSupport;
using Saldo.Presentation.ViewModels;

namespace Saldo.Presentation.Tests;

/// <summary>
/// What the Windows check of 0.3.0 found (2026-11-20), fixed in 0.4.0. Each test names its item
/// in docs/feedback-2026-11-20.md.
/// </summary>
public sealed class WindowsCheckFixesTests : ViewModelTest
{
    private async Task<Category> DebtCategoryAsync() =>
        (await Db.Categories.EnsureFixedCategoriesAsync()).Single(c => c.PortfolioCategory == PortfolioCategory.Debt);

    private async Task<DebtViewModel> DebtPageAsync()
    {
        await Db.Categories.EnsureFixedCategoriesAsync();
        var page = new DebtViewModel(Db.Debts, Db.Categories, Dialogs, Format, Clock);
        await page.ActivateAsync();
        return page;
    }

    /// <summary>An entry in Debt with no debt, as 0.2.0 left them: the services refuse to make one now.</summary>
    private async Task UnassignedDebtEntryAsync(Category debt, DateOnly date)
    {
        await using var context = await Db.ContextFactory.CreateDbContextAsync();
        context.Entries.Add(new Entry { Date = date, Amount = 150m, Type = EntryType.Expense, CategoryId = debt.Id, Description = "Loan" });
        await context.SaveChangesAsync();
    }

    // ---- W-H3 and W-L6: the line about Debt entries with no debt ------------------------------------

    [Fact]
    public async Task WH3_TheUnassignedLine_ShowsWithNoDebts_AndNamesTheCategoryAsItIsCalled()
    {
        var debt = await DebtCategoryAsync();
        await Db.Categories.UpdateCategoryAsync(debt.Id, "Loans");
        await UnassignedDebtEntryAsync(debt, new DateOnly(2025, 3, 1));
        await UnassignedDebtEntryAsync(debt, new DateOnly(2025, 4, 1));

        var page = await DebtPageAsync();

        Assert.False(page.HasDebts);
        Assert.Equal(
            "2 entries in Loans have no debt chosen, so they are counted nowhere here. Open them in the Ledger and choose the debt.",
            page.UnassignedNote);
    }

    [Fact]
    public async Task WH3_OpeningThem_AsksForTheLedger_OnDebtWithNoDebt_WhateverTheDate()
    {
        var debt = await DebtCategoryAsync();
        await UnassignedDebtEntryAsync(debt, new DateOnly(2019, 3, 1));
        var page = await DebtPageAsync();
        DrillDownRequest? asked = null;
        page.DrillDownRequested += (_, request) => asked = request;

        page.OpenUnassignedCommand.Execute(null);

        Assert.NotNull(asked);
        Assert.Equal(debt.Id, asked.CategoryId);
        Assert.Null(asked.SubcategoryId);
        Assert.True(asked.WithoutSubcategory);
        Assert.True(asked.From <= new DateOnly(2019, 3, 1));
        Assert.True(asked.To >= Today);
    }

    [Fact]
    public async Task WH3_TheLedger_ShowsOnlyThoseEntries()
    {
        var debt = await DebtCategoryAsync();
        var car = await Db.Debts.AddDebtAsync("Car loan", 5000m, new DateOnly(2026, 1, 1), null);
        await UnassignedDebtEntryAsync(debt, new DateOnly(2025, 3, 1));
        await EntryAsync(debt, 200m, date: new DateOnly(2026, 2, 1), subcategory: car);
        var page = await DebtPageAsync();
        var ledger = new LedgerViewModel(Db.Entries, Db.Categories, Db.Analytics, Db.StartingBalance, Db.BalanceChecks, Dialogs, Db.Settings, Format, Clock);
        page.DrillDownRequested += (_, request) => ledger.PrepareDrillDown(request);

        page.OpenUnassignedCommand.Execute(null);
        await ledger.ActivateAsync();

        var row = Assert.Single(ledger.Entries);
        Assert.Equal(new DateOnly(2025, 3, 1), row.Date);
    }

    // ---- W-L4: one per day, and saying when one is replaced ---------------------------------------

    [Fact]
    public async Task WL4_ABalanceUpdateOnADayThatHasOne_SaysItReplacedIt()
    {
        await DebtCategoryAsync();
        var car = await Db.Debts.AddDebtAsync("Car loan", 5000m, new DateOnly(2026, 1, 1), null);
        var page = await DebtPageAsync();
        Dialogs.OnShow = async dialog =>
        {
            var balance = (DebtBalanceEditViewModel)dialog;
            balance.SelectedDebt = balance.Debts.Single(d => d.Id == car.Id);
            balance.Date = new DateOnly(2026, 1, 1);
            balance.OwedText = "4.800";
            await balance.SaveCommand.ExecuteAsync(null);
            return balance.ErrorMessage is null;
        };

        await page.AddBalanceCommand.ExecuteAsync(null);

        Assert.StartsWith("Balance update replaced the one on that day: ", page.UndoMessage, StringComparison.Ordinal);
        Assert.Single(page.Balances);
    }

    [Fact]
    public async Task WL4_AValuationOnADayThatHasOne_SaysItReplacedIt()
    {
        var investment = await InvestmentCategoryAsync();
        var broker = await SubcategoryAsync(investment, "Broker");
        await EntryAsync(investment, 1000m, date: new DateOnly(2026, 1, 5), subcategory: broker);
        await Db.Investments.AddValuationAsync(investment.Id, broker.Id, new DateOnly(2026, 3, 1), 1100m);
        var page = new InvestmentViewModel(Db.Investments, Db.Categories, Db.Settings, Dialogs, Format, Clock);
        await page.ActivateAsync();
        Dialogs.OnShow = async dialog =>
        {
            var valuation = (ValuationEditViewModel)dialog;
            valuation.SelectedHolding = valuation.Holdings.Single(h => h.SubcategoryId == broker.Id);
            valuation.Date = new DateOnly(2026, 3, 1);
            valuation.ValueText = "1.200";
            await valuation.SaveCommand.ExecuteAsync(null);
            return valuation.ErrorMessage is null;
        };

        await page.AddValuationCommand.ExecuteAsync(null);

        Assert.StartsWith("Valuation replaced the one on that day: ", page.UndoMessage, StringComparison.Ordinal);
        Assert.Single(page.Valuations);
    }

    // ---- W-L5: nothing before a debt began ----------------------------------------------------

    [Fact]
    public async Task WL5_ABalanceUpdateBeforeTheDebtBegan_IsRefused_BeforeAnyQuestion()
    {
        await DebtCategoryAsync();
        var card = await Db.Debts.AddDebtAsync("Credit card", 1000m, new DateOnly(2026, 6, 1), null);
        var dialog = new DebtBalanceEditViewModel(Db.Debts, Dialogs, Format, Clock, [new DebtOption(card.Id, card.Name)], card.Id)
        {
            Date = new DateOnly(2026, 5, 31),
            OwedText = "0",
        };
        Dialogs.ConfirmAnswer = true;

        await dialog.SaveCommand.ExecuteAsync(null);

        Assert.NotNull(dialog.ErrorMessage);
        Assert.Contains("starts with its first balance update", dialog.ErrorMessage);
        Assert.Empty(Dialogs.Questions);
        Assert.Single(await Db.Debts.GetBalancesAsync(card.Id));
    }

    // ---- polish: Add debt ------------------------------------------------------------------------

    [Fact]
    public async Task AddDebt_DoesNotSuggestANameAlreadyInUse_AndShowsTheNewDebt()
    {
        await DebtCategoryAsync();
        await Db.Debts.AddDebtAsync("Car loan", 5000m, new DateOnly(2026, 1, 1), null);
        var page = await DebtPageAsync();
        DebtEditViewModel? shown = null;
        Dialogs.OnShow = async dialog =>
        {
            shown = (DebtEditViewModel)dialog;
            shown.Name = "Mortgage";
            shown.OwedText = "200.000";
            await shown.SaveCommand.ExecuteAsync(null);
            return shown.ErrorMessage is null;
        };

        await page.AddDebtCommand.ExecuteAsync(null);
        await Until.TrueAsync(page, () => page.Scopes.Count == 3, "the new debt listed");

        Assert.NotNull(shown);
        Assert.DoesNotContain("Car loan", shown.Suggestions);
        Assert.Contains("Mortgage", shown.Suggestions);
        Assert.Equal("Mortgage", page.Scopes.Single(s => s.IsSelected).Label);
    }

    // ---- W-L7: a debt's balance updates are not valuations -------------------------------------

    [Fact]
    public void WL7_ADebtsDatedFigures_AreCalledBalanceUpdates()
    {
        Assert.Equal("3 entries, 2 balance updates", CategoryRowViewModel.Usage(3, 2, isDebt: true));
        Assert.Equal("3 entries, 2 valuations", CategoryRowViewModel.Usage(3, 2));
        Assert.Equal("1 balance update", CategoryRowViewModel.Usage(0, 1, isDebt: true));
    }

    // ---- W-M5: a starting balance inside the period -------------------------------------------

    [Fact]
    public async Task WM5_AStartingBalanceAlone_IsDrawnLevelFromItsDate_NotFromZero()
    {
        await Db.StartingBalance.SetAsync(2500m, Today.AddDays(-5));
        var ledger = new LedgerViewModel(Db.Entries, Db.Categories, Db.Analytics, Db.StartingBalance, Db.BalanceChecks, Dialogs, Db.Settings, Format, Clock);
        await ledger.ActivateAsync();

        Assert.True(ledger.HasCurve);
        Assert.All(ledger.Curve, p => Assert.Equal(2500m, p.Balance));
        Assert.Equal(Today.AddDays(-5), ledger.Curve[0].Date);
        Assert.Equal(Today, ledger.Curve[^1].Date);
    }

    [Fact]
    public async Task WM5_AStartingBalanceDatedToday_IsADot()
    {
        await Db.StartingBalance.SetAsync(2500m, Today);
        var ledger = new LedgerViewModel(Db.Entries, Db.Categories, Db.Analytics, Db.StartingBalance, Db.BalanceChecks, Dialogs, Db.Settings, Format, Clock);
        await ledger.ActivateAsync();

        Assert.Equal(2, ledger.Curve.Count);
        Assert.All(ledger.Curve, p => Assert.Equal((Today, 2500m), (p.Date, p.Balance)));
    }

    [Fact]
    public async Task WM5_EntriesBeforeTheStartingBalance_StillStartTheLineAtTheLeftEdge()
    {
        var food = await CategoryAsync("Food");
        await EntryAsync(food, 40m, date: Today.AddDays(-10));
        await Db.StartingBalance.SetAsync(2500m, Today.AddDays(-5));
        var ledger = new LedgerViewModel(Db.Entries, Db.Categories, Db.Analytics, Db.StartingBalance, Db.BalanceChecks, Dialogs, Db.Settings, Format, Clock);
        await ledger.ActivateAsync();

        Assert.Equal(0, ledger.Curve[0].X);
    }

    [Fact]
    public async Task AStartingBalanceOnTheFirstEntrysDay_BeginsTheLine_NotZero()
    {
        // 0.6.1: Lifetime begins on the first entry's day, so a starting balance dated then was
        // drawn rising from zero at the left edge.
        var food = await CategoryAsync("Food");
        await EntryAsync(food, 40m, date: Today.AddDays(-10));
        await EntryAsync(food, 60m, date: Today.AddDays(-3));
        await Db.StartingBalance.SetAsync(2500m, Today.AddDays(-10));
        var ledger = new LedgerViewModel(Db.Entries, Db.Categories, Db.Analytics, Db.StartingBalance, Db.BalanceChecks, Dialogs, Db.Settings, Format, Clock);
        await ledger.ActivateAsync();

        foreach (var preset in new[] { DateRangePreset.Lifetime, DateRangePreset.Month })
        {
            ledger.SelectPresetCommand.Execute(preset);
            await Until.TrueAsync(ledger, () => !ledger.IsLoading && ledger.Preset == preset, $"{preset} to load");

            // It begins at the starting balance itself, then that day's entry takes it to the day's close.
            Assert.Equal((Today.AddDays(-10), 2500m), (ledger.Curve[0].Date, ledger.Curve[0].Balance));
            Assert.True(ledger.Curve[0].StartsLine);
            Assert.Equal((Today.AddDays(-10), 2460m), (ledger.Curve[1].Date, ledger.Curve[1].Balance));
            Assert.DoesNotContain(ledger.Curve, p => p.Balance == 0m);

            // The hover on that day tells the day's close.
            Assert.Equal(Format.FormatMoney(2460m), ledger.HoverAt(ledger.Curve[0].X)!.Balance);
        }
    }

    [Fact]
    public async Task AStartingBalanceOnTheFirstDayOfThePeriod_BeginsTheLine()
    {
        var food = await CategoryAsync("Food");
        await EntryAsync(food, 40m, date: Today.AddDays(-3));
        await Db.StartingBalance.SetAsync(2500m, Today.AddDays(-6));
        var ledger = new LedgerViewModel(Db.Entries, Db.Categories, Db.Analytics, Db.StartingBalance, Db.BalanceChecks, Dialogs, Db.Settings, Format, Clock);
        await ledger.ActivateAsync();
        ledger.SelectPresetCommand.Execute(DateRangePreset.Week);
        await Until.TrueAsync(ledger, () => !ledger.IsLoading && ledger.Preset == DateRangePreset.Week, "Week to load");

        Assert.Equal((0.0, 2500m), (ledger.Curve[0].X, ledger.Curve[0].Balance));
        Assert.DoesNotContain(ledger.Curve, p => p.Balance == 0m);
    }

    // ---- W-M2: the recovery screen in the user's language and theme ---------------------------

    [Fact]
    public async Task WM2_TheStoredLanguageAndTheme_CanBeReadReadOnly()
    {
        await Db.Settings.SetAsync(SettingKeys.Language, "nl");
        await Db.Settings.SetAsync(SettingKeys.Theme, "Midnight");
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

        var stored = SaldoStartup.ReadStoredLook(Db.DatabaseFilePath);

        Assert.Equal("nl", stored[SettingKeys.Language]);
        Assert.Equal("Midnight", stored[SettingKeys.Theme]);
        Assert.Empty(SaldoStartup.ReadStoredLook(Path.Combine(Db.TempDirectory, "missing.db")));
    }

    // ---- W-M6: Dutch says je throughout ------------------------------------------------------

    [Fact]
    public void WM6_DutchNeverSaysU()
    {
        using var stream = typeof(Loc).Assembly.GetManifestResourceStream(
            typeof(Loc).Assembly.GetManifestResourceNames().Single(n => n.EndsWith("Strings.nl.json", StringComparison.Ordinal)))!;
        var strings = JsonSerializer.Deserialize<Dictionary<string, string>>(stream)!;

        var formal = strings.Values.Where(v => Regex.IsMatch(v, @"\b(u|uw)\b", RegexOptions.IgnoreCase)).ToList();

        Assert.Empty(formal);
    }

    // ---- W-L9: the setup's languages are one list -----------------------------------------------

    [Fact]
    public async Task WL9_TheSetupsLanguages_StayTheSameList_AsTheLanguageChanges()
    {
        Loc.SetLanguage("en");
        try
        {
            var guides = new Guides(Db.Settings);
            await guides.LoadAsync();
            var setup = new WelcomeViewModel(Db.Settings, new FormatSettingsService(Db.Settings), Format, Db.Categories, Db.StartingBalance, Theme, Clock, guides, new StartupState { IsFirstRun = true });
            var before = setup.Languages;

            setup.SelectedLanguage = Loc.Languages.Single(l => l.Tag == "nl");
            setup.SelectedLanguage = Loc.Languages.Single(l => l.Tag == "id");

            Assert.Same(before, setup.Languages);
            Assert.Equal("id", Loc.Current.Tag);
            Assert.Equal("id", setup.SelectedLanguage.Tag);
        }
        finally
        {
            Format.SetLanguage("en");
            Loc.SetLanguage("en");
        }
    }

    [Fact]
    public void GettingStarted_DescribesEveryStepOfTheSetup()
    {
        var setup = GuideChooserViewModel.Choices.Single(c => c.Title == "The first-time setup");

        Assert.Contains("what you have saved", setup.Description);
    }

    // ---- polish: the Lifetime span and the starting balance ---------------------------------

    [Fact]
    public async Task Lifetime_SaysWhyTheLineStartsEarlier_WhenTheStartingBalanceIsEarlier()
    {
        var food = await CategoryAsync("Food");
        await EntryAsync(food, 40m, date: new DateOnly(2024, 1, 1));
        await Db.StartingBalance.SetAsync(2500m, new DateOnly(2023, 12, 31));
        var ledger = new LedgerViewModel(Db.Entries, Db.Categories, Db.Analytics, Db.StartingBalance, Db.BalanceChecks, Dialogs, Db.Settings, Format, Clock);
        await ledger.ActivateAsync();

        ledger.SelectPresetCommand.Execute(DateRangePreset.Lifetime);
        await Until.TrueAsync(ledger, () => !ledger.IsLoading && ledger.RangeText.Contains("after a starting balance", StringComparison.Ordinal), "the lifetime span");

        Assert.Equal(
            $"All entries, from {Format.FormatMediumDate(new DateOnly(2024, 1, 1))} to {Format.FormatMediumDate(new DateOnly(2024, 1, 1))}, after a starting balance on {Format.FormatMediumDate(new DateOnly(2023, 12, 31))}",
            ledger.RangeText);
        Assert.Equal(Format.FormatMediumDate(new DateOnly(2023, 12, 31)), ledger.CurveStartDate);
    }
}
