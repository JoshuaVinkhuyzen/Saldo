using Saldo.Core.Entities;
using Saldo.Core.Enums;
using Saldo.Presentation.Messages;
using Saldo.Presentation.Tests.TestSupport;
using Saldo.Presentation.ViewModels;

namespace Saldo.Presentation.Tests;

/// <summary>
/// Valuations and what they do to the Investments page: one per holding per day, worth as the
/// latest valuation plus what was paid in since, and the Investment / Pension / Both scopes.
/// </summary>
public class ValuationTests : ViewModelTest
{
    private Category _investment = null!;
    private Category _pension = null!;
    private Subcategory _brokerA = null!;
    private Subcategory _brokerB = null!;
    private Subcategory _scheme = null!;

    private static readonly DateOnly January = new(2026, 1, 10);
    private static readonly DateOnly March = new(2026, 3, 1);
    private static readonly DateOnly April = new(2026, 4, 1);

    private string Money(decimal amount) => Format.FormatMoney(amount);

    /// <summary>Investment with Broker A and Broker B, Pension with a Scheme; nothing booked yet.</summary>
    private async Task PortfoliosAsync()
    {
        var builtIns = await Db.Categories.EnsureFixedCategoriesAsync();
        _investment = builtIns.Single(c => c.PortfolioCategory == PortfolioCategory.Investment);
        _pension = builtIns.Single(c => c.PortfolioCategory == PortfolioCategory.Pension);
        _brokerA = await SubcategoryAsync(_investment, "Broker A");
        _brokerB = await SubcategoryAsync(_investment, "Broker B");
        _scheme = await SubcategoryAsync(_pension, "Scheme");
    }

    private async Task<InvestmentViewModel> PageAsync()
    {
        var page = new InvestmentViewModel(Db.Investments, Db.Categories, Db.Settings, Dialogs, Format, Clock);
        await page.ActivateAsync();
        return page;
    }

    private Task ValueAsync(Subcategory holding, DateOnly date, decimal value) =>
        Db.Investments.AddValuationAsync(holding.CategoryId, holding.Id, date, value);

    private static HoldingRow Holding(InvestmentViewModel page, string name) => page.Holdings.Single(h => h.Name == name);

    /// <summary>Makes the next Add/Edit valuation dialog value <paramref name="holding"/> and save.</summary>
    private void AnswerWith(Subcategory? holding, DateOnly date, string value, bool addAnother = false)
    {
        Dialogs.OnShow = async dialog =>
        {
            var valuation = (ValuationEditViewModel)dialog;
            if (holding is not null)
            {
                valuation.SelectedHolding = valuation.Holdings.Single(h => h.SubcategoryId == holding.Id);
            }

            valuation.Date = date;
            valuation.ValueText = value;
            if (addAnother)
            {
                await valuation.SaveAndAddAnotherCommand.ExecuteAsync(null);
                return false;
            }

            await valuation.SaveCommand.ExecuteAsync(null);
            return valuation.ErrorMessage is null;
        };
    }

    // ---- worth ---------------------------------------------------------------------------------

    [Fact]
    public async Task Worth_IsTheLatestValuation_PlusWhatWasPaidInSince()
    {
        await PortfoliosAsync();
        await EntryAsync(_investment, 1000m, date: January, subcategory: _brokerA);
        await ValueAsync(_brokerA, March, 1100m);
        await EntryAsync(_investment, 200m, date: April, subcategory: _brokerA);

        var page = await PageAsync();

        Assert.Null(page.ErrorMessage);
        Assert.Equal(Money(1200m), page.PaidInText);
        Assert.Equal(Money(1300m), page.WorthText);
        Assert.Equal(Format.FormatSignedMoney(100m), page.GainText);
        Assert.False(page.GainIsLoss);
        var row = Holding(page, "Broker A");
        Assert.Equal(Money(1300m), row.Worth);
        Assert.Equal("Includes " + Money(200m) + " paid in since, counted at what you paid.", row.Note);
        Assert.Equal(Format.FormatDate(March), row.LastValued);
    }

