using Saldo.Core.Entities;
using Saldo.Core.Tests.TestSupport;

namespace Saldo.Core.Tests;

/// <summary>
/// A debt begins with its first balance update (bug W-L5, 0.4.0): a later one may not be dated
/// before it, but the first one itself may move earlier, and undo puts anything back as it was.
/// </summary>
public class DebtBalanceDateTests : IDisposable
{
    private static readonly DateOnly Opened = new(2026, 3, 1);

    private readonly SqliteTestDatabase _db = new();

    public void Dispose() => _db.Dispose();

    private async Task<Subcategory> CardAsync()
    {
        await _db.Categories.EnsureFixedCategoriesAsync();
        return await _db.Debts.AddDebtAsync("Credit card", 1000m, Opened, null);
    }

    [Fact]
    public async Task ABalanceUpdateBeforeTheFirst_IsRefused()
    {
        var card = await CardAsync();

        var error = await Assert.ThrowsAsync<UserErrorException>(() => _db.Debts.AddBalanceAsync(card.Id, Opened.AddDays(-1), 0m));

        Assert.Equal("{0} starts with its first balance update, on {1}. Date this one on or after that day, or change the first one's date.", error.Key);
        Assert.Equal(Opened, error.Args[1]);
        Assert.Single(await _db.Debts.GetBalancesAsync(card.Id));
    }

    [Fact]
    public async Task ABalanceUpdateOnOrAfterTheFirst_IsKept()
    {
        var card = await CardAsync();

        await _db.Debts.AddBalanceAsync(card.Id, Opened.AddDays(10), 900m);
        var sameDay = await _db.Debts.AddBalanceAsync(card.Id, Opened, 1100m);

        Assert.True(sameDay.ReplacedExisting);
        Assert.Equal(2, (await _db.Debts.GetBalancesAsync(card.Id)).Count);
    }

    [Fact]
    public async Task TheFirstBalanceUpdate_CanMoveEarlier()
    {
        var card = await CardAsync();
        await _db.Debts.AddBalanceAsync(card.Id, Opened.AddMonths(1), 900m);
        var first = (await _db.Debts.GetBalancesAsync(card.Id)).Single(b => b.Date == Opened);

        await _db.Debts.UpdateBalanceAsync(first.Id, card.Id, Opened.AddMonths(-2), 1200m);

        Assert.Contains(await _db.Debts.GetBalancesAsync(card.Id), b => b.Date == Opened.AddMonths(-2));
    }

    [Fact]
    public async Task ALaterBalanceUpdate_CannotMoveBeforeTheFirst()
    {
        var card = await CardAsync();
        await _db.Debts.AddBalanceAsync(card.Id, Opened.AddMonths(1), 900m);
        var later = (await _db.Debts.GetBalancesAsync(card.Id)).Single(b => b.Date != Opened);

        await Assert.ThrowsAsync<UserErrorException>(() => _db.Debts.UpdateBalanceAsync(later.Id, card.Id, Opened.AddDays(-5), 900m));
        await Assert.ThrowsAsync<UserErrorException>(() => _db.Debts.CheckBalanceDateAsync(card.Id, Opened.AddDays(-5), later.Id));
        await _db.Debts.CheckBalanceDateAsync(card.Id, Opened.AddDays(-5), (await _db.Debts.GetBalancesAsync(card.Id)).Single(b => b.Date == Opened).Id);
    }

    [Fact]
    public async Task UndoingADelete_PutsTheFirstBackWhateverItsDate()
    {
        var card = await CardAsync();
        await _db.Debts.AddBalanceAsync(card.Id, Opened.AddMonths(1), 900m);
        var first = (await _db.Debts.GetBalancesAsync(card.Id)).Single(b => b.Date == Opened);

        var removed = await _db.Debts.DeleteBalanceAsync(first.Id);
        await _db.Debts.RestoreBalanceAsync(removed);

        var balances = await _db.Debts.GetBalancesAsync(card.Id);
        Assert.Equal(2, balances.Count);
        Assert.Contains(balances, b => b.Date == Opened && b.Value == 1000m);
    }
}
