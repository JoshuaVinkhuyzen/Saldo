using Saldo.Core.Dtos;
using Saldo.Core.Services;
using Saldo.Core.Tests.TestSupport;

namespace Saldo.Core.Tests;

/// <summary>
/// <see cref="EmergencyFundResult.ForMonths"/>: what the fund's slider shows on every step, worked
/// out from the result already loaded. It must agree to the cent with a full calculation, or the
/// figure would jump when the page next reloads.
/// </summary>
public class EmergencyFundForMonthsTests : IDisposable
{
    private static readonly DateOnly Today = new(2026, 7, 19);

    private readonly SqliteTestDatabase _db = new();

    public EmergencyFundForMonthsTests() => _db.Clock.Today = Today;

    public void Dispose()
    {
        _db.Dispose();
        GC.SuppressFinalize(this);
    }

    private async Task<int> CategoryAsync(string name) => (await _db.Categories.CreateCategoryAsync(name)).Id;

    private Task SpendAsync(int category, DateOnly date, decimal amount, bool oneOff = false) =>
        _db.Entries.AddEntryAsync(new EntryDraft { Date = date, Amount = amount, Type = Enums.EntryType.Expense, CategoryId = category, IsOneTimeBigExpense = oneOff });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EveryNumberOfMonths_AgreesWithAFullCalculation(bool includeOneOffs)
    {
        // Amounts that don't divide evenly by twelve, so the rounding is put to the test.
        var food = await CategoryAsync("Food");
        await SpendAsync(food, Today.AddYears(-2), 1m);
        for (var month = 0; month < 12; month++)
        {
            await SpendAsync(food, Today.AddMonths(-month).AddDays(-2), 1000.07m + month * 3.33m);
        }

        await SpendAsync(food, Today.AddMonths(-4), 2345.67m, oneOff: true);

        var loaded = await _db.EmergencyFund.CalculateTargetAsync(6, includeOneOffs);
        for (var months = EmergencyFundService.MinimumMonths; months <= EmergencyFundService.MaximumMonths; months++)
        {
            var full = await _db.EmergencyFund.CalculateTargetAsync(months, includeOneOffs);
            var quick = loaded.ForMonths(months);

            Assert.Equal(full.TargetAmount, quick.TargetAmount);
            Assert.Equal(months, quick.Months);
            Assert.Equal(full.MonthlyAverage, quick.MonthlyAverage);
            Assert.Equal(full.MonthlyLeftOver, quick.MonthlyLeftOver);
        }
    }

    [Fact]
    public async Task AShortHistory_AgreesWithAFullCalculation_Too()
    {
        // Forty days of entries: the average is taken over the history there is, not twelve months.
        var food = await CategoryAsync("Food");
        await SpendAsync(food, Today.AddDays(-40), 333.33m);
        await SpendAsync(food, Today.AddDays(-10), 101.01m);

        var loaded = await _db.EmergencyFund.CalculateTargetAsync(3);
        Assert.True(loaded.IsShortHistory);
        foreach (var months in new[] { 1, 7, 13, 24 })
        {
            Assert.Equal((await _db.EmergencyFund.CalculateTargetAsync(months)).TargetAmount, loaded.ForMonths(months).TargetAmount);
        }
    }

    [Fact]
    public async Task TheSameMonths_IsTheSameResult()
    {
        var food = await CategoryAsync("Food");
        await SpendAsync(food, Today.AddDays(-3), 50m);

        var loaded = await _db.EmergencyFund.CalculateTargetAsync(6);

        Assert.Same(loaded, loaded.ForMonths(6));
    }
}
