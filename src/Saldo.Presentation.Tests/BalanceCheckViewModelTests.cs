using Saldo.Core.Dtos;
using Saldo.Core.Enums;
using Saldo.Presentation.Tests.TestSupport;
using Saldo.Presentation.ViewModels;

namespace Saldo.Presentation.Tests;

/// <summary>
/// Balance checks on screen (0.5.0): the dialog (what Saldo counts, what the check changed, Undo),
/// the list (change, remove, Undo), the Ledger's line and hover, and the Emergency fund's card.
/// </summary>
public class BalanceCheckViewModelTests : ViewModelTest
{
    private static DateOnly June(int day) => new(2026, 6, day);

    /// <summary>€ 1.000 in on 1 June, € 100 out on the 5th and the 12th: Saldo counts € 900 for the 10th.</summary>
    private async Task AJuneAsync()
    {
        var salary = await CategoryAsync("Salary");
        var food = await CategoryAsync("Food");
        await EntryAsync(salary, 1_000m, EntryType.Income, June(1));
        await EntryAsync(food, 100m, date: June(5));
        await EntryAsync(food, 100m, date: June(12));
    }

    private BalanceCheckEditViewModel Dialog(DateOnly? date = null) => new(Db.BalanceChecks, Format, Clock, null, date);

    private static async Task CountedAsync(BalanceCheckEditViewModel dialog) =>
        await Until.TrueAsync(dialog, () => dialog.CountedText.Length > 0, "what Saldo counts");

    // ---- the dialog ---------------------------------------------------------------------------

    [Fact]
    public async Task The_dialog_says_what_Saldo_counts_and_how_the_figure_stands_against_it()
    {
        await AJuneAsync();
        var dialog = Dialog(June(10));
        await CountedAsync(dialog);

        Assert.Equal("Check your balance", dialog.Title);
        Assert.Equal($"Saldo counts {Format.FormatMoney(900m)} for {Format.FormatMediumDate(June(10))}.", dialog.CountedText);
        Assert.Equal(string.Empty, dialog.ReplaceText);

        dialog.Places[0].AmountText = "1020";
        Assert.Equal("= " + Format.FormatMoney(1_020m), dialog.Places[0].AmountPreview);
        Assert.Equal($"{Format.FormatMoney(120m)} more than Saldo counts.", dialog.DifferenceText);

        dialog.Places[0].AmountText = "900";
        Assert.Equal("The same as Saldo counts.", dialog.DifferenceText);

        dialog.Date = June(13);
        await Until.TrueAsync(dialog, () => dialog.CountedText.Contains(Format.FormatMoney(800m)), "the new day's count");
        Assert.Equal($"{Format.FormatMoney(100m)} more than Saldo counts.", dialog.DifferenceText);
    }

    [Fact]
    public async Task The_dialog_starts_on_today()
    {
        var dialog = Dialog();
        Assert.Equal(Today, dialog.Date);
        await CountedAsync(dialog);
    }

    [Fact]
    public async Task Saved_it_says_what_the_check_changed_and_undo_takes_it_back()
    {
        await AJuneAsync();
        var dialog = Dialog(June(10));
        await CountedAsync(dialog);
        dialog.Places[0].AmountText = "1020";

        await dialog.SaveCommand.ExecuteAsync(null);

        Assert.True(dialog.IsSaved);
        Assert.False(dialog.IsEditingForm);
        Assert.Equal(
            $"Saldo counted {Format.FormatMoney(900m)} for {Format.FormatMediumDate(June(10))}; your check says {Format.FormatMoney(1_020m)} ({Format.FormatSignedMoney(120m)}).",
            dialog.ResultText);
        Assert.Contains("usually means an entry is missing", dialog.ResultHint);
        Assert.Single(await Db.BalanceChecks.GetAllAsync());

        await dialog.UndoCommand.ExecuteAsync(null);
        Assert.False(dialog.IsSaved);
        Assert.Equal("1020", dialog.Places[0].AmountText);
        Assert.Empty(await Db.BalanceChecks.GetAllAsync());
    }