    [Fact]
    public async Task AHoldingNeverValued_IsWorthWhatWasPaidIn_AndSaysSo()
    {
        await PortfoliosAsync();
        await EntryAsync(_investment, 1000m, date: January, subcategory: _brokerA);
        await EntryAsync(_investment, 500m, date: January, subcategory: _brokerB);
        await ValueAsync(_brokerA, March, 1100m);

        var page = await PageAsync();

        var b = Holding(page, "Broker B");
        Assert.Equal(Money(500m), b.Worth);
        Assert.Equal("–", b.Gain);
        Assert.Equal("never", b.LastValued);
        Assert.Equal("Not valued yet: counted at what you paid in.", b.Note);
        Assert.Equal(Money(1600m), page.WorthText);
        Assert.Equal($"Last valued {Format.FormatMediumDate(March)}. Includes {Money(500m)} not valued yet, counted at what you paid.", page.WorthNote);
    }

    [Fact]
    public async Task WithoutAnyValuation_ThePageSaysThereIsNone()
    {
        await PortfoliosAsync();

        var page = await PageAsync();

        Assert.Equal("No valuation yet", page.WorthText);
        Assert.Equal("Add a valuation below.", page.WorthNote);
        Assert.False(page.HasValuations);
        Assert.Equal("0 valuations", page.ValuationCountText);
    }

    [Fact]
    public async Task PaidIn_IsNetOfWithdrawals()
    {
        await PortfoliosAsync();
        await EntryAsync(_investment, 1000m, date: January, subcategory: _brokerA);
        await EntryAsync(_investment, 300m, EntryType.Income, March, subcategory: _brokerA);

        var page = await PageAsync();

        Assert.Equal(Money(700m), page.PaidInText);
        Assert.Equal($"{Money(1000m)} put in, {Money(300m)} taken out", page.PaidInNote);
    }

    [Fact]
    public async Task AValuationDatedAhead_IsListed_ButNotCountedUntilItsDay()
    {
        await PortfoliosAsync();
        await EntryAsync(_investment, 1000m, date: January, subcategory: _brokerA);
        await ValueAsync(_brokerA, March, 1100m);
        await ValueAsync(_brokerA, Today.AddDays(10), 9999m);

        var page = await PageAsync();

        Assert.Equal(Money(1100m), page.WorthText);
        Assert.Equal(2, page.Valuations.Count);
        Assert.Equal("Dated in the future: not counted yet.", page.Valuations[0].Note);

        page.Deactivate();
        Clock.Today = Today.AddDays(10);
        await page.ActivateAsync();
        Assert.Equal(Money(9999m), page.WorthText);
    }

    // ---- one per holding per day ---------------------------------------------------------------

    [Fact]
    public async Task AddingAValuation_ShowsItAtOnce_AndOffersUndo()
    {
        await PortfoliosAsync();
        await EntryAsync(_investment, 1000m, date: January, subcategory: _brokerA);
        var page = await PageAsync();
        AnswerWith(_brokerA, March, "1.150");

        await page.AddValuationCommand.ExecuteAsync(null);

        Assert.Null(page.ErrorMessage);
        Assert.Equal(Money(1150m), page.WorthText);
        Assert.Single(page.Valuations);
        Assert.True(page.ShowUndo);
        Assert.StartsWith("Valuation added: ", page.UndoMessage, StringComparison.Ordinal);

        await page.UndoCommand.ExecuteAsync(null);

        Assert.Empty(page.Valuations);
        Assert.False(page.ShowUndo);
    }

