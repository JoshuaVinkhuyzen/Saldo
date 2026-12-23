using CommunityToolkit.Mvvm.Messaging;
using Saldo.Core.Dtos;
using Saldo.Core.Entities;
using Saldo.Core.Enums;
using Saldo.Presentation.Messages;
using Saldo.Presentation.Tests.TestSupport;
using Saldo.Presentation.ViewModels;

namespace Saldo.Presentation.Tests;

/// <summary>The Debt page: its figures, the estimate of when a debt is paid off, and adding a debt.</summary>
public class DebtViewModelTests : ViewModelTest
{
    private async Task<DebtViewModel> PageAsync()
    {
        // The built-ins exist before any screen loads; the app sees to that at startup.
        await Db.Categories.EnsureFixedCategoriesAsync();
        var page = new DebtViewModel(Db.Debts, Db.Categories, Dialogs, Format, Clock);
        await page.ActivateAsync();
        return page;
    }

    private async Task<Subcategory> DebtAsync(string name, decimal owed, DateOnly since, decimal? rate = null)
    {
        await Db.Categories.EnsureFixedCategoriesAsync();
        return await Db.Debts.AddDebtAsync(name, owed, since, rate);
    }

    private Task<Entry> Repay(Subcategory debt, DateOnly date, decimal amount) =>
        Db.Entries.AddEntryAsync(new EntryDraft
        {
            Date = date, Amount = amount, Type = EntryType.Expense, CategoryId = debt.CategoryId, SubcategoryId = debt.Id,
        });

    [Fact]
    public async Task WithNoDebts_ThePageSaysHowToBegin_AndShowsNoFigures()
    {
        var page = await PageAsync();

        Assert.Null(page.ErrorMessage);
        Assert.False(page.HasDebts);
        Assert.False(page.HasGuideSubject);
        Assert.False(page.HasChart);
        Assert.Equal("–", page.OwedText);
        Assert.Equal(["All debts"], page.Scopes.Select(s => s.Label));
        Assert.Contains("an expense in Debt", page.RepaymentHowTo);
    }

    [Fact]
    public async Task TheFigures_AreOwedNow_Repaid_AndWhatTheDebtCost()
    {
        var car = await DebtAsync("Car loan", 10_000m, new DateOnly(2026, 1, 1), 6m);
        await Repay(car, new DateOnly(2026, 2, 1), 500m);
        await Db.Debts.AddBalanceAsync(car.Id, new DateOnly(2026, 3, 1), 9_560m);
        await Repay(car, new DateOnly(2026, 4, 1), 500m);

        var page = await PageAsync();

        Assert.True(page.HasDebts);
        Assert.True(page.HasGuideSubject);
        Assert.Equal(Format.FormatMoney(9_060m), page.OwedText);
        Assert.Equal(Format.FormatMoney(1_000m), page.RepaidText);
        Assert.Equal(Format.FormatMoney(60m), page.CostText);
        Assert.False(page.IsPaidOff);
        Assert.Equal(["All debts", "Car loan"], page.Scopes.Select(s => s.Label));

        var row = Assert.Single(page.DebtRows);
        Assert.Equal("6,0 % a year", row.Rate);
        Assert.Equal(2, page.Balances.Count);
        Assert.True(page.HasChart);
    }

    [Fact]
    public async Task APaidOffDebt_SaysSo_AndIsNotProjected()
    {
        var laptop = await DebtAsync("Laptop", 600m, new DateOnly(2026, 1, 1));
        await Repay(laptop, new DateOnly(2026, 2, 1), 600m);

        var page = await PageAsync();

        Assert.True(page.IsPaidOff);
        Assert.Equal(Format.FormatMoney(0m), page.OwedText);
        Assert.Equal("Paid off", page.PayoffText);
        Assert.Equal("Paid off", Assert.Single(page.DebtRows).Status);
        Assert.Empty(page.Chart.Lines);
    }

