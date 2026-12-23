using System.Text.Json;
using Saldo.Core.Analytics;
using Saldo.Core.Dtos;
using Saldo.Core.Enums;
using Saldo.Core.Services;
using Saldo.Core.Tests.TestSupport;

namespace Saldo.Core.Tests;

/// <summary>
/// Balance checks (0.5.0): "on this date all my money together is € X". The running total on that
/// day is the check, and counts on from it; neither income nor expense, a check is in the running
/// total and the fund's guess at what is saved, and in nothing else.
/// </summary>
public sealed class BalanceCheckTests : IDisposable
{
    private static readonly DateOnly Today = new(2026, 11, 24);

    private readonly SqliteTestDatabase _db = new();
    private readonly BalanceCheckService _sut;
    private int _salary;
    private int _home;

    public BalanceCheckTests()
    {
        _db.Clock.Today = Today;
        _sut = _db.BalanceChecks;
    }

    public void Dispose() => _db.Dispose();

    private static DateOnly Nov(int day) => new(2026, 11, day);

    private async Task CategoriesAsync()
    {
        _salary = (await _db.Categories.CreateCategoryAsync("Salary")).Id;
        _home = (await _db.Categories.CreateCategoryAsync("Home")).Id;
    }

    private Task<Entities.Entry> In(DateOnly date, decimal amount) =>
        _db.Entries.AddEntryAsync(new EntryDraft { Date = date, Amount = amount, Type = EntryType.Income, CategoryId = _salary });

    private Task<Entities.Entry> Out(DateOnly date, decimal amount) =>
        _db.Entries.AddEntryAsync(new EntryDraft { Date = date, Amount = amount, Type = EntryType.Expense, CategoryId = _home });

    private async Task<Dictionary<DateOnly, decimal>> LineAsync() =>
        (await _db.Analytics.GetCumulativeAsync()).Points.ToDictionary(p => p.Date, p => p.Running);

    /// <summary>€ 1.000 in on the 2nd, € 100 out on the 5th, 10th and 20th.</summary>
    private async Task AMonthAsync()
    {
        await CategoriesAsync();
        await In(Nov(2), 1_000m);
        await Out(Nov(5), 100m);
        await Out(Nov(10), 100m);
        await Out(Nov(20), 100m);
    }

    // ---- the running total ----------------------------------------------------------------------

    [Fact]
    public async Task Without_a_check_the_running_total_is_as_it_always_was()
    {
        await AMonthAsync();
        await _db.StartingBalance.SetAsync(500m, Nov(1));

        var line = await LineAsync();
        Assert.Equal(500m, line[Nov(1)]);
        Assert.Equal(1_500m, line[Nov(2)]);
        Assert.Equal(1_200m, line[Nov(20)]);
        Assert.All((await _db.Analytics.GetCumulativeAsync()).Points, p => Assert.Null(p.Check));
    }

    [Fact]
    public async Task A_check_between_entries_is_that_days_total_and_the_line_counts_on_from_it()
    {
        await AMonthAsync();
        await _sut.SaveAsync(1_000m, Nov(12));

        var series = await _db.Analytics.GetCumulativeAsync();
        var line = series.Points.ToDictionary(p => p.Date, p => p.Running);
        Assert.Equal(900m, line[Nov(5)]);
        Assert.Equal(800m, line[Nov(10)]);
        Assert.Equal(1_000m, line[Nov(12)]);
        Assert.Equal(900m, line[Nov(20)]);

        var check = series.Points.Single(p => p.Check is not null);
        Assert.Equal(Nov(12), check.Date);
        Assert.Equal(800m, check.Check!.Counted);
        Assert.Equal(200m, check.Check.Difference);
    }

    [Fact]
    public async Task A_check_includes_its_own_day()
    {
        await AMonthAsync();
        await _sut.SaveAsync(950m, Nov(10));

        var point = (await _db.Analytics.GetCumulativeAsync()).Points.Single(p => p.Date == Nov(10));
        Assert.Equal(950m, point.Running);
        Assert.Equal(800m, point.Check!.Counted); // the 10th's expense was counted before the check
        Assert.Equal(850m, (await LineAsync())[Nov(20)]);
    }