    [Fact]
    public async Task On_a_day_with_a_check_it_says_it_replaces_it_and_undo_puts_it_back()
    {
        await AJuneAsync();
        await Db.BalanceChecks.SaveAsync(950m, June(10));
        var dialog = Dialog(June(10));
        await Until.TrueAsync(dialog, () => dialog.ReplaceText.Length > 0, "the note on the check there");

        Assert.Equal($"You have a check on this day already ({Format.FormatMoney(950m)}): saving replaces it.", dialog.ReplaceText);
        dialog.Places[0].AmountText = "1000";
        await dialog.SaveCommand.ExecuteAsync(null);
        Assert.EndsWith($"It replaces your check of {Format.FormatMoney(950m)} on that day.", dialog.ResultText);
        Assert.Equal(1_000m, Assert.Single(await Db.BalanceChecks.GetAllAsync()).Amount);

        await dialog.UndoCommand.ExecuteAsync(null);
        Assert.Equal(950m, Assert.Single(await Db.BalanceChecks.GetAllAsync()).Amount);
    }

    [Fact]
    public async Task What_cannot_be_used_is_said_and_nothing_is_saved()
    {
        await AJuneAsync();
        var dialog = Dialog(June(10));
        await CountedAsync(dialog);

        dialog.Places[0].AmountText = "lots";
        await dialog.SaveCommand.ExecuteAsync(null);
        Assert.True(dialog.Places[0].AmountInvalid);
        Assert.NotNull(dialog.ErrorMessage);

        dialog.Places[0].AmountText = "10";
        dialog.Date = Today.AddDays(1);
        await dialog.SaveCommand.ExecuteAsync(null);
        Assert.Equal("A balance check can't be dated after today.", dialog.ErrorMessage);
        Assert.False(dialog.IsSaved);
        Assert.Empty(await Db.BalanceChecks.GetAllAsync());
    }

    [Fact]
    public async Task Opened_from_a_page_it_tells_every_page_when_a_check_was_kept()
    {
        await AJuneAsync();
        var ledger = new LedgerViewModel(Db.Entries, Db.Categories, Db.Analytics, Db.StartingBalance, Db.BalanceChecks, Dialogs, Db.Settings, Format, Clock);
        await ledger.ActivateAsync();
        Assert.False(ledger.HasBalanceChecks);

        Dialogs.OnShow = async shown =>
        {
            var dialog = Assert.IsType<BalanceCheckEditViewModel>(shown);
            await CountedAsync(dialog);
            dialog.Places[0].AmountText = "2000";
            await dialog.SaveCommand.ExecuteAsync(null);
            return true;
        };
        await ledger.CheckBalanceCommand.ExecuteAsync(null);

        await Until.TrueAsync(ledger, () => ledger.HasBalanceChecks && !ledger.IsLoading, "the Ledger to reload");
        Assert.Equal(
            $"Last balance check: {Format.FormatMoney(2_000m)} on {Format.FormatMediumDate(Today)} ({Format.FormatSignedMoney(1_200m)} against Saldo's count).",
            ledger.BalanceCheckText);
        Assert.Equal(Format.FormatMoney(2_000m), ledger.CurveEnd);
    }

    // ---- the list -----------------------------------------------------------------------------

    [Fact]
    public async Task The_list_shows_each_check_and_removes_one_with_undo()
    {
        await AJuneAsync();
        await Db.BalanceChecks.SaveAsync(900m, June(10));
        await Db.BalanceChecks.SaveAsync(850m, June(13));
        var list = new BalanceChecksViewModel(Db.BalanceChecks, Dialogs, Format, Clock);
        await list.LoadAsync();

        Assert.True(list.HasChecks);
        Assert.Equal(
            [(Format.FormatMediumDate(June(13)), Format.FormatMoney(850m), $"{Format.FormatSignedMoney(50m)} against Saldo's count"),
             (Format.FormatMediumDate(June(10)), Format.FormatMoney(900m), "as Saldo counted")],
            list.Checks.Select(c => (c.Date, c.Amount, c.Moved)));

        await list.RemoveCommand.ExecuteAsync(list.Checks[0]);
        Assert.Single(list.Checks);
        Assert.True(list.ShowUndo);
        Assert.Equal($"Balance check of {Format.FormatMediumDate(June(13))} removed.", list.UndoMessage);

        await list.UndoRemoveCommand.ExecuteAsync(null);
        Assert.Equal(2, list.Checks.Count);
        Assert.False(list.ShowUndo);
    }

