using Saldo.Core.Dtos;
using Saldo.Core.Enums;
using Saldo.Core.Services;
using Saldo.Presentation.Localization;
using Saldo.Presentation.Services;
using Saldo.Presentation.Tests.TestSupport;
using Saldo.Presentation.ViewModels;

namespace Saldo.Presentation.Tests;

/// <summary>
/// The starting balance on screen: its dialog, the line by the Ledger's running total, the empty
/// Ledger, the Emergency fund's "What you have saved" card, and the setup's optional step.
/// </summary>
public class StartingBalanceViewModelTests : ViewModelTest
{
    private LedgerViewModel Ledger() =>
        new(Db.Entries, Db.Categories, Db.Analytics, Db.StartingBalance, Db.BalanceChecks, Dialogs, Db.Settings, Format, Clock);

    private async Task<LedgerViewModel> ShownLedgerAsync(DateRangePreset preset = DateRangePreset.Month)
    {
        var ledger = Ledger();
        await ledger.ActivateAsync();
        if (preset != DateRangePreset.Month)
        {
            ledger.SelectPresetCommand.Execute(preset);
            await Until.TrueAsync(ledger, () => !ledger.IsLoading && ledger.Preset == preset, "the period to load");
        }

        return ledger;
    }

    private async Task<EmergencyFundViewModel> FundPageAsync()
    {
        var page = new EmergencyFundViewModel(Db.EmergencyFund, Db.StartingBalance, Db.BalanceChecks, Dialogs, Format, Clock);
        await page.ActivateAsync();
        return page;
    }

    /// <summary>"The user" types into the starting balance dialog and saves.</summary>
    private void AnswerWith(string amount, DateOnly? date = null) => Dialogs.OnShow = async dialog =>
    {
        var edit = Assert.IsType<StartingBalanceEditViewModel>(dialog);
        var closed = false;
        edit.RequestClose += (_, done) => closed = done;
        edit.AmountText = amount;
        if (date is not null)
        {
            edit.Date = date;
        }

        await edit.SaveCommand.ExecuteAsync(null);
        return closed;
    };

    private async Task ASpringOfEntriesAsync()
    {
        var salary = await CategoryAsync("Salary");
        var food = await CategoryAsync("Food");
        await EntryAsync(salary, 2000m, EntryType.Income, new DateOnly(2026, 3, 1));
        await EntryAsync(food, 500m, date: new DateOnly(2026, 6, 5));
    }

    // ---- the dialog -----------------------------------------------------------------------------

    [Fact]
    public void TheDialog_ShowsWhatWasUnderstood()
    {
        var dialog = new StartingBalanceEditViewModel(Db.StartingBalance, Format, Clock, null, Today);

        Assert.Equal("Add starting balance", dialog.Title);
        Assert.False(dialog.IsEditing);
        Assert.Equal(Today, dialog.Date);

        dialog.AmountText = "4000.5";
        Assert.Equal("= " + Format.FormatMoney(4000.50m), dialog.AmountPreview);

        dialog.AmountText = "lots";
        Assert.Null(dialog.AmountPreview);
    }

    [Fact]
    public async Task TheDialog_RefusesWhatItCannotUse()
    {
        var dialog = new StartingBalanceEditViewModel(Db.StartingBalance, Format, Clock, null, Today);

        dialog.AmountText = "-5";
        await dialog.SaveCommand.ExecuteAsync(null);
        Assert.True(dialog.AmountInvalid);
        Assert.NotNull(dialog.ErrorMessage);

        dialog.AmountText = "100";
        dialog.Date = Today.AddDays(1);
        await dialog.SaveCommand.ExecuteAsync(null);
        Assert.Equal("A starting balance can't be dated after today.", dialog.ErrorMessage);

        Assert.Null(await Db.StartingBalance.GetAsync());
    }