    [Fact]
    public async Task A_check_before_every_entry_starts_the_line_like_a_starting_balance()
    {
        await AMonthAsync();
        await _sut.SaveAsync(4_000m, Nov(1));

        var line = await LineAsync();
        Assert.Equal(4_000m, line[Nov(1)]);
        Assert.Equal(5_000m, line[Nov(2)]);
        Assert.Equal(4_700m, line[Nov(20)]);
    }

    [Fact]
    public async Task A_check_after_every_entry_ends_the_line_on_it()
    {
        await AMonthAsync();
        await _sut.SaveAsync(777m, Nov(22));

        var series = await _db.Analytics.GetCumulativeAsync();
        Assert.Equal(777m, series.Closing);
        Assert.Equal(700m, series.Points[^1].Check!.Counted);
    }

    [Fact]
    public async Task The_latest_check_on_or_before_a_day_decides_it()
    {
        await AMonthAsync();
        await _sut.SaveAsync(2_000m, Nov(3));
        await _sut.SaveAsync(3_000m, Nov(15));

        var line = await LineAsync();
        Assert.Equal(1_000m, line[Nov(2)]);
        Assert.Equal(2_000m, line[Nov(3)]);
        Assert.Equal(1_800m, line[Nov(10)]);
        Assert.Equal(3_000m, line[Nov(15)]);
        Assert.Equal(2_900m, line[Nov(20)]);

        var counted = (await _sut.GetAllAsync()).ToDictionary(c => c.Date);
        Assert.Equal(1_000m, counted[Nov(3)].Counted);
        Assert.Equal(1_800m, counted[Nov(15)].Counted);
        Assert.Equal(Nov(15), (await _sut.GetAllAsync())[0].Date); // newest first
    }

    [Fact]
    public async Task An_entry_added_later_before_a_check_shows_before_it_and_changes_nothing_after()
    {
        await AMonthAsync();
        await _sut.SaveAsync(800m, Nov(12)); // Saldo counted 800: the check agrees
        var after = (await LineAsync())[Nov(20)];

        // The forgotten entry, found and entered afterwards.
        await Out(Nov(8), 120m);

        var line = await LineAsync();
        Assert.Equal(680m, line[Nov(10)]);
        Assert.Equal(800m, line[Nov(12)]);
        Assert.Equal(after, line[Nov(20)]);
        var check = Assert.Single(await _sut.GetAllAsync());
        Assert.Equal(680m, check.Counted);
        Assert.Equal(120m, check.Difference);
    }

    [Fact]
    public async Task An_entry_dated_on_the_check_day_is_inside_the_check()
    {
        await AMonthAsync();
        await _sut.SaveAsync(900m, Nov(12));
        await In(Nov(12), 50m);

        var line = await LineAsync();
        Assert.Equal(900m, line[Nov(12)]);
        Assert.Equal(800m, line[Nov(20)]);
    }

    // ---- what is saved ------------------------------------------------------------------------

    [Fact]
    public async Task The_funds_guess_counts_from_the_latest_check_and_agrees_with_the_line()
    {
        await AMonthAsync();
        await _db.StartingBalance.SetAsync(500m, Nov(1));
        await _sut.SaveAsync(5_230m, Nov(12));
        await Out(Nov(30), 1_000m); // dated ahead: not yet

        var saved = await _db.EmergencyFund.EstimateSavedAsync();

        Assert.True(saved.HasCheck);
        Assert.Equal(new CheckBasis(Nov(12), 5_230m, -100m), saved.LatestCheck! with { Parts = [] });
        Assert.Equal(5_130m, saved.Amount);
        Assert.Equal((await _db.Analytics.GetCumulativeAsync(null, Today)).Closing, saved.Amount);
    }

    [Fact]
    public async Task A_check_alone_is_something_to_guess_from()
    {
        await _sut.SaveAsync(3_000m, Nov(20));

        var saved = await _db.EmergencyFund.EstimateSavedAsync();
        Assert.True(saved.HasAnything);
        Assert.False(saved.HasEntries);
        Assert.Equal(3_000m, saved.Amount);
    }

    [Fact]
    public async Task Without_a_check_the_guess_is_as_before()
    {
        await AMonthAsync();
        await _db.StartingBalance.SetAsync(500m, Nov(1));

        var saved = await _db.EmergencyFund.EstimateSavedAsync();
        Assert.Null(saved.LatestCheck);
        Assert.Equal(1_200m, saved.Amount);
    }

