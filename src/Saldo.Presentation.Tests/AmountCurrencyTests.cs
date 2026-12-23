using Microsoft.EntityFrameworkCore;
using Saldo.Core.Diagnostics;
using Saldo.Core.Entities;
using Saldo.Core.Enums;
using Saldo.Core.Formatting;
using Saldo.Core.Services;
using Saldo.Core.Tests.TestSupport;
using Saldo.Presentation.Messages;
using Saldo.Presentation.Services;
using Saldo.Presentation.Tests.TestSupport;
using Saldo.Presentation.ViewModels;

namespace Saldo.Presentation.Tests;

/// <summary>
/// Amounts in another currency on the screens: the picker and the rate in the entry and valuation
/// dialogs, the original under the amount in the Ledger, and the question when the main currency changes.
/// </summary>
public sealed class AmountCurrencyTests : ViewModelTest
{
    private readonly FakeRates _rates = new();

    private async Task<EntryEditViewModel> DialogAsync(Entry? toEdit = null)
    {
        var food = (await Db.Categories.GetActiveCategoriesAsync()).FirstOrDefault(c => c.Name == "Food") ?? await CategoryAsync("Food");
        var dialog = new EntryEditViewModel(Db.Entries, Db.Categories, Dialogs, Format, Clock, toEdit, _rates);
        await dialog.InitializeAsync();
        if (toEdit is null)
        {
            dialog.Date = Today;
            dialog.SelectedCategory = dialog.AvailableCategories.Single(c => c.Id == food.Id);
        }

        return dialog;
    }

    private static async Task PickAsync(AmountCurrencyViewModel currency, string code)
    {
        currency.CurrencyCode = code;
        await currency.Ready;
    }

    private async Task<Entry> StoredAsync()
    {
        await using var context = await Db.ContextFactory.CreateDbContextAsync();
        return await context.Entries.AsNoTracking().SingleAsync();
    }

    [Fact]
    public async Task A_new_entry_is_in_the_main_currency_and_asks_for_no_rate()
    {
        var dialog = await DialogAsync();
        dialog.AmountText = "12,50";

        Assert.True(dialog.Currency.CanChoose);
        Assert.False(dialog.Currency.IsForeign);
        Assert.Equal("= € 12,50", dialog.AmountPreview);
        await dialog.SaveCommand.ExecuteAsync(null);

        Assert.Empty(_rates.Asked);
        Assert.Null((await StoredAsync()).OriginalCurrency);
    }

    [Fact]
    public async Task An_amount_in_pounds_is_converted_at_its_days_rate_and_both_are_kept()
    {
        _rates.OnDay[("GBP", new DateOnly(2026, 6, 1))] = 1.2m;
        var dialog = await DialogAsync();
        dialog.AmountText = "40";
        await PickAsync(dialog.Currency, "GBP");

        Assert.Equal(("1 GBP =", "1,15", "EUR"), (dialog.Currency.RateBefore, dialog.Currency.RateText, dialog.Currency.RateAfter));
        Assert.Equal("£ 40,00 = € 46,00", dialog.AmountPreview);

        dialog.Date = new DateOnly(2026, 6, 1);
        await dialog.Currency.Ready;
        Assert.Equal("£ 40,00 = € 48,00", dialog.AmountPreview);

        await dialog.SaveCommand.ExecuteAsync(null);
        var stored = await StoredAsync();
        Assert.Equal((48m, 40m, "GBP"), (stored.Amount, stored.OriginalAmount, stored.OriginalCurrency));
    }

    [Fact]
    public async Task A_typed_rate_stands_whatever_the_date_or_a_late_answer()
    {
        var dialog = await DialogAsync();
        dialog.AmountText = "40";
        _rates.Gate = new TaskCompletionSource();
        dialog.Currency.CurrencyCode = "GBP";
        dialog.Currency.RateText = "1,25";
        _rates.Gate.SetResult();
        await dialog.Currency.Ready;
        dialog.Date = Today.AddDays(-3);
        await dialog.Currency.Ready;

        Assert.Equal("1,25", dialog.Currency.RateText);
        Assert.Equal("£ 40,00 = € 50,00", dialog.AmountPreview);
    }

    [Fact]
    public async Task Save_waits_for_a_rate_that_is_on_its_way()
    {
        var dialog = await DialogAsync();
        dialog.AmountText = "40";
        _rates.Gate = new TaskCompletionSource();
        dialog.Currency.CurrencyCode = "GBP";
        var saving = dialog.SaveCommand.ExecuteAsync(null);
        Assert.False(saving.IsCompleted);
        _rates.Gate.SetResult();
        await saving;

        Assert.Equal(46m, (await StoredAsync()).Amount);
    }