    [Fact]
    public async Task ARepaymentThatDoesNotCoverTheInterest_HasNoPayoffDate_AndNoLine()
    {
        await DebtAsync("Credit card", 10_000m, new DateOnly(2026, 1, 1), 12m);
        var page = await PageAsync();

        Assert.True(page.CanTryRepayments);
        page.RepaymentText = "50";
        page.ExtraText = string.Empty;
        await Until.TrueAsync(page, () => page.PayoffHeadline == "Not paid off at this rate", "the estimate saying it is never paid off");

        Assert.Contains(Format.FormatMoney(94.89m), page.PayoffDetail);
        Assert.Equal("Not at this rate", page.PayoffText);
        Assert.Empty(page.Chart.Lines);
    }

    [Fact]
    public async Task PayingMore_DrawsASecondLine_AndSaysWhatItSaves()
    {
        var car = await DebtAsync("Car loan", 6_000m, new DateOnly(2026, 1, 1), 5m);
        await Repay(car, new DateOnly(2026, 2, 1), 250m);
        var page = await PageAsync();

        // Prefilled from what was repaid: one payment, a month or so ago.
        Assert.NotEqual(string.Empty, page.RepaymentText);

        page.RepaymentText = "250";
        page.ExtraText = "100";
        await Until.TrueAsync(page, () => page.ExtraLineName == "Paying € 100,00 more", "the estimate redrawn for paying 100 more");
        Assert.Equal(2, page.Chart.Lines.Count);

        Assert.False(page.Chart.Lines[0].IsAlternative);
        Assert.True(page.Chart.Lines[1].IsAlternative);
        Assert.True(page.Chart.Lines[1].Points[^1].Date < page.Chart.Lines[0].Points[^1].Date);
        Assert.StartsWith("Paying € 100,00 more a month: paid off in", page.ExtraHeadline);
        Assert.Contains("sooner", page.ExtraDetail);
        Assert.Null(page.ProjectionError);
    }

    [Fact]
    public async Task AnAmountThatCannotBeRead_IsMarked_AndNothingIsProjected()
    {
        await DebtAsync("Car loan", 6_000m, new DateOnly(2026, 1, 1), 5m);
        var page = await PageAsync();

        page.RepaymentText = "abc";
        await Until.TrueAsync(page, () => page.RepaymentInvalid, "the repayment marked");

        Assert.NotNull(page.ProjectionError);
        Assert.Empty(page.Chart.Lines);
    }

    [Fact]
    public async Task AllDebtsTogether_UseEachDebtsOwnRepayment_AndOneDebtCanBeChosen()
    {
        var student = await DebtAsync("Student loan", 12_000m, new DateOnly(2025, 6, 1), 2m);
        var car = await DebtAsync("Car loan", 3_000m, new DateOnly(2025, 6, 1));
        for (var month = 0; month <= 12; month++)
        {
            await Repay(student, Today.AddMonths(-month), 200m);
            await Repay(car, Today.AddMonths(-month), 150m);
        }

        var page = await PageAsync();

        Assert.False(page.CanTryRepayments);
        Assert.Equal(Format.FormatMoney(9_400m + 1_050m), page.OwedText);
        Assert.Equal(Format.FormatAmountForEditing(350m), page.RepaymentText);
        Assert.Contains("Car loan", page.RateNote);
        Assert.Single(page.Chart.Lines);

        page.Scopes.Single(s => s.Label == "Car loan").IsSelected = true;
        await Until.TrueAsync(page, () => page.DebtRows.Count == 1, "only the car loan shown");

        Assert.True(page.CanTryRepayments);
        Assert.Equal(Format.FormatMoney(1_050m), page.OwedText);
        Assert.StartsWith("Paid off in", page.PayoffHeadline);
    }