    // ---- neither income nor expense -------------------------------------------------------------

    [Fact]
    public async Task A_check_changes_no_figure_but_the_running_total()
    {
        await TransferSupport.SeedAsync(_db);
        _db.Clock.Today = new DateOnly(2026, 6, 15);
        var before = await FiguresAsync();
        var savedBefore = (await _db.EmergencyFund.EstimateSavedAsync()).Amount;

        await _db.BalanceChecks.SaveAsync(123_456.78m, new DateOnly(2026, 2, 14));
        await _db.BalanceChecks.SaveAsync(9.99m, new DateOnly(2026, 6, 1));

        Assert.Equal(before, await FiguresAsync());
        Assert.NotEqual(savedBefore, (await _db.EmergencyFund.EstimateSavedAsync()).Amount);
    }

    /// <summary>Analytics, the Ledger's totals, the fund's average month, Investments and Debt, as text.</summary>
    private async Task<string> FiguresAsync()
    {
        var years = await _db.Analytics.GetYearsWithDataAsync();
        var figures = new List<object>();
        foreach (int? year in years.Cast<int?>().Append(null))
        {
            foreach (var grouping in Enum.GetValues<TimeGranularity>())
            {
                figures.Add(await _db.Analytics.GetOverviewAsync(year, grouping));
            }
        }

        var entries = await _db.Entries.GetEntriesAsync(DateOnly.MinValue, DateOnly.MaxValue);
        figures.Add(LedgerSummary.Of(entries));
        figures.Add(await _db.EmergencyFund.CalculateTargetAsync(6, false));
        figures.Add(await _db.EmergencyFund.CalculateTargetAsync(6, true));
        figures.Add(await _db.Investments.GetPortfolioOverviewAsync(null));
        figures.Add(await _db.Debts.GetOverviewAsync(null));
        return JsonSerializer.Serialize(figures, new JsonSerializerOptions { WriteIndented = false });
    }

    // ---- the rules ----------------------------------------------------------------------------

    [Fact]
    public async Task It_is_stored_with_an_identity_for_sync()
    {
        var saved = await _sut.SaveAsync(1_234.565m, Nov(20));
        Assert.Equal(1_234.57m, saved.Amount);

        await using var context = await _db.ContextFactory.CreateDbContextAsync();
        var row = Assert.Single(context.BalanceChecks);
        Assert.NotEqual(Guid.Empty, row.Uid);
        Assert.NotEqual(default, row.ModifiedUtc);
        Assert.NotEqual(default, row.CreatedUtc);
    }

    [Fact]
    public async Task It_is_never_dated_ahead_nor_before_1900_nor_below_zero()
    {
        await Assert.ThrowsAsync<UserErrorException>(() => _sut.SaveAsync(1m, Today.AddDays(1)));
        await Assert.ThrowsAsync<UserErrorException>(() => _sut.SaveAsync(1m, new DateOnly(1899, 12, 31)));
        await Assert.ThrowsAsync<UserErrorException>(() => _sut.SaveAsync(-1m, Today));
        await _sut.SaveAsync(0m, Today);
        Assert.Single(await _sut.GetAllAsync());
    }

    [Fact]
    public async Task It_is_never_before_the_starting_balance_nor_the_starting_balance_after_it()
    {
        await _db.StartingBalance.SetAsync(500m, Nov(10));
        await Assert.ThrowsAsync<UserErrorException>(() => _sut.SaveAsync(1m, Nov(9)));

        await _sut.SaveAsync(600m, Nov(10)); // the same day is fine: the check closes it
        await Assert.ThrowsAsync<UserErrorException>(() => _db.StartingBalance.SetAsync(500m, Nov(11)));
        await _db.StartingBalance.SetAsync(400m, Nov(3));
        Assert.Equal(Nov(10), await _db.StartingBalance.SuggestDateAsync());
    }