    [Theory]
    [InlineData("GBP", true)]
    [InlineData("RUB", false)]
    public async Task Without_a_rate_the_user_types_one(string code, bool offline)
    {
        _rates.Offline = offline;
        var dialog = await DialogAsync();
        dialog.AmountText = "40";
        await PickAsync(dialog.Currency, code);
        Assert.Null(dialog.AmountPreview);
        Assert.NotNull(dialog.Currency.RateNote);

        await dialog.SaveCommand.ExecuteAsync(null);
        Assert.True(dialog.Currency.RateInvalid);
        Assert.NotNull(dialog.ErrorMessage);

        dialog.Currency.RateText = "2";
        await dialog.SaveCommand.ExecuteAsync(null);
        Assert.Equal(80m, (await StoredAsync()).Amount);
    }

    [Fact]
    public async Task A_tiny_rate_is_shown_the_other_way_round()
    {
        var dialog = await DialogAsync();
        dialog.AmountText = "150000";
        await PickAsync(dialog.Currency, "IDR");

        Assert.Equal(("1 EUR =", "20000", "IDR"), (dialog.Currency.RateBefore, dialog.Currency.RateText, dialog.Currency.RateAfter));
        await dialog.SaveCommand.ExecuteAsync(null);
        Assert.Equal(7.5m, (await StoredAsync()).Amount);
    }

    [Fact]
    public async Task Add_another_keeps_the_currency_and_its_rate()
    {
        var dialog = await DialogAsync();
        dialog.AmountText = "40";
        await PickAsync(dialog.Currency, "GBP");
        await dialog.SaveAndAddAnotherCommand.ExecuteAsync(null);
        dialog.AmountText = "10";

        Assert.Equal("£ 10,00 = € 11,50", dialog.AmountPreview);
    }

    [Fact]
    public async Task Editing_something_else_leaves_the_converted_amount_as_it_was()
    {
        // 33,33 at a rate six figures can't write exactly.
        var food = await CategoryAsync("Food");
        await Db.Entries.AddEntryAsync(new() { Date = Today, Amount = 98765.43m, OriginalAmount = 77777.77m, OriginalCurrency = "GBP", Type = EntryType.Expense, CategoryId = food.Id });
        var dialog = await DialogAsync(await StoredAsync());
        Assert.Equal("77.777,77", dialog.AmountText);
        Assert.Empty(_rates.Asked);

        dialog.Description = "Now with words";
        await dialog.SaveCommand.ExecuteAsync(null);

        var stored = await StoredAsync();
        Assert.Equal((98765.43m, 77777.77m, "Now with words"), (stored.Amount, stored.OriginalAmount, stored.Description));

        // Back to the main currency: the number typed is euros again.
        dialog = await DialogAsync(stored);
        await PickAsync(dialog.Currency, "EUR");
        dialog.AmountText = "12";
        await dialog.SaveCommand.ExecuteAsync(null);
        stored = await StoredAsync();
        Assert.Equal((12m, null, null), (stored.Amount, stored.OriginalAmount, stored.OriginalCurrency));
    }

    [Fact]
    public async Task With_a_symbol_of_the_users_own_there_is_nothing_to_pick()
    {
        Format.Update(FormatSettings.Default with { CurrencySymbol = "pts", CurrencyCode = "" });
        var dialog = await DialogAsync();
        dialog.AmountText = "5";

        Assert.False(dialog.Currency.CanChoose);
        Assert.Equal("= pts 5,00", dialog.AmountPreview);
    }

    [Fact]
    public async Task The_ledger_shows_what_was_paid_under_the_amount()
    {
        var food = await CategoryAsync("Food");
        await Db.Entries.AddEntryAsync(new() { Date = Today, Amount = 46m, OriginalAmount = 40m, OriginalCurrency = "GBP", Type = EntryType.Expense, CategoryId = food.Id });
        await EntryAsync(food, 5m);
        var ledger = new LedgerViewModel(Db.Entries, Db.Categories, Db.Analytics, Db.StartingBalance, Db.BalanceChecks, Dialogs, Db.Settings, Format, Clock, rates: _rates);
        await ledger.ActivateAsync();

        Assert.Equal([null, "£ 40,00"], ledger.Entries.Select(e => e.OriginalText).Order());
        Assert.Contains("(£ 40,00)", ledger.Entries.Single(e => e.OriginalText is not null).Summary);
    }

    [Fact]
    public async Task Undoing_an_edit_brings_back_what_was_paid()
    {
        var food = await CategoryAsync("Food");
        await Db.Entries.AddEntryAsync(new() { Date = Today, Amount = 46m, OriginalAmount = 40m, OriginalCurrency = "GBP", Type = EntryType.Expense, CategoryId = food.Id });
        var ledger = new LedgerViewModel(Db.Entries, Db.Categories, Db.Analytics, Db.StartingBalance, Db.BalanceChecks, Dialogs, Db.Settings, Format, Clock, rates: _rates);
        await ledger.ActivateAsync();
        Dialogs.OnShow = async dialog =>
        {
            var edit = (EntryEditViewModel)dialog;
            await PickAsync(edit.Currency, "EUR");
            edit.AmountText = "12";
            await edit.SaveCommand.ExecuteAsync(null);
            return true;
        };
        await ledger.EditEntryCommand.ExecuteAsync(ledger.Entries.Single());
        Assert.Null((await StoredAsync()).OriginalCurrency);

        await ledger.UndoCommand.ExecuteAsync(null);

        var stored = await StoredAsync();
        Assert.Equal((46m, 40m, "GBP"), (stored.Amount, stored.OriginalAmount, stored.OriginalCurrency));
    }

