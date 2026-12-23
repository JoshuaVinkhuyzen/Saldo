using Saldo.Core;
using Saldo.Core.Dtos;
using Saldo.Core.Enums;
using Saldo.Core.Services;
using Saldo.Presentation.Tests.TestSupport;
using Saldo.Presentation.ViewModels;

namespace Saldo.Presentation.Tests;

/// <summary>
/// The two sliders — the fund's months of coverage and Investments' years ahead — update what the
/// page shows on every step, with no pause and no database read, and remember the choice once it
/// has settled (Joshua, 2026-11-20: "sliders follow the thumb").
/// </summary>
public class SlidersFollowTheThumbTests : ViewModelTest
{
    // Longer than the 900 ms the choice waits before it is written down.
    private static readonly TimeSpan Settled = TimeSpan.FromMilliseconds(1500);

    /// <summary>Counts the calls a page makes, and passes them on to the real service.</summary>
    private sealed class CountingFund(IEmergencyFundService inner) : IEmergencyFundService
    {
        public int Calculations { get; private set; }

        public List<(int Months, bool IncludeOneOffs)> Saved { get; } = [];

        public Task<EmergencyFundResult> CalculateTargetAsync(int months, bool includeOneOffs = false, CancellationToken ct = default)
        {
            Calculations++;
            return inner.CalculateTargetAsync(months, includeOneOffs, ct);
        }

        public Task SaveChoicesAsync(int months, bool includeOneOffs, CancellationToken ct = default)
        {
            Saved.Add((months, includeOneOffs));
            return inner.SaveChoicesAsync(months, includeOneOffs, ct);
        }

        public Task<SavedEstimate> EstimateSavedAsync(CancellationToken ct = default) => inner.EstimateSavedAsync(ct);

        public Task<YearlyRate?> GetSavingsRateAsync(CancellationToken ct = default) => inner.GetSavingsRateAsync(ct);

        public Task<YearlyRate?> SaveSavingsRateAsync(decimal? percent, CancellationToken ct = default) => inner.SaveSavingsRateAsync(percent, ct);

        public Task<bool> GetIncludeOneOffsAsync(CancellationToken ct = default) => inner.GetIncludeOneOffsAsync(ct);

        public Task<int> GetConfiguredMonthsAsync(CancellationToken ct = default) => inner.GetConfiguredMonthsAsync(ct);
    }

    private sealed class CountingSettings(ISettingsService inner) : ISettingsService
    {
        public List<IReadOnlyDictionary<string, string>> Writes { get; } = [];

        public Task SetManyAsync(IReadOnlyDictionary<string, string> values, CancellationToken ct = default)
        {
            Writes.Add(values);
            return inner.SetManyAsync(values, ct);
        }

        public Task<string?> GetAsync(string key, CancellationToken ct = default) => inner.GetAsync(key, ct);

        public Task SetAsync(string key, string value, CancellationToken ct = default) => inner.SetAsync(key, value, ct);

        public Task<T> GetAsync<T>(string key, T defaultValue, CancellationToken ct = default) where T : IParsable<T> => inner.GetAsync(key, defaultValue, ct);

        public Task SetAsync<T>(string key, T value, CancellationToken ct = default) where T : notnull => inner.SetAsync(key, value, ct);

        public Task<IReadOnlyDictionary<string, string>> GetAllAsync(string keyPrefix, CancellationToken ct = default) => inner.GetAllAsync(keyPrefix, ct);
    }

    /// <summary>€ 1.000 of groceries and € 1.250 of salary a month for a year: an average month of € 1.000, € 3.000 saved.</summary>
    private async Task AYearAsync()
    {
        var food = await CategoryAsync("Food");
        var pay = await CategoryAsync("Salary");
        await EntryAsync(food, 1m, date: Today.AddMonths(-18));
        await EntryAsync(pay, 1m, EntryType.Income, Today.AddMonths(-18));
        for (var monthsAgo = 0; monthsAgo < 12; monthsAgo++)
        {
            var date = Today.AddMonths(-monthsAgo).AddDays(-5);
            await EntryAsync(food, 1000m, date: date);
            await EntryAsync(pay, 1250m, EntryType.Income, date);
        }
    }

    private async Task<(EmergencyFundViewModel Page, CountingFund Fund)> FundPageAsync()
    {
        var fund = new CountingFund(Db.EmergencyFund);
        var page = new EmergencyFundViewModel(fund, Db.StartingBalance, Db.BalanceChecks, Dialogs, Format, Clock);
        await page.ActivateAsync();
        return (page, fund);
    }

