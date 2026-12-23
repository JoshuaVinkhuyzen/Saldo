using Saldo.Core.Dtos;
using Saldo.Core.Entities;
using Saldo.Core.Enums;

namespace Saldo.Core.Tests;

public class EntryFilterTests
{
    private static Entry E(int category, int? sub = null, decimal amount = 10m, EntryType type = EntryType.Expense, bool oneOff = false) =>
        new() { CategoryId = category, SubcategoryId = sub, Amount = amount, Type = type, IsOneTimeBigExpense = oneOff };

    [Fact]
    public void None_matches_everything()
    {
        Assert.True(EntryFilter.None.IsEmpty);
        Assert.True(EntryFilter.None.Matches(E(1)));
        Assert.Equal(0, EntryFilter.None.ActiveCount);
    }

    [Fact]
    public void Categories_and_subcategories_are_one_choice_either_matches()
    {
        // "Food (1), and Car (2) > Fuel (20)"
        var filter = new EntryFilter { CategoryIds = new HashSet<int> { 1 }, SubcategoryIds = new HashSet<int> { 20 } };

        Assert.True(filter.Matches(E(1)));
        Assert.True(filter.Matches(E(1, 11)));
        Assert.True(filter.Matches(E(2, 20)));
        Assert.False(filter.Matches(E(2, 21)));
        Assert.False(filter.Matches(E(2)));
        Assert.Equal(1, filter.ActiveCount);
    }

    [Fact]
    public void Amount_bounds_are_inclusive()
    {
        var filter = new EntryFilter { MinAmount = 10m, MaxAmount = 20m };

        Assert.True(filter.Matches(E(1, amount: 10m)));
        Assert.True(filter.Matches(E(1, amount: 20m)));
        Assert.False(filter.Matches(E(1, amount: 9.99m)));
        Assert.False(filter.Matches(E(1, amount: 20.01m)));
    }

    [Fact]
    public void Set_parts_must_all_match()
    {
        var filter = new EntryFilter { Type = EntryType.Expense, OneOff = true };

        Assert.True(filter.Matches(E(1, oneOff: true)));
        Assert.False(filter.Matches(E(1, oneOff: false)));
        Assert.False(filter.Matches(E(1, type: EntryType.Income, oneOff: true)));
        Assert.Equal(2, filter.ActiveCount);
    }

    [Fact]
    public void OneOff_false_hides_one_offs()
    {
        var filter = new EntryFilter { OneOff = false };

        Assert.True(filter.Matches(E(1)));
        Assert.False(filter.Matches(E(1, oneOff: true)));
    }
}