    [Fact]
    public async Task ASecondValuationOnTheSameDay_ReplacesTheFirst_AndUndoPutsItBack()
    {
        await PortfoliosAsync();
        await EntryAsync(_investment, 1000m, date: January, subcategory: _brokerA);
        await ValueAsync(_brokerA, March, 1100m);
        var page = await PageAsync();
        AnswerWith(_brokerA, March, "1250");

        await page.AddValuationCommand.ExecuteAsync(null);

        var only = Assert.Single(page.Valuations);
        Assert.Equal(1250m, only.Value);
        Assert.Equal(Money(1250m), page.WorthText);

        await page.UndoCommand.ExecuteAsync(null);

        Assert.Equal(1100m, Assert.Single(page.Valuations).Value);
    }

    [Fact]
    public async Task TheSameDay_ForAnotherHolding_IsAValuationOfItsOwn()
    {
        await PortfoliosAsync();
        await ValueAsync(_brokerA, March, 1100m);
        await ValueAsync(_brokerB, March, 400m);

        var page = await PageAsync();

        Assert.Equal(2, page.Valuations.Count);
        Assert.Equal(Money(1500m), page.WorthText);
    }

    [Fact]
    public async Task MovingAValuationOntoADayThatHoldingHasOneFor_IsRefused()
    {
        await PortfoliosAsync();
        await ValueAsync(_brokerA, March, 1100m);
        await ValueAsync(_brokerA, April, 1200m);
        var page = await PageAsync();
        ValuationEditViewModel? opened = null;
        Dialogs.OnShow = async dialog =>
        {
            opened = (ValuationEditViewModel)dialog;
            opened.Date = March;
            await opened.SaveCommand.ExecuteAsync(null);
            return false;
        };

        await page.EditValuationCommand.ExecuteAsync(page.Valuations.Single(v => v.Date == April));

        Assert.NotNull(opened);
        Assert.Equal("Edit valuation", opened.Title);
        Assert.False(opened.CanAddAnother);
        Assert.Equal("That holding already has a valuation on that date.", opened.ErrorMessage);
        Assert.Equal([April, March], page.Valuations.Select(v => v.Date));
    }

    [Fact]
    public async Task EditingAValuation_ChangesWorth_AndUndoPutsItBack()
    {
        await PortfoliosAsync();
        await ValueAsync(_brokerA, March, 1100m);
        var page = await PageAsync();
        Dialogs.OnShow = async dialog =>
        {
            var valuation = (ValuationEditViewModel)dialog;
            Assert.Equal(Format.FormatAmountForEditing(1100m), valuation.ValueText);
            Assert.Equal(_brokerA.Id, valuation.SelectedHolding?.SubcategoryId);
            valuation.ValueText = "1300";
            await valuation.SaveCommand.ExecuteAsync(null);
            return true;
        };

        await page.EditValuationCommand.ExecuteAsync(page.Valuations.Single());

        Assert.Equal(Money(1300m), page.WorthText);
        Assert.StartsWith("Valuation changed: ", page.UndoMessage, StringComparison.Ordinal);

        await page.UndoCommand.ExecuteAsync(null);

        Assert.Equal(Money(1100m), page.WorthText);
    }

    [Fact]
    public async Task DeletingAValuation_CanBeUndone()
    {
        await PortfoliosAsync();
        await ValueAsync(_brokerA, March, 1100m);
        var page = await PageAsync();

        await page.DeleteValuationCommand.ExecuteAsync(page.Valuations.Single());

        Assert.Empty(page.Valuations);
        Assert.Equal($"Valuation deleted: Investment › Broker A, {Money(1100m)} on {Format.FormatDate(March)}", page.UndoMessage);

        await page.UndoCommand.ExecuteAsync(null);

        Assert.Equal(1100m, Assert.Single(page.Valuations).Value);
    }