    [Fact]
    public async Task TheFundsSlider_MovesTheTarget_AtOnce_WithoutReadingAgain()
    {
        await AYearAsync();
        var (page, fund) = await FundPageAsync();
        var readsBefore = fund.Calculations;

        page.Months = 12;

        // No await, no waiting: the figures are already there.
        Assert.Equal(Format.FormatMoney(12_000m), page.TargetText);
        Assert.Equal($"Enough for 12 months at {Format.FormatMoney(1000m)} a month.", page.TargetNote);
        Assert.Equal(12, page.Coverage.Count);
        Assert.Equal("About 3 of your 12 months covered, by Saldo's count.", page.SavedHeadline);
        Assert.Equal($"About {Format.FormatWholeMoney(9000m)} to go.", page.SavedDetail);
        Assert.Equal(readsBefore, fund.Calculations);
    }

    [Fact]
    public async Task TheFundsSlider_FollowsEveryStepOfADrag()
    {
        await AYearAsync();
        var (page, _) = await FundPageAsync();

        // A drag from 1 to 24 without a pause: every step shows its own target.
        for (var months = 1; months <= 24; months++)
        {
            page.Months = months;
            Assert.Equal(Format.FormatMoney(1000m * months), page.TargetText);
            Assert.Equal(months, page.Coverage.Count);
        }
    }

    [Fact]
    public async Task TheFundsSlider_IsRememberedOnce_WhenTheDragHasSettled()
    {
        await AYearAsync();
        var (page, fund) = await FundPageAsync();

        foreach (var months in new[] { 7, 8, 9, 10, 11, 12 })
        {
            page.Months = months;
        }

        Assert.Empty(fund.Saved);
        await Task.Delay(Settled);

        Assert.Equal([(12, false)], fund.Saved);
        Assert.Equal(12, await Db.EmergencyFund.GetConfiguredMonthsAsync());
    }

    [Fact]
    public async Task TheOneOffsSwitch_StillReadsTheEntriesAgain_ForTheMonthsTheSliderIsOn()
    {
        await AYearAsync();
        var food = await CategoryAsync("Fridge");
        await EntryAsync(food, 1200m, date: Today.AddMonths(-2), oneOff: true);
        var (page, _) = await FundPageAsync();

        page.Months = 10;
        page.IncludeOneOffs = true;

        // One-offs change what is counted: 12.000 + 1.200 over the year, an average month of 1.100.
        await Until.TrueAsync(page, () => page.TargetText == Format.FormatMoney(11_000m) && page.MonthlyText == Format.FormatMoney(1100m), "the target with one-offs counted");
        Assert.Equal(Format.FormatMoney(1100m), page.MonthlyText);
    }

    private async Task<(InvestmentViewModel Page, CountingSettings Settings)> InvestmentPageAsync()
    {
        var builtIns = await Db.Categories.EnsureFixedCategoriesAsync();
        var investment = builtIns.Single(c => c.PortfolioCategory == PortfolioCategory.Investment);
        var broker = await SubcategoryAsync(investment, "Broker");
        await EntryAsync(investment, 10_000m, date: Today.AddYears(-1), subcategory: broker);
        await Db.Investments.AddValuationAsync(investment.Id, broker.Id, Today.AddDays(-1), 11_000m);

        var settings = new CountingSettings(Db.Settings);
        var page = new InvestmentViewModel(Db.Investments, Db.Categories, settings, Dialogs, Format, Clock);
        await page.ActivateAsync();
        return (page, settings);
    }

    [Fact]
    public async Task TheYearsSlider_RedrawsTheFutures_AtOnce_OnEveryStep()
    {
        var (page, _) = await InvestmentPageAsync();
        Assert.NotEqual("–", page.ExpectedEnd);

        var seen = new HashSet<string>();
        for (var years = page.MinimumProjectionYears; years <= page.MaximumProjectionYears; years++)
        {
            page.ProjectionYears = years;

            // No waiting: the heading, the end figures and the chart are this step's.
            Assert.Equal($"In {Loc(years)}", page.ProjectionHeading);
            var last = page.Chart.Scenarios[1].Points[^1].Date;
            Assert.Equal(Today.AddYears(years).Year, last.Year);
            Assert.True(seen.Add(page.ExpectedEnd), $"the expected figure moved at {years} years");
        }

        static string Loc(int years) => years == 1 ? "1 year" : $"{years} years";
    }

    [Fact]
    public async Task TheYearsSlider_IsRememberedOnce_WhenTheDragHasSettled()
    {
        var (page, settings) = await InvestmentPageAsync();

        foreach (var years in new[] { 11, 14, 17, 20 })
        {
            page.ProjectionYears = years;
        }

        Assert.Empty(settings.Writes);
        await Task.Delay(Settled);

        var write = Assert.Single(settings.Writes);
        Assert.Equal("20", write[SettingKeys.ProjectionYears]);
    }
}