    [Fact]
    public async Task One_per_day_saving_on_a_day_that_has_one_replaces_it_and_undo_puts_it_back()
    {
        await AMonthAsync();
        var first = await _sut.SaveAsync(1_000m, Nov(12));
        var uid = await UidAsync();

        var preview = await _sut.PreviewAsync(Nov(12));
        Assert.Equal(800m, preview.Counted);
        Assert.Equal(1_000m, preview.Existing!.Amount);

        var second = await _sut.SaveAsync(1_100m, Nov(12));
        Assert.Equal(first.Id, second.Id);
        Assert.Equal(1_000m, second.Replaced!.Amount);
        Assert.Equal(800m, second.Counted);
        Assert.Equal(300m, second.Difference);
        Assert.Equal(1_100m, Assert.Single(await _sut.GetAllAsync()).Amount);
        Assert.Equal(uid, await UidAsync());

        await _sut.UndoSaveAsync(second);
        Assert.Equal(1_000m, Assert.Single(await _sut.GetAllAsync()).Amount);

        await _sut.UndoSaveAsync(first);
        Assert.Empty(await _sut.GetAllAsync());
    }

    [Fact]
    public async Task A_check_can_be_changed_and_undo_puts_it_back()
    {
        await AMonthAsync();
        var saved = await _sut.SaveAsync(1_000m, Nov(12));

        var changed = await _sut.SaveAsync(700m, Nov(6), saved.Id);
        Assert.Null(changed.Replaced);
        Assert.Equal(900m, changed.Counted);
        var check = Assert.Single(await _sut.GetAllAsync());
        Assert.Equal((Nov(6), 700m), (check.Date, check.Amount));

        await _sut.UndoSaveAsync(changed);
        check = Assert.Single(await _sut.GetAllAsync());
        Assert.Equal((Nov(12), 1_000m), (check.Date, check.Amount));
    }

    [Fact]
    public async Task A_check_moved_onto_anothers_day_replaces_it_and_undo_brings_both_back()
    {
        await AMonthAsync();
        var a = await _sut.SaveAsync(1_000m, Nov(12));
        await _sut.SaveAsync(500m, Nov(21));
        var otherUid = await UidAsync(Nov(21));

        var moved = await _sut.SaveAsync(450m, Nov(21), a.Id);
        Assert.Equal(500m, moved.Replaced!.Amount);
        var only = Assert.Single(await _sut.GetAllAsync());
        Assert.Equal((Nov(21), 450m), (only.Date, only.Amount));

        await _sut.UndoSaveAsync(moved);
        var both = (await _sut.GetAllAsync()).ToDictionary(c => c.Date, c => c.Amount);
        Assert.Equal(new Dictionary<DateOnly, decimal> { [Nov(12)] = 1_000m, [Nov(21)] = 500m }, both);
        Assert.Equal(otherUid, await UidAsync(Nov(21)));
    }

    [Fact]
    public async Task A_removed_check_comes_back_whole_with_undo()
    {
        await AMonthAsync();
        var saved = await _sut.SaveAsync(1_000m, Nov(12));
        var uid = await UidAsync();

        var removed = await _sut.DeleteAsync(saved.Id);
        Assert.Empty(await _sut.GetAllAsync());
        Assert.Equal(800m, (await _db.Analytics.GetCumulativeAsync(null, Nov(12))).Closing);

        await using (var context = await _db.ContextFactory.CreateDbContextAsync())
        {
            Assert.Contains(context.DeletedRecords, d => d.Uid == uid && d.Kind == "BalanceChecks");
        }

        await _sut.RestoreAsync(removed);
        Assert.Equal(1_000m, Assert.Single(await _sut.GetAllAsync()).Amount);
        Assert.Equal(uid, await UidAsync());
        await using (var context = await _db.ContextFactory.CreateDbContextAsync())
        {
            Assert.DoesNotContain(context.DeletedRecords, d => d.Uid == uid);
        }
    }

    [Fact]
    public async Task Undo_of_a_removal_keeps_a_check_saved_on_that_day_since()
    {
        var saved = await _sut.SaveAsync(1_000m, Nov(12));
        var removed = await _sut.DeleteAsync(saved.Id);
        await _sut.SaveAsync(2_000m, Nov(12));

        await Assert.ThrowsAsync<UserErrorException>(() => _sut.RestoreAsync(removed));
        Assert.Equal(2_000m, Assert.Single(await _sut.GetAllAsync()).Amount);
    }

    private async Task<Guid> UidAsync(DateOnly? day = null)
    {
        await using var context = await _db.ContextFactory.CreateDbContextAsync();
        return context.BalanceChecks.Single(c => day == null || c.Date == day).Uid;
    }
}
