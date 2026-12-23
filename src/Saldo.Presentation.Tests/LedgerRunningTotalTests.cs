using Saldo.Core.Enums;
using Saldo.Presentation.Tests.TestSupport;
using Saldo.Presentation.ViewModels;

namespace Saldo.Presentation.Tests;

/// <summary>
/// The Ledger's running total: one lifetime curve cropped to the period, never restarting at
/// zero, with opening balances left out and the filter ignored. 0.3.0's starting balance changes
/// this line, so what it does today is pinned down here first.
/// </summary>
public class LedgerRunningTotalTests : ViewModelTest
{
    private LedgerViewModel Ledger() =>
        new(Db.Entries, Db.Categories, Db.Analytics, Db.StartingBalance, Db.BalanceChecks, Dialogs, Db.Settings, Format, Clock);

    /// <summary>
    /// The Ledger on June 2026 as a whole, picked as a custom range: since 0.6.0 its own periods
    /// are the past week, month or year, and these tests were written for a calendar month.
    /// </summary>
    private async Task<LedgerViewModel> ShownLedgerAsync() => await OnAsync(June(1), June(30));

    private async Task<LedgerViewModel> OnAsync(DateOnly from, DateOnly to)
    {
        var ledger = Ledger();
        await ledger.ActivateAsync();
        ledger.SelectPresetCommand.Execute(DateRangePreset.Custom);
        ledger.FromDate = from;
        ledger.ToDate = to;
        await ledger.LoadAsync();
        return ledger;
    }

    private static DateOnly June(int day) => new(2026, 6, day);

    /// <summary>
    /// € 1.000 earned in January and € 200 spent in May, so June opens on € 800; then € 100 and
    /// € 50 spent on the 5th and the 10th, and € 5.000 already in a portfolio on the 1st.
    /// </summary>
    private async Task AHalfYearAsync()
    {
        var salary = await CategoryAsync("Salary");
        var food = await CategoryAsync("Food");
        var investment = await InvestmentCategoryAsync();
        await EntryAsync(salary, 1000m, EntryType.Income, new DateOnly(2026, 1, 10));
        await EntryAsync(food, 200m, date: new DateOnly(2026, 5, 20));
        await EntryAsync(investment, 5000m, date: June(1), openingBalance: true);
        await EntryAsync(food, 100m, date: June(5));
        await EntryAsync(food, 50m, date: June(10));
    }

    [Fact]
    public async Task TheCurve_StartsWithTheBalanceCarriedIn_AndStepsThroughEachDay_UpToToday()
    {
        await AHalfYearAsync();

        var ledger = await ShownLedgerAsync();

        Assert.True(ledger.HasCurve);
        Assert.Equal(
            [(June(1), 800m), (June(5), 700m), (June(10), 650m), (Today, 650m)],
            ledger.Curve.Select(p => (p.Date, p.Balance)));

        // Left to right across the month, the line stopping at today rather than running on.
        Assert.Equal([0, 4 / 29.0, 9 / 29.0, 14 / 29.0], ledger.Curve.Select(p => p.X), new RoundedEquality());
        Assert.Equal(Format.FormatMoney(650m), ledger.CurveEnd);
        Assert.Equal(Format.FormatMediumDate(June(1)), ledger.CurveStartDate);
        Assert.Equal(Format.FormatMediumDate(June(30)), ledger.CurveEndDate);
    }

    [Fact]
    public async Task TheScale_AlwaysHoldsZero()
    {
        await AHalfYearAsync();

        var ledger = await ShownLedgerAsync();

        // The balance never went below zero, so zero is the bottom of the scale, and the highest
        // balance the top.
        Assert.Equal(Format.FormatMoney(800m), ledger.CurveHigh);
        Assert.Equal(Format.FormatMoney(0m), ledger.CurveLow);
        Assert.Equal(1.0, ledger.ZeroLine, 6);
        Assert.Equal(0.0, ledger.Curve[0].Y, 6);
    }

    [Fact]
    public async Task ABalanceBelowZero_PutsZeroInsideTheScale()
    {
        var rent = await CategoryAsync("Rent");
        var salary = await CategoryAsync("Salary");
        await EntryAsync(salary, 300m, EntryType.Income, June(2));
        await EntryAsync(rent, 400m, date: June(3));

        var ledger = await ShownLedgerAsync();

        Assert.Equal(Format.FormatMoney(300m), ledger.CurveHigh);
        Assert.Equal(Format.FormatMoney(-100m), ledger.CurveLow);
        Assert.Equal(0.75, ledger.ZeroLine, 6);
    }