    [Fact]
    public async Task The_list_changes_a_check_through_the_dialog()
    {
        await AJuneAsync();
        await Db.BalanceChecks.SaveAsync(900m, June(10));
        var list = new BalanceChecksViewModel(Db.BalanceChecks, Dialogs, Format, Clock);
        await list.LoadAsync();

        Dialogs.OnShow = async shown =>
        {
            var dialog = Assert.IsType<BalanceCheckEditViewModel>(shown);
            Assert.Equal("Change balance check", dialog.Title);
            Assert.Equal(June(10), dialog.Date);
            await CountedAsync(dialog);
            Assert.Equal(string.Empty, dialog.ReplaceText); // its own day is not another check's
            dialog.Places[0].AmountText = "975";
            await dialog.SaveCommand.ExecuteAsync(null);
            return true;
        };
        await list.ChangeCommand.ExecuteAsync(list.Checks[0]);

        Assert.Equal(Format.FormatMoney(975m), Assert.Single(list.Checks).Amount);
    }

    // ---- the Ledger's line --------------------------------------------------------------------

    [Fact]
    public async Task The_line_jumps_on_a_checks_day_and_the_hover_says_so()
    {
        await AJuneAsync();
        await Db.BalanceChecks.SaveAsync(1_020m, June(10));
        var ledger = new LedgerViewModel(Db.Entries, Db.Categories, Db.Analytics, Db.StartingBalance, Db.BalanceChecks, Dialogs, Db.Settings, Format, Clock);
        await ledger.ActivateAsync();

        Assert.True(ledger.HasBalanceChecks);
        var jump = ledger.Curve.Where(p => p.Date == June(10)).ToList();
        Assert.Equal([900m, 1_020m], jump.Select(p => p.Balance));
        Assert.True(jump[0].BeforeCheck);
        Assert.NotNull(jump[1].Check);
        Assert.Equal(jump[0].X, jump[1].X);
        Assert.Equal(Format.FormatMoney(920m), ledger.CurveEnd);

        var hover = ledger.HoverAt(jump[0].X);
        Assert.NotNull(hover);
        Assert.Equal(Format.FormatMoney(1_020m), hover.Balance);
        Assert.Equal($"Balance check: {Format.FormatSignedMoney(120m)} (Saldo counted {Format.FormatMoney(900m)})", hover.Note);

        var elsewhere = ledger.HoverAt(ledger.Curve.Single(p => p.Date == June(5)).X);
        Assert.Null(elsewhere!.Note);
    }

    [Fact]
    public async Task Lifetime_begins_at_a_check_before_every_entry()
    {
        await AJuneAsync();
        await Db.BalanceChecks.SaveAsync(5_000m, new DateOnly(2026, 5, 20));
        var ledger = new LedgerViewModel(Db.Entries, Db.Categories, Db.Analytics, Db.StartingBalance, Db.BalanceChecks, Dialogs, Db.Settings, Format, Clock);
        await ledger.ActivateAsync();
        ledger.SelectPresetCommand.Execute(DateRangePreset.Lifetime);
        await Until.TrueAsync(ledger, () => !ledger.IsLoading && ledger.Preset == DateRangePreset.Lifetime, "Lifetime to load");

        Assert.Equal(new DateOnly(2026, 5, 20), ledger.Curve.First(p => p.Check is not null).Date);
        Assert.Equal(Format.FormatMediumDate(new DateOnly(2026, 5, 20)), ledger.CurveStartDate);
        Assert.Equal(Format.FormatMoney(5_800m), ledger.CurveEnd);
    }