    [Fact]
    public async Task TheValuationsList_CanBeNarrowedToOneHoldingAndADateRange()
    {
        await PortfoliosAsync();
        await ValueAsync(_brokerA, March, 1100m);
        await ValueAsync(_brokerA, April, 1200m);
        await ValueAsync(_brokerB, April, 400m);
        var page = await PageAsync();
        Assert.Equal("3 valuations", page.ValuationCountText);

        page.FilterHolding = page.FilterHoldings.Single(f => f.Holding?.SubcategoryId == _brokerA.Id);
        Assert.Equal("2 of 3 valuations", page.ValuationCountText);
        Assert.True(page.IsValuationFilterSet);

        page.FilterFrom = April;
        Assert.Equal(1200m, Assert.Single(page.Valuations).Value);

        page.ClearValuationFilterCommand.Execute(null);
        Assert.Equal(3, page.Valuations.Count);
        Assert.False(page.IsValuationFilterSet);
    }

    // ---- scopes --------------------------------------------------------------------------------

    /// <summary>Broker A: 1.000 paid, worth 1.100. Scheme: 2.000 paid, worth 2.500.</summary>
    private async Task BothPortfoliosValuedAsync()
    {
        await PortfoliosAsync();
        await EntryAsync(_investment, 1000m, date: January, subcategory: _brokerA);
        await EntryAsync(_pension, 2000m, date: January, subcategory: _scheme);
        await ValueAsync(_brokerA, March, 1100m);
        await ValueAsync(_scheme, March, 2500m);
    }

    [Fact]
    public async Task TheScopes_AreTheBuiltInsByTheirCurrentNames_AndBoth_StartingOnInvestment()
    {
        await BothPortfoliosValuedAsync();
        await Db.Categories.UpdateCategoryAsync(_pension.Id, "Retirement");

        var page = await PageAsync();

        Assert.Equal(["Investment", "Retirement", "Both"], page.Scopes.Select(s => s.Label));
        Assert.True(page.Scopes[0].IsSelected);
        Assert.Equal(Money(1000m), page.PaidInText);
        Assert.Equal(Money(1100m), page.WorthText);
        // Every holding is listed, Broker B with nothing in it too.
        Assert.Equal(["Broker A", "Broker B"], page.Holdings.Select(h => h.Name));
    }