    [Fact]
    public async Task TheDialog_OpensOnTheOneThereIs_AndCanRemoveIt()
    {
        await Db.StartingBalance.SetAsync(4000m, new DateOnly(2025, 12, 31));
        var existing = await Db.StartingBalance.GetAsync();

        var dialog = new StartingBalanceEditViewModel(Db.StartingBalance, Format, Clock, existing, Today);
        Assert.True(dialog.IsEditing);
        Assert.Equal("Change starting balance", dialog.Title);
        Assert.Equal(new DateOnly(2025, 12, 31), dialog.Date);
        Assert.Equal(Format.FormatAmountForEditing(4000m), dialog.AmountText);

        await dialog.RemoveCommand.ExecuteAsync(null);
        Assert.Null(await Db.StartingBalance.GetAsync());
    }

    // ---- the Ledger -----------------------------------------------------------------------------

    [Fact]
    public async Task WithoutOne_TheRunningTotalSaysItStartsFromZero_AndOffersOne()
    {
        await ASpringOfEntriesAsync();

        var ledger = await ShownLedgerAsync();

        Assert.False(ledger.HasStartingBalance);
        Assert.Equal("No starting balance: the line starts from zero.", ledger.StartingBalanceText);
        Assert.Equal("Add starting balance", ledger.StartingBalanceButtonText);
    }

    [Fact]
    public async Task AddingOne_FromTheRunningTotal_StartsTheLineFromIt()
    {
        await ASpringOfEntriesAsync();
        var ledger = await ShownLedgerAsync();

        // Offered the day before the first entry.
        StartingBalanceEditViewModel? shown = null;
        Dialogs.OnShow = async dialog =>
        {
            shown = Assert.IsType<StartingBalanceEditViewModel>(dialog);
            shown.AmountText = "4000";
            var closed = false;
            shown.RequestClose += (_, done) => closed = done;
            await shown.SaveCommand.ExecuteAsync(null);
            return closed;
        };
        await ledger.EditStartingBalanceCommand.ExecuteAsync(null);
        await Until.TrueAsync(ledger, () => ledger.HasStartingBalance && !ledger.IsLoading, "the Ledger to reload");

        Assert.Equal(new DateOnly(2026, 2, 28), shown!.Date);
        Assert.Equal($"Starts from {Format.FormatMoney(4000m)} on {Format.FormatDate(new DateOnly(2026, 2, 28))} (starting balance).", ledger.StartingBalanceText);
        Assert.Equal("Change", ledger.StartingBalanceButtonText);

        // June opens on 4.000 + 2.000, and ends 500 lower; Income, Expense and Left over don't move.
        Assert.Equal(6000m, ledger.Curve[0].Balance);
        Assert.Equal(Format.FormatMoney(5500m), ledger.CurveEnd);
        Assert.Equal(0m, ledger.TotalIncome);
        Assert.Equal(500m, ledger.TotalExpense);
        Assert.Equal(-500m, ledger.Net);
    }

    [Fact]
    public async Task Lifetime_StartsTheLine_OnTheStartingBalancesDate()
    {
        await ASpringOfEntriesAsync();
        await Db.StartingBalance.SetAsync(4000m, new DateOnly(2026, 1, 1));

        var ledger = await ShownLedgerAsync(DateRangePreset.Lifetime);

        // The span in words is still the entries'; the line begins at the starting balance.
        Assert.Contains(Format.FormatMediumDate(new DateOnly(2026, 3, 1)), ledger.RangeText);
        Assert.Equal(Format.FormatMediumDate(new DateOnly(2026, 1, 1)), ledger.CurveStartDate);
        Assert.Contains(ledger.Curve, p => p.Date == new DateOnly(2026, 1, 1) && p.Balance == 4000m);
        Assert.Equal(Format.FormatMoney(5500m), ledger.CurveEnd);
    }

    [Fact]
    public async Task AnEmptyLedger_OffersAStartingBalance_AndStaysEmptyWithOne()
    {
        var ledger = await ShownLedgerAsync();
        Assert.True(ledger.IsLedgerEmpty);
        Assert.True(ledger.OffersStartingBalance);

        AnswerWith("2500");
        await ledger.EditStartingBalanceCommand.ExecuteAsync(null);
        await Until.TrueAsync(ledger, () => ledger.HasStartingBalance && !ledger.IsLoading, "the Ledger to reload");

        // Still no entries: it still asks for a first one, but no longer for a starting balance.
        Assert.True(ledger.IsLedgerEmpty);
        Assert.False(ledger.OffersStartingBalance);
        Assert.True(ledger.HasCurve);
        Assert.Equal(Format.FormatMoney(2500m), ledger.CurveEnd);
    }