    [Fact]
    public async Task Lifetime_begins_at_the_first_check_when_entries_come_before_it()
    {
        // feedback-2026-11-27: "Lifetime shows a spike in the beginning. I want it to start at the
        // initial balance check." Without a starting balance, the entries before the first check
        // were counted from a zero that never was.
        await AJuneAsync();
        await Db.BalanceChecks.SaveAsync(5_000m, June(10));
        var ledger = new LedgerViewModel(Db.Entries, Db.Categories, Db.Analytics, Db.StartingBalance, Db.BalanceChecks, Dialogs, Db.Settings, Format, Clock);
        await ledger.ActivateAsync();
        ledger.SelectPresetCommand.Execute(DateRangePreset.Lifetime);
        await Until.TrueAsync(ledger, () => !ledger.IsLoading && ledger.Preset == DateRangePreset.Lifetime, "Lifetime to load");

        Assert.Equal((0.0, June(10), 5_000m), (ledger.Curve[0].X, ledger.Curve[0].Date, ledger.Curve[0].Balance));
        Assert.NotNull(ledger.Curve[0].Check);
        Assert.DoesNotContain(ledger.Curve, p => p.BeforeCheck || p.Balance < 4_900m);
        Assert.Equal(Format.FormatMediumDate(June(10)), ledger.CurveStartDate);
        Assert.Equal(Format.FormatMoney(4_900m), ledger.CurveEnd);
        Assert.Contains("the line starts at your first balance check", ledger.RangeText);

        // The table still lists every entry.
        Assert.Equal(3, ledger.Entries.Count);
    }

    [Fact]
    public async Task Lifetime_begins_at_a_starting_balance_dated_after_the_first_entry()
    {
        // History entered from before the day Saldo was set up: the line used to rise from zero on
        // the 1st and leap on the starting balance's day (feedback-2026-11-27, the spike).
        await AJuneAsync();
        await Db.StartingBalance.SetAsync(5_000m, June(8));
        await Db.BalanceChecks.SaveAsync(6_000m, June(10));
        var ledger = new LedgerViewModel(Db.Entries, Db.Categories, Db.Analytics, Db.StartingBalance, Db.BalanceChecks, Dialogs, Db.Settings, Format, Clock);
        await ledger.ActivateAsync();
        ledger.SelectPresetCommand.Execute(DateRangePreset.Lifetime);
        await Until.TrueAsync(ledger, () => !ledger.IsLoading && ledger.Preset == DateRangePreset.Lifetime, "Lifetime to load");

        // It begins at that day's total, the entries before it included, and still jumps at the check.
        Assert.Equal((0.0, June(8), 5_900m), (ledger.Curve[0].X, ledger.Curve[0].Date, ledger.Curve[0].Balance));
        Assert.DoesNotContain(ledger.Curve, p => p.Balance < 5_800m);
        Assert.Equal([5_900m, 6_000m], ledger.Curve.Where(p => p.Date == June(10)).Select(p => p.Balance));
        Assert.Equal(Format.FormatMediumDate(June(8)), ledger.CurveStartDate);
        Assert.Contains("the line starts at your starting balance", ledger.RangeText);

        // The table still lists every entry.
        Assert.Equal(3, ledger.Entries.Count);
    }

    [Fact]
    public async Task Lifetime_with_a_starting_balance_on_the_first_entrys_day_begins_there_as_before()
    {
        await AJuneAsync();
        await Db.StartingBalance.SetAsync(5_000m, June(1));
        var ledger = new LedgerViewModel(Db.Entries, Db.Categories, Db.Analytics, Db.StartingBalance, Db.BalanceChecks, Dialogs, Db.Settings, Format, Clock);
        await ledger.ActivateAsync();
        ledger.SelectPresetCommand.Execute(DateRangePreset.Lifetime);
        await Until.TrueAsync(ledger, () => !ledger.IsLoading && ledger.Preset == DateRangePreset.Lifetime, "Lifetime to load");

        Assert.Equal([5_000m, 6_000m], ledger.Curve.Where(p => p.Date == June(1)).Select(p => p.Balance));
        Assert.DoesNotContain(ledger.Curve, p => p.Balance == 0m);
        Assert.DoesNotContain("the line starts", ledger.RangeText);
    }