    [Fact]
    public async Task AddingADebt_MakesItsFirstBalanceUpdate_AndCanBeTakenBack()
    {
        var page = await PageAsync();
        Dialogs.OnShow = async dialog =>
        {
            var add = Assert.IsType<DebtEditViewModel>(dialog);
            add.Name = add.Suggestions[1];
            add.OwedText = "8.000";
            add.RateText = "4,9";
            await add.SaveCommand.ExecuteAsync(null);
            Assert.Null(add.ErrorMessage);
            return true;
        };

        await page.AddDebtCommand.ExecuteAsync(null);
        await Until.TrueAsync(page, () => page.HasDebts, "the new debt shown");

        Assert.Equal(Format.FormatMoney(8_000m), page.OwedText);
        Assert.Equal("Car loan", Assert.Single(page.DebtRows).Name);
        Assert.Equal(4.9m, page.DebtRows[0].Summary.YearlyRate);
        Assert.True(page.ShowUndo);

        await page.UndoCommand.ExecuteAsync(null);
        await Until.TrueAsync(page, () => !page.HasDebts, "the debt taken back");
    }

    [Fact]
    public async Task ARateAboveThirty_IsMarked_AndTheDebtIsNotAdded()
    {
        await Db.Categories.EnsureFixedCategoriesAsync();
        var dialog = new DebtEditViewModel(Db.Debts, Dialogs, Format, Clock)
        {
            Name = "Payday loan",
            OwedText = "500",
            RateText = "45",
        };

        await dialog.SaveCommand.ExecuteAsync(null);

        Assert.True(dialog.RateInvalid);
        Assert.Equal("Enter the rate as a percentage between 0 and 30.", dialog.ErrorMessage);
        Assert.Empty((await Db.Debts.GetOverviewAsync()).Debts);
    }

    [Fact]
    public async Task ARepaymentInTheLedger_LowersWhatIsOwed_OnThePageOnScreen()
    {
        var car = await DebtAsync("Car loan", 2_000m, new DateOnly(2026, 1, 1));
        var page = await PageAsync();

        await Repay(car, Today, 300m);
        WeakReferenceMessenger.Default.Send(new DataChangedMessage(DataKind.Entries));

        await Until.TrueAsync(page, () => page.OwedText == Format.FormatMoney(1_700m), "what is owed lowered by the repayment");
    }

    [Fact]
    public async Task TheEntryDialog_InDebt_AsksWhichDebt_AndSaysWhy()
    {
        var car = await DebtAsync("Car loan", 2_000m, new DateOnly(2026, 1, 1));
        var dialog = new EntryEditViewModel(Db.Entries, Db.Categories, Dialogs, Format, Clock);
        await dialog.InitializeAsync();
        dialog.Date = Today;
        dialog.AmountText = "300";
        dialog.SelectedCategory = dialog.AvailableCategories.Single(c => c.Id == car.CategoryId);
        await Until.TrueAsync(dialog, () => dialog.HasSubcategories, "the debts offered");

        Assert.True(dialog.IsDebt);
        Assert.False(dialog.ShowsOpeningBalance);
        Assert.Equal("Which debt", dialog.SubcategoryLabel);

        await dialog.SaveCommand.ExecuteAsync(null);
        Assert.True(dialog.SubcategoryInvalid);
        Assert.Equal("Choose which debt this is for. Saldo takes a payment off the debt it is made on.", dialog.ErrorMessage);

        dialog.SelectedSubcategory = dialog.AvailableSubcategories.Single();
        await dialog.SaveCommand.ExecuteAsync(null);
        Assert.Null(dialog.ErrorMessage);
        Assert.Equal(1_700m, (await Db.Debts.GetOverviewAsync()).Owed);
    }

    [Theory]
    [InlineData(0, null)]
    [InlineData(250, 50)]
    [InlineData(900, 200)]
    [InlineData(1_000, 200)]
    [InlineData(2_400, 500)]
    public void TheAmountToTryPayingMore_IsARoundQuarterOfTheRepayment(int monthly, int? extra)
    {
        Assert.Equal(extra, (int?)DebtViewModel.SuggestedExtra(monthly));
    }
}