    [Fact]
    public async Task A_valuation_in_pounds_shows_both_and_undo_brings_both_back()
    {
        var investment = await InvestmentCategoryAsync();
        await Db.Investments.AddValuationAsync(investment.Id, null, Today, 115m, originalValue: 100m, originalCurrency: "GBP");
        var page = new InvestmentViewModel(Db.Investments, Db.Categories, Db.Settings, Dialogs, Format, Clock, rates: _rates);
        await page.ActivateAsync();
        Assert.Equal("£ 100,00", Assert.Single(page.Valuations).OriginalText);

        Dialogs.ConfirmAnswer = true;
        await page.DeleteValuationCommand.ExecuteAsync(page.Valuations[0]);
        await page.UndoCommand.ExecuteAsync(null);

        Assert.Equal("£ 100,00", Assert.Single(page.Valuations).OriginalText);
    }

    // ---- the main currency ----------------------------------------------------------------------

    private async Task<SettingsViewModel> SettingsAsync()
    {
        var page = new SettingsViewModel(
            new FormatSettingsService(Db.Settings), Format, Db.Settings, Db.Backups, Dialogs, Platform, Theme,
            Db.Paths, new StartupState(), NullLog.Instance, Clock, new CategoryManagementViewModel(Db.Categories),
            currencyChange: new CurrencyChangeService(Db.ContextFactory, Db.Backups, _rates, Clock));
        await page.ActivateAsync();
        page.CurrencySymbol = "£";
        page.CurrencyCode = "GBP";
        return page;
    }

    private void Answer(CurrencyChangeChoice? choice) => Dialogs.OnShow = dialog =>
    {
        var question = (CurrencyChangeViewModel)dialog;
        var done = false;
        question.RequestClose += (_, ok) => done = ok;
        (choice switch
        {
            CurrencyChangeChoice.Convert => question.ConvertCommand,
            CurrencyChangeChoice.Relabel => question.RelabelCommand,
            _ => question.CancelCommand,
        }).Execute(null);
        return Task.FromResult(done);
    };

    [Fact]
    public async Task Another_main_currency_converts_what_there_is_when_asked_to()
    {
        await EntryAsync(await CategoryAsync("Food"), 115m);
        var page = await SettingsAsync();
        var heard = new Announcements();
        Answer(CurrencyChangeChoice.Convert);
        await page.SaveCommand.ExecuteAsync(null);

        var stored = await StoredAsync();
        Assert.Equal((100m, 115m, "EUR"), (stored.Amount, stored.OriginalAmount, stored.OriginalCurrency));
        Assert.Equal("GBP", Format.Settings.CurrencyCode);
        Assert.Contains(DataKind.Entries, heard.Heard);
        Assert.Contains(DataKind.Formats, heard.Heard);
        Assert.Contains("GBP", page.StatusMessage);
    }

    [Fact]
    public async Task Only_the_symbol_leaves_the_numbers_and_cancel_leaves_everything()
    {
        await EntryAsync(await CategoryAsync("Food"), 115m);
        var page = await SettingsAsync();
        Answer(null);
        await page.SaveCommand.ExecuteAsync(null);
        Assert.Equal("EUR", Format.Settings.CurrencyCode);
        Assert.Equal("GBP", page.CurrencyCode);

        Answer(CurrencyChangeChoice.Relabel);
        await page.SaveCommand.ExecuteAsync(null);
        Assert.Equal("GBP", Format.Settings.CurrencyCode);
        Assert.Equal(115m, (await StoredAsync()).Amount);
        Assert.Empty(_rates.Asked);
    }

    [Fact]
    public async Task Offline_the_main_currency_stays_and_the_page_says_why()
    {
        await EntryAsync(await CategoryAsync("Food"), 115m);
        _rates.Offline = true;
        var page = await SettingsAsync();
        Answer(CurrencyChangeChoice.Convert);
        await page.SaveCommand.ExecuteAsync(null);

        Assert.Equal("EUR", Format.Settings.CurrencyCode);
        Assert.Equal(115m, (await StoredAsync()).Amount);
        Assert.Contains("nothing was converted", page.ValidationMessage);
    }

    [Fact]
    public async Task An_empty_ledger_is_not_asked_about()
    {
        var page = await SettingsAsync();
        await page.SaveCommand.ExecuteAsync(null);

        Assert.Empty(Dialogs.Shown);
        Assert.Equal("GBP", Format.Settings.CurrencyCode);
    }
}