    [Fact]
    public async Task OpeningBalances_AreLeftOutOfTheRunningTotal()
    {
        await AHalfYearAsync();

        var ledger = await ShownLedgerAsync();

        // The € 5.000 on the 1st moves nothing: no point of the line reaches it.
        Assert.DoesNotContain(ledger.Curve, p => p.Balance > 800m);
    }

    [Fact]
    public async Task TheRunningTotal_IgnoresTheFilter()
    {
        await AHalfYearAsync();
        var ledger = await ShownLedgerAsync();
        var curve = ledger.Curve;

        await ledger.FilterByCategoryCommand.ExecuteAsync(ledger.Entries.First(r => r.CategoryName == "Food"));

        Assert.Equal(150m, ledger.TotalExpense);
        Assert.Equal(curve, ledger.Curve);
        Assert.Equal(Format.FormatMoney(650m), ledger.CurveEnd);
    }

    [Fact]
    public async Task APastPeriod_EndsOnItsOwnLastDay()
    {
        await AHalfYearAsync();
        var ledger = await OnAsync(new DateOnly(2026, 5, 1), new DateOnly(2026, 5, 31));

        await Until.TrueAsync(ledger, () => !ledger.IsLoading && ledger.CurveEnd == Format.FormatMoney(800m), "May's closing balance");
        Assert.Equal(
            [(new DateOnly(2026, 5, 1), 1000m), (new DateOnly(2026, 5, 20), 800m), (new DateOnly(2026, 5, 31), 800m)],
            ledger.Curve.Select(p => (p.Date, p.Balance)));
        Assert.Equal(1.0, ledger.Curve[^1].X, 6);
    }

    [Fact]
    public async Task APeriodWithNothingInIt_StillHasTheBalanceCarriedIn()
    {
        var salary = await CategoryAsync("Salary");
        await EntryAsync(salary, 1000m, EntryType.Income, new DateOnly(2026, 1, 10));

        var ledger = await ShownLedgerAsync();

        Assert.True(ledger.HasCurve);
        Assert.Equal(Format.FormatMoney(1000m), ledger.CurveEnd);
        Assert.All(ledger.Curve, p => Assert.Equal(1000m, p.Balance));
    }

    [Fact]
    public async Task AnEmptyLedger_HasNoCurve()
    {
        var ledger = await ShownLedgerAsync();

        Assert.False(ledger.HasCurve);
        Assert.Empty(ledger.Curve);
        Assert.Equal(string.Empty, ledger.CurveEnd);
        Assert.Null(ledger.HoverAt(0.5));
    }

    [Fact]
    public async Task Hovering_FindsTheNearestPoint()
    {
        await AHalfYearAsync();
        var ledger = await ShownLedgerAsync();

        var hover = ledger.HoverAt(0.15);

        Assert.NotNull(hover);
        Assert.Equal(Format.FormatMediumDate(June(5)), hover.Date);
        Assert.Equal(Format.FormatMoney(700m), hover.Balance);
        Assert.Equal(ledger.Curve[1].X, hover.X);
    }

    [Fact]
    public async Task AnEntryDatedAhead_IsNotCountedUntilItsDay()
    {
        await AHalfYearAsync();
        var food = await CategoryAsync("Holiday");
        await EntryAsync(food, 30m, date: June(20));

        var ledger = await ShownLedgerAsync();

        // Listed in the table, but not in the balance, and the line stops at today.
        Assert.Contains(ledger.Entries, r => r.Date == June(20));
        Assert.Equal(Format.FormatMoney(650m), ledger.CurveEnd);
        Assert.DoesNotContain(ledger.Curve, p => p.Date > Today);
        Assert.Equal(Today, ledger.Curve[^1].Date);

        // On its day, it counts.
        ledger.Deactivate();
        Clock.Today = June(20);
        await ledger.ActivateAsync();
        Assert.Equal(Format.FormatMoney(620m), ledger.CurveEnd);
    }