    [Fact]
    public async Task A_check_on_the_first_entrys_day_begins_the_line_without_a_spike()
    {
        await AJuneAsync();
        await Db.BalanceChecks.SaveAsync(5_000m, June(1));
        var ledger = new LedgerViewModel(Db.Entries, Db.Categories, Db.Analytics, Db.StartingBalance, Db.BalanceChecks, Dialogs, Db.Settings, Format, Clock);
        await ledger.ActivateAsync();
        ledger.SelectPresetCommand.Execute(DateRangePreset.Lifetime);
        await Until.TrueAsync(ledger, () => !ledger.IsLoading && ledger.Preset == DateRangePreset.Lifetime, "Lifetime to load");

        Assert.Equal((June(1), 5_000m), (ledger.Curve[0].Date, ledger.Curve[0].Balance));
        Assert.DoesNotContain(ledger.Curve, p => p.Balance == 0m || p.BeforeCheck);
    }

    [Fact]
    public async Task A_check_later_in_the_month_still_jumps_from_what_Saldo_counted()
    {
        // Only where the line begins changes: a later check is still a jump on its day.
        await AJuneAsync();
        await Db.BalanceChecks.SaveAsync(800m, June(1));
        await Db.BalanceChecks.SaveAsync(1_020m, June(10));
        var ledger = new LedgerViewModel(Db.Entries, Db.Categories, Db.Analytics, Db.StartingBalance, Db.BalanceChecks, Dialogs, Db.Settings, Format, Clock);
        await ledger.ActivateAsync();
        ledger.SelectPresetCommand.Execute(DateRangePreset.Lifetime);
        await Until.TrueAsync(ledger, () => !ledger.IsLoading && ledger.Preset == DateRangePreset.Lifetime, "Lifetime to load");

        Assert.Equal(800m, ledger.Curve[0].Balance);
        Assert.Equal([700m, 1_020m], ledger.Curve.Where(p => p.Date == June(10)).Select(p => p.Balance));
    }

    // ---- the Emergency fund -------------------------------------------------------------------

    [Fact]
    public async Task The_funds_card_counts_from_the_check_names_it_and_offers_another()
    {
        await AJuneAsync();
        var page = new EmergencyFundViewModel(Db.EmergencyFund, Db.StartingBalance, Db.BalanceChecks, Dialogs, Format, Clock);
        await page.ActivateAsync();
        Assert.True(page.OffersStartingBalance);

        await Db.BalanceChecks.SaveAsync(6_000m, June(10));
        Announce(Messages.DataKind.Entries);
        await Until.TrueAsync(page, () => page.SavedText == Format.FormatMoney(5_900m), "the guess from the check");

        Assert.Equal(
            $"A guess: your balance check of {Format.FormatMoney(6_000m)} on {Format.FormatDate(June(10))}, plus what came in minus what went out in your Ledger since. It is only as good as your Ledger is complete.",
            page.SavedNote);
        Assert.False(page.OffersStartingBalance);

        Dialogs.OnShow = shown =>
        {
            var dialog = Assert.IsType<BalanceCheckEditViewModel>(shown);
            Assert.Equal(Today, dialog.Date);
            return Task.FromResult(false);
        };
        await page.CheckBalanceCommand.ExecuteAsync(null);
        Assert.Single(Dialogs.Shown);
    }

    // ---- several places -----------------------------------------------------------------------

    private readonly Saldo.Core.Tests.TestSupport.FakeRates _rates = new();

    private BalanceCheckEditViewModel PlacesDialog() => new(Db.BalanceChecks, Format, Clock, null, June(10), _rates);

    private static async Task FillAsync(SavingsPlaceViewModel place, string name, string amount, string? currency = null)
    {
        (place.Name, place.AmountText) = (name, amount);
        if (currency is not null)
        {
            place.Currency.CurrencyCode = currency;
            await place.Currency.Ready;
        }
    }