    [Fact]
    public async Task AnEmptyLedger_WithAStartingBalance_DrawsItInLifetime()
    {
        await Db.StartingBalance.SetAsync(2500m, Today.AddDays(-10));

        var ledger = await ShownLedgerAsync(DateRangePreset.Lifetime);

        Assert.True(ledger.IsLedgerEmpty);
        Assert.False(ledger.HasRange);
        Assert.True(ledger.HasCurve);
        Assert.Equal(Format.FormatMoney(2500m), ledger.CurveEnd);
    }

    [Fact]
    public async Task RemovingIt_PutsTheLineBack()
    {
        await ASpringOfEntriesAsync();
        await Db.StartingBalance.SetAsync(4000m, new DateOnly(2026, 2, 28));
        var ledger = await ShownLedgerAsync();
        Assert.Equal(Format.FormatMoney(5500m), ledger.CurveEnd);

        Dialogs.OnShow = async dialog =>
        {
            var edit = Assert.IsType<StartingBalanceEditViewModel>(dialog);
            var closed = false;
            edit.RequestClose += (_, done) => closed = done;
            await edit.RemoveCommand.ExecuteAsync(null);
            return closed;
        };
        await ledger.EditStartingBalanceCommand.ExecuteAsync(null);
        await Until.TrueAsync(ledger, () => !ledger.HasStartingBalance && !ledger.IsLoading, "the Ledger to reload");

        Assert.Equal(Format.FormatMoney(1500m), ledger.CurveEnd);
    }

    [Fact]
    public async Task ACancelledDialog_ChangesNothing()
    {
        await ASpringOfEntriesAsync();
        var ledger = await ShownLedgerAsync();

        await ledger.EditStartingBalanceCommand.ExecuteAsync(null);

        Assert.Single(Dialogs.Shown);
        Assert.Null(await Db.StartingBalance.GetAsync());
        Assert.False(ledger.HasStartingBalance);
    }

    // ---- the Emergency fund ---------------------------------------------------------------------

    [Fact]
    public async Task TheFund_WithoutOne_SaysWhatTheGuessLeavesOut_AndOffersOne()
    {
        await ASpringOfEntriesAsync();

        var page = await FundPageAsync();

        Assert.True(page.OffersStartingBalance);
        Assert.Contains("unless you add it as a starting balance", page.SavedNote);
    }

    [Fact]
    public async Task TheFund_NothingSaved_PointsToAStartingBalance()
    {
        var food = await CategoryAsync("Food");
        await EntryAsync(food, 800m, date: Today.AddMonths(-2));

        var page = await FundPageAsync();

        Assert.Equal(FundState.NothingSaved, page.SavedState);
        Assert.Contains("add it as a starting balance", page.SavedDetail);
        Assert.True(page.OffersStartingBalance);
    }

    [Fact]
    public async Task TheFund_AddsIt_AndSaysTheGuessStartsFromIt()
    {
        var food = await CategoryAsync("Food");
        await EntryAsync(food, 800m, date: Today.AddMonths(-2));
        var page = await FundPageAsync();

        AnswerWith("2000", Today.AddMonths(-3));
        await page.EditStartingBalanceCommand.ExecuteAsync(null);
        var note = $"A guess: your starting balance of {Format.FormatMoney(2000m)} on {Format.FormatDate(Today.AddMonths(-3))}, plus what came in minus what went out in your Ledger. It is only as good as your Ledger is complete.";
        await Until.TrueAsync(
            page,
            () => page.SavedState == FundState.Short && page.SavedText == Format.FormatMoney(1200m) && !page.OffersStartingBalance && page.SavedNote == note,
            "the fund to reload");

        Assert.Equal(Format.FormatMoney(1200m), page.SavedText);
        Assert.False(page.OffersStartingBalance);
        Assert.Equal(
            $"A guess: your starting balance of {Format.FormatMoney(2000m)} on {Format.FormatDate(Today.AddMonths(-3))}, plus what came in minus what went out in your Ledger. It is only as good as your Ledger is complete.",
            page.SavedNote);
    }