    [Fact]
    public async Task Pension_ShowsThePensionAlone()
    {
        await BothPortfoliosValuedAsync();
        var page = await PageAsync();

        page.Scopes[1].IsSelected = true;

        await Until.TrueAsync(page, () => page.WorthText == Money(2500m), "the pension's worth");
        Assert.Equal(Money(2000m), page.PaidInText);
        Assert.Equal(["Scheme"], page.Holdings.Select(h => h.Name));
        Assert.All(page.Valuations, v => Assert.StartsWith("Pension", v.Holding, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Both_AddsThePortfoliosTogether_AndNamesEachHoldingsPortfolio()
    {
        await BothPortfoliosValuedAsync();
        var page = await PageAsync();

        page.Scopes[2].IsSelected = true;

        await Until.TrueAsync(page, () => page.WorthText == Money(3600m), "both portfolios' worth");
        Assert.Equal(Money(3000m), page.PaidInText);
        Assert.Equal(Format.FormatSignedMoney(600m), page.GainText);
        Assert.Equal(["Investment", "Investment", "Pension"], page.Holdings.Select(h => h.Context).Order());
        Assert.Equal(2, page.Valuations.Count);
    }

    [Fact]
    public async Task TheScope_IsKeptWhenThePageReloads()
    {
        await BothPortfoliosValuedAsync();
        var page = await PageAsync();
        page.Scopes[1].IsSelected = true;
        await Until.TrueAsync(page, () => page.WorthText == Money(2500m), "the pension shown");

        await EntryAsync(_pension, 100m, date: April, subcategory: _scheme);
        Announce(DataKind.Entries);

        await Until.TrueAsync(page, () => page.WorthText == Money(2600m), "the pension with the new payment");
        Assert.True(page.Scopes[1].IsSelected);
    }

    // ---- the dialog itself ---------------------------------------------------------------------

    /// <summary>The dialog over Broker A and Broker B, with the one named preselected (none: the first).</summary>
    private async Task<ValuationEditViewModel> DialogAsync(string? preselect = null)
    {
        await PortfoliosAsync();
        var holdings = new[]
        {
            new HoldingOption("Broker A", _investment.Id, _brokerA.Id),
            new HoldingOption("Broker B", _investment.Id, _brokerB.Id),
        };
        var dialog = new ValuationEditViewModel(Db.Investments, Dialogs, Format, Clock, holdings,
            holdings.SingleOrDefault(h => h.Name == preselect));
        return dialog;
    }

    [Fact]
    public async Task TheDialog_StartsOnToday_AndThePreselectedHolding()
    {
        var dialog = await DialogAsync("Broker B");

        Assert.Equal("Add valuation", dialog.Title);
        Assert.Equal(Today, dialog.Date);
        Assert.Equal("Broker B", dialog.SelectedHolding?.Name);
        Assert.True(dialog.CanAddAnother);
        Assert.Equal("Cancel", dialog.CancelText);
    }

    [Theory]
    [InlineData("", "Enter what it was worth.")]
    [InlineData("abc", "That is not an amount Saldo can read. Use digits, with a comma or a full stop before the cents.")]
    [InlineData("-5", "A holding cannot be worth less than nothing.")]
    public async Task AValueThatCannotBeUsed_IsMarked_AndNothingIsSaved(string value, string message)
    {
        var dialog = await DialogAsync();
        dialog.ValueText = value;

        await dialog.SaveCommand.ExecuteAsync(null);

        Assert.Equal(message, dialog.ErrorMessage);
        Assert.True(dialog.ValueInvalid);
        Assert.Empty(await Db.Investments.GetAllValuationsAsync(null));
    }

    [Fact]
    public async Task TheValueTyped_IsSaidBack()
    {
        var dialog = await DialogAsync();

        dialog.ValueText = "8100.5";
        Assert.Equal("= " + Money(8100.50m), dialog.ValuePreview);

        dialog.ValueText = "0";
        Assert.Equal("= nothing. Save this only when the holding is empty.", dialog.ValuePreview);
    }

    [Fact]
    public async Task WorthNothing_IsAskedAbout_EveryTime()
    {
        var dialog = await DialogAsync();
        dialog.ValueText = "0";

        Dialogs.ConfirmAnswer = false;
        await dialog.SaveCommand.ExecuteAsync(null);
        Assert.Empty(await Db.Investments.GetAllValuationsAsync(null));

        Dialogs.ConfirmAnswer = true;
        await dialog.SaveCommand.ExecuteAsync(null);

        Assert.Equal(2, Dialogs.Questions.Count);
        Assert.All(Dialogs.Questions, q => Assert.Equal("Worth nothing?", q.Title));
        Assert.Equal(0m, Assert.Single(await Db.Investments.GetAllValuationsAsync(null)).Value);
    }

    [Fact]
    public async Task ADateInTheFuture_IsNotedWhileTyping_AndAskedAboutOnSave()
    {
        var dialog = await DialogAsync();
        var later = Today.AddMonths(1);

        dialog.Date = later;
        Assert.Equal($"{Format.FormatLongDate(later)} is in the future. A valuation dated ahead is not counted until that day.", dialog.DateNote);

        dialog.ValueText = "100";
        Dialogs.ConfirmAnswer = false;
        await dialog.SaveCommand.ExecuteAsync(null);

        Assert.Equal("A date in the future", Assert.Single(Dialogs.Questions).Title);
        Assert.Empty(await Db.Investments.GetAllValuationsAsync(null));

        dialog.Date = Today;
        Assert.Null(dialog.DateNote);
    }

    [Fact]
    public async Task AHoldingWithNothingBooked_IsOfferedAnOpeningBalance_AndGetsOne()
    {
        var dialog = await DialogAsync("Broker A");
        await Until.TrueAsync(dialog, () => dialog.ShowOpeningBalance, "the opening balance offered");
        Assert.True(dialog.BookOpeningBalance);
        dialog.ValueText = "5000";

        await dialog.SaveCommand.ExecuteAsync(null);

        var opening = Assert.Single(await Db.Entries.GetEntriesAsync(DateOnly.MinValue, DateOnly.MaxValue));
        Assert.True(opening.IsOpeningBalance);
        Assert.Equal(5000m, opening.Amount);
        Assert.Equal(_brokerA.Id, opening.SubcategoryId);
        Assert.EndsWith(", with an opening balance", dialog.LastDescription, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AHoldingWithEntries_IsNotOfferedAnOpeningBalance()
    {
        var dialog = await DialogAsync();
        await EntryAsync(_investment, 100m, date: January, subcategory: _brokerB);

        // Broker A, with nothing booked, is offered one; Broker B, with an entry, is not.
        await Until.TrueAsync(dialog, () => dialog.ShowOpeningBalance, "Broker A offered one");
        dialog.SelectedHolding = dialog.Holdings[1];
        await Until.TrueAsync(dialog, () => !dialog.ShowOpeningBalance, "Broker B not offered one");
    }

    [Fact]
    public async Task SaveAndAddAnother_KeepsTheDate_MovesToTheNextHolding_AndCanUndoTheLast()
    {
        var dialog = await DialogAsync("Broker A");
        dialog.BookOpeningBalance = false;
        dialog.Date = March;
        dialog.ValueText = "1100";

        await dialog.SaveAndAddAnotherCommand.ExecuteAsync(null);

        Assert.Equal("Broker B", dialog.SelectedHolding?.Name);
        Assert.Equal(March, dialog.Date);
        Assert.Equal(string.Empty, dialog.ValueText);
        Assert.True(dialog.CanUndoLast);
        Assert.Equal("Close", dialog.CancelText);
        Assert.Equal(1, dialog.SavedCount);

        dialog.BookOpeningBalance = false;
        dialog.ValueText = "400";
        await dialog.SaveAndAddAnotherCommand.ExecuteAsync(null);
        Assert.Equal("Broker A", dialog.SelectedHolding?.Name);
        Assert.Equal(2, dialog.SavedCount);

        await dialog.UndoLastCommand.ExecuteAsync(null);

        Assert.Equal(1100m, Assert.Single(await Db.Investments.GetAllValuationsAsync(null)).Value);
        Assert.Equal(1, dialog.SavedCount);
        Assert.False(dialog.CanUndoLast);
        Assert.StartsWith("Undone: Broker B", dialog.AddedMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SeveralValuationsAddedAtOnce_AreOneUndo()
    {
        await PortfoliosAsync();
        await EntryAsync(_investment, 100m, date: January, subcategory: _brokerA);
        await EntryAsync(_investment, 100m, date: January, subcategory: _brokerB);
        var page = await PageAsync();
        Dialogs.OnShow = async dialog =>
        {
            var valuation = (ValuationEditViewModel)dialog;
            valuation.SelectedHolding = valuation.Holdings.Single(h => h.SubcategoryId == _brokerA.Id);
            valuation.Date = March;
            valuation.ValueText = "110";
            await valuation.SaveAndAddAnotherCommand.ExecuteAsync(null);
            valuation.SelectedHolding = valuation.Holdings.Single(h => h.SubcategoryId == _brokerB.Id);
            valuation.ValueText = "120";
            await valuation.SaveAndAddAnotherCommand.ExecuteAsync(null);
            return false;
        };

        await page.AddValuationCommand.ExecuteAsync(null);

        Assert.Equal("2 valuations added", page.UndoMessage);
        Assert.Equal(2, page.Valuations.Count);

        await page.UndoCommand.ExecuteAsync(null);

        Assert.Empty(page.Valuations);
    }
}