    [Fact]
    public async Task Places_in_other_currencies_add_up_in_the_main_one_and_are_remembered()
    {
        await AJuneAsync();
        var dialog = PlacesDialog();
        await CountedAsync(dialog);
        Assert.False(dialog.Places[0].ShowsName);

        dialog.AddPlaceCommand.Execute(null);
        Assert.All(dialog.Places, p => Assert.True(p.ShowsName && p.CanRemove));
        Assert.Equal("–", dialog.TotalText);
        await FillAsync(dialog.Places[0], "Bank", "1000");
        await FillAsync(dialog.Places[1], "Pocket", "40", "GBP");
        Assert.Equal(Format.FormatMoney(1_046m), dialog.TotalText);
        Assert.Equal($"{Format.FormatMoney(146m)} more than Saldo counts.", dialog.DifferenceText);
        await dialog.SaveCommand.ExecuteAsync(null);
        Assert.True(dialog.IsSaved, dialog.ErrorMessage);

        var list = new BalanceChecksViewModel(Db.BalanceChecks, Dialogs, Format, Clock, _rates);
        await list.LoadAsync();
        Assert.Equal($"Bank {Format.FormatMoney(1_000m)}\nPocket {Format.FormatMoneyIn(40m, "GBP")} ({Format.FormatMoney(46m)})", list.Checks[0].Places);

        // The next one starts from them, at its own day's rate.
        _rates.OnDay[("GBP", Today)] = 1.2m;
        Dialogs.OnShow = async shown =>
        {
            var next = Assert.IsType<BalanceCheckEditViewModel>(shown);
            await next.Places[1].Currency.Ready;
            Assert.Equal(["Bank", "Pocket"], next.Places.Select(p => p.Name));
            Assert.Equal(Format.FormatMoney(1_048m), next.TotalText);
            return false;
        };
        await list.AddCommand.ExecuteAsync(null);

        // Changing the old one keeps the rate it was saved with.
        Dialogs.OnShow = async shown =>
        {
            var edit = Assert.IsType<BalanceCheckEditViewModel>(shown);
            await edit.Places[1].Currency.Ready;
            Assert.Equal(Format.FormatMoney(1_046m), edit.TotalText);
            return false;
        };
        await list.ChangeCommand.ExecuteAsync(list.Checks[0]);
        Assert.Equal(2, Dialogs.Shown.Count);
    }

    [Fact]
    public async Task A_place_without_a_name_or_a_rate_is_said_and_nothing_is_saved()
    {
        var dialog = PlacesDialog();
        dialog.AddPlaceCommand.Execute(null);
        await FillAsync(dialog.Places[0], "Bank", "1000");
        await FillAsync(dialog.Places[1], string.Empty, "40");
        await dialog.SaveCommand.ExecuteAsync(null);
        Assert.True(dialog.Places[1].NameInvalid);

        _rates.Offline = true;
        await FillAsync(dialog.Places[1], "Pocket", "40", "GBP");
        await dialog.SaveCommand.ExecuteAsync(null);
        Assert.True(dialog.Places[1].Currency.RateInvalid);
        Assert.False(dialog.IsSaved);
        Assert.Empty(await Db.BalanceChecks.GetAllAsync());

        dialog.Places[1].RemoveCommand.Execute(null);
        await dialog.SaveCommand.ExecuteAsync(null);
        Assert.Equal("Bank", Assert.Single(Assert.Single(await Db.BalanceChecks.GetAllAsync()).Places).Name);
    }

    [Fact]
    public async Task The_fund_follows_todays_rates_and_says_what_they_did()
    {
        await AJuneAsync();
        await Db.BalanceChecks.SaveAsync(
            [new() { Name = "Bank", Amount = 6_000m }, new() { Name = "Pocket", Amount = 46m, OriginalAmount = 40m, OriginalCurrency = "GBP" }], June(10));
        _rates.OnDay[("GBP", Today)] = 1.265m;
        var page = new EmergencyFundViewModel(Db.EmergencyFund, Db.StartingBalance, Db.BalanceChecks, Dialogs, Format, Clock, _rates);
        await page.ActivateAsync();

        await Until.TrueAsync(page, () => page.SavedText == Format.FormatMoney(5_950.60m), "today's rates");
        Assert.EndsWith($"Exchange rates since then changed it by {Format.FormatSignedMoney(4.60m)}.", page.SavedNote);
    }
}