    [Fact]
    public async Task TheFund_ForAnEmptyLedger_WithAStartingBalance_ShowsTheFigure()
    {
        await Db.StartingBalance.SetAsync(3000m, Today);

        var page = await FundPageAsync();

        Assert.Equal(FundState.NoSpending, page.SavedState);
        Assert.True(page.HasSavedFigure);
        Assert.Equal(Format.FormatMoney(3000m), page.SavedText);
    }

    [Fact]
    public async Task TheFund_ForAnEmptyLedger_MentionsAStartingBalance()
    {
        var page = await FundPageAsync();

        Assert.Equal(FundState.NoEntries, page.SavedState);
        Assert.Contains("or a starting balance", page.SavedDetail);
        Assert.True(page.OffersStartingBalance);
    }

    // ---- the setup's optional step ------------------------------------------------------------

    private WelcomeViewModel Setup() =>
        new(Db.Settings, new FormatSettingsService(Db.Settings), Format, Db.Categories, Db.StartingBalance, Theme, Clock,
            new Guides(Db.Settings), new StartupState { IsFirstRun = true });

    [Fact]
    public async Task TheSetup_SkippedStep_LeavesNoStartingBalance()
    {
        Loc.SetLanguage("en");
        var setup = Setup();
        for (var i = 0; i < WelcomeViewModel.StepCount; i++)
        {
            setup.NextCommand.Execute(null);
        }

        await setup.FinishCommand.ExecuteAsync(null);

        Assert.Null(await Db.StartingBalance.GetAsync());
    }

    [Fact]
    public async Task TheSetup_SavesWhatIsSavedNow_AsTheStartingBalance_OnToday()
    {
        Loc.SetLanguage("en");
        var setup = Setup();
        await Until.TrueAsync(setup, () => setup.SavedDate == Today, "the setup to look for a starting balance");
        setup.Step = WelcomeViewModel.SavedStep;

        setup.SavedText = "4.000,50";
        Assert.Equal("= " + Format.FormatMoney(4000.50m), setup.SavedPreview);
        setup.NextCommand.Execute(null);
        Assert.Equal(WelcomeViewModel.SavedStep + 1, setup.Step);

        await setup.FinishCommand.ExecuteAsync(null);

        var stored = await Db.StartingBalance.GetAsync();
        Assert.NotNull(stored);
        Assert.Equal(4000.50m, stored.Amount);
        Assert.Equal(Today, stored.Date);
    }

    [Fact]
    public async Task TheSetup_WontGoOn_WithAnAmountItCannotUse()
    {
        Loc.SetLanguage("en");
        var setup = Setup();
        setup.Step = WelcomeViewModel.SavedStep;

        setup.SavedText = "a lot";
        setup.NextCommand.Execute(null);

        Assert.Equal(WelcomeViewModel.SavedStep, setup.Step);
        Assert.True(setup.SavedInvalid);
        Assert.NotNull(setup.SavedError);

        // Skipping the setup lets it go rather than trapping anyone.
        await setup.FinishCommand.ExecuteAsync(null);
        Assert.Null(await Db.StartingBalance.GetAsync());
    }

    [Fact]
    public async Task TheSetup_RunAgain_ShowsTheStartingBalanceThereIs()
    {
        await Db.StartingBalance.SetAsync(1234m, new DateOnly(2026, 1, 1));

        var setup = Setup();
        await Until.TrueAsync(setup, () => setup.SavedText.Length > 0, "the setup to look for a starting balance");

        Assert.Equal(Format.FormatAmountForEditing(1234m), setup.SavedText);
        Assert.Equal(new DateOnly(2026, 1, 1), setup.SavedDate);
    }
}