    [Fact]
    public async Task ANewEntry_MovesTheLine()
    {
        await AHalfYearAsync();
        var ledger = await ShownLedgerAsync();
        var food = (await Db.Categories.GetActiveCategoriesAsync()).Single(c => c.Name == "Food");
        await EntryAsync(food, 25m, date: June(12));

        Announce(Messages.DataKind.Entries);

        await Until.TrueAsync(ledger, () => !ledger.IsLoading && ledger.CurveEnd == Format.FormatMoney(625m), "the line lowered by € 25");
    }

    [Fact]
    public async Task FoldingTheChart_IsRemembered()
    {
        var ledger = await ShownLedgerAsync();
        Assert.False(ledger.IsChartCollapsed);

        await ledger.ToggleChartCommand.ExecuteAsync(null);

        Assert.True(ledger.IsChartCollapsed);
        var next = await ShownLedgerAsync();
        Assert.True(next.IsChartCollapsed);
    }

    private sealed class RoundedEquality : IEqualityComparer<double>
    {
        public bool Equals(double x, double y) => Math.Abs(x - y) < 1e-6;

        public int GetHashCode(double obj) => 0;
    }

    [Fact]
    public async Task AFittedScale_RunsFromTheLinesLowestToItsHighest_AndIsRemembered()
    {
        var salary = await CategoryAsync("Salary");
        var food = await CategoryAsync("Food");
        await EntryAsync(salary, 10000m, EntryType.Income, new DateOnly(2026, 1, 10));
        await EntryAsync(food, 100m, date: June(5));
        await EntryAsync(food, 100m, date: June(10));

        var ledger = await ShownLedgerAsync();
        Assert.False(ledger.IsScaleFitted);
        Assert.Equal("Scale: from zero", ledger.ScaleText);
        Assert.Equal(Format.FormatMoney(0m), ledger.CurveLow);

        await ledger.ToggleScaleCommand.ExecuteAsync(null);

        // From € 9.800 to € 10.000, with a tenth of that (€ 20) of room above and below.
        Assert.True(ledger.IsScaleFitted);
        Assert.Equal("Scale: fitted", ledger.ScaleText);
        Assert.Equal(Format.FormatMoney(10020m), ledger.CurveHigh);
        Assert.Equal(Format.FormatMoney(9780m), ledger.CurveLow);
        Assert.True(ledger.ZeroLine > 1, "zero lies below the plot");
        Assert.All(ledger.Curve, p => Assert.InRange(p.Y, 0.0, 1.0));
        Assert.Equal("Fitted", await Db.Settings.GetAsync(LedgerViewModel.ScaleKey));

        var again = await ShownLedgerAsync();
        Assert.True(again.IsScaleFitted);
    }

    [Fact]
    public async Task TheOptions_ChooseTheScale_AndTheNoteSaysWhereTheLineStands()
    {
        var food = await CategoryAsync("Food");
        await EntryAsync(food, 100m, date: June(5));
        var ledger = await ShownLedgerAsync();

        // No starting balance and no check: no line of text under the title at all.
        Assert.False(ledger.HasRunningNote);
        Assert.Equal("Add starting balance…", ledger.StartingBalanceMenuText);
        Assert.True(ledger.ScaleFromZeroChosen);

        ledger.ScaleFittedChosen = true;
        await Until.TrueAsync(ledger, () => ledger.IsScaleFitted, "the scale to switch");
        Assert.False(ledger.ScaleFromZeroChosen);
        for (var i = 0; i < 100 && await Db.Settings.GetAsync(LedgerViewModel.ScaleKey) != "Fitted"; i++)
        {
            await Task.Delay(20);
        }

        Assert.Equal("Fitted", await Db.Settings.GetAsync(LedgerViewModel.ScaleKey));

        // A radio button unchecking itself changes nothing; only the other choice does.
        ledger.ScaleFittedChosen = false;
        Assert.True(ledger.IsScaleFitted);
        ledger.ScaleFromZeroChosen = true;
        await Until.TrueAsync(ledger, () => !ledger.IsScaleFitted, "the scale to switch back");

        // A starting balance is the note; a balance check, once there is one, takes its place.
        await Db.StartingBalance.SetAsync(4000m, new DateOnly(2026, 1, 1));
        await Db.BalanceChecks.SaveAsync(4000m, June(6));
        var reloaded = await ShownLedgerAsync();
        Assert.Equal(reloaded.BalanceCheckText, reloaded.RunningNote);
        Assert.Equal("Change starting balance…", reloaded.StartingBalanceMenuText);
    }
}
