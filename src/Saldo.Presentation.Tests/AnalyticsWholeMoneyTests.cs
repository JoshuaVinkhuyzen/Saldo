using Saldo.Core.Analytics;
using Saldo.Core.Enums;
using Saldo.Core.Formatting;
using Saldo.Presentation.Tests.TestSupport;
using Saldo.Presentation.ViewModels;

namespace Saldo.Presentation.Tests;

/// <summary>
/// Analytics in 0.4.0: the pivot's whole-numbers form keeps the currency (W-H1, Joshua's report),
/// and an empty ledger opens on All years as All years should look (W-L3).
/// </summary>
public class AnalyticsWholeMoneyTests : ViewModelTest
{
    private async Task<AnalyticsViewModel> PageAsync()
    {
        var page = new AnalyticsViewModel(Db.Analytics, Format, Clock);
        await page.ActivateAsync();
        return page;
    }

    [Fact]
    public async Task WholeNumbers_KeepTheSymbol_InEveryCell_TheTotals_AndTheGrandTotal()
    {
        var food = await CategoryAsync("Food");
        var pay = await CategoryAsync("Salary");
        await EntryAsync(food, 1580.40m, date: new DateOnly(Today.Year, 2, 3));
        await EntryAsync(pay, 2500.50m, EntryType.Income, new DateOnly(Today.Year, 2, 25));

        var page = await PageAsync();

        var foodRow = page.Rows.Single(r => r.Name == "Food");
        var february = page.ColumnHeaders.IndexOf("Feb");
        Assert.True(february >= 0, string.Join(", ", page.ColumnHeaders));
        Assert.Equal("-€ 1.580", foodRow.Cells[february].Compact);
        Assert.Equal("-€ 1.580", foodRow.Total.Compact);
        Assert.Equal("-€ 1.580,40", foodRow.Cells[february].Exact);
        Assert.Equal("€ 920", page.ColumnTotals[february].Compact);
        Assert.Equal("€ 920", page.GrandTotalCell.Compact);

        // The totals row has the exact amount for its tooltip too (W-L1).
        Assert.Equal("€ 920,10", page.ColumnTotals[february].Exact);
        Assert.Equal("€ 920,10", page.GrandTotalCell.Exact);

        // A month without entries stays empty, not "€ 0".
        var march = page.ColumnHeaders.IndexOf("Mar");
        if (march >= 0)
        {
            Assert.Equal(string.Empty, foodRow.Cells[march].Compact);
        }
    }

    [Fact]
    public void WholeNumbers_FollowWhereTheUserPutsTheSymbol()
    {
        var format = new ValueFormatter(FormatSettings.Default with { CurrencySymbol = "kr", SymbolBeforeAmount = false, DecimalSeparator = ",", GroupSeparator = " " });

        var cell = new PivotCell(-12345.5m, format);

        Assert.Equal("-12 346 kr", cell.Compact);
        Assert.Equal("-12 345,50 kr", cell.Full);
    }

    [Fact]
    public async Task AnEmptyLedger_OpensOnAllYears_WithoutGroupBy_AndSaysNothingIsRecordedYet()
    {
        var page = await PageAsync();

        Assert.Null(page.SelectedYear);
        Assert.False(page.ShowColumnsPicker);
        Assert.Equal(TimeGranularity.Year, page.Columns);
        Assert.False(page.HasRows);
        Assert.Equal("Nothing recorded yet.", page.EmptyText);
    }

    [Fact]
    public async Task ALedgerWithEntries_StillOpensOnThisYear_WithGroupBy()
    {
        var food = await CategoryAsync("Food");
        await EntryAsync(food, 10m);

        var page = await PageAsync();

        Assert.Equal(Today.Year, page.SelectedYear);
        Assert.True(page.ShowColumnsPicker);
        Assert.Equal(TimeGranularity.Month, page.Columns);
        Assert.Equal("Nothing recorded for this year.", page.EmptyText);
    }

    [Fact]
    public async Task TheFirstEntry_AfterAnEmptyStart_ShowsInAllYears()
    {
        var page = await PageAsync();
        var food = await CategoryAsync("Food");
        await EntryAsync(food, 10m);

        Announce(Saldo.Presentation.Messages.DataKind.Entries);
        await Until.TrueAsync(page, () => page.HasRows, "the entry in the table");

        Assert.Null(page.SelectedYear);
        Assert.Equal(TimeGranularity.Year, page.Columns);
        Assert.Equal([Today.Year.ToString(System.Globalization.CultureInfo.InvariantCulture)], page.ColumnHeaders);
    }
}
