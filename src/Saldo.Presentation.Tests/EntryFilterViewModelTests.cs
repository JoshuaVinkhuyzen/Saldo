using Saldo.Core.Dtos;
using Saldo.Core.Enums;
using Saldo.Presentation.Tests.TestSupport;
using Saldo.Presentation.ViewModels;

namespace Saldo.Presentation.Tests;

/// <summary>
/// The Ledger's filter dialog: it edits a copy, and only Apply turns it into a filter. Category
/// and subcategory are one choice; type, an amount range and one-offs are the others.
/// </summary>
public class EntryFilterViewModelTests : ViewModelTest
{
    private int _foodId;
    private int _groceriesId;
    private int _carId;
    private int _fuelId;

    /// <summary>The dialog over Food (Groceries) and Car (Fuel), opened on <paramref name="current"/>.</summary>
    private async Task<EntryFilterViewModel> DialogAsync(EntryFilter? current = null)
    {
        var food = await CategoryAsync("Food");
        var car = await CategoryAsync("Car");
        _foodId = food.Id;
        _carId = car.Id;
        _groceriesId = (await SubcategoryAsync(food, "Groceries")).Id;
        _fuelId = (await SubcategoryAsync(car, "Fuel")).Id;
        var tree = await Db.Categories.GetCategoryTreeAsync();
        return new EntryFilterViewModel(current ?? EntryFilter.None, tree, Format);
    }

    private static Func<bool?> WatchClosing(EntryFilterViewModel dialog)
    {
        bool? closedWith = null;
        dialog.RequestClose += (_, done) => closedWith = done;
        return () => closedWith;
    }

    private static FilterCategoryOption Category(EntryFilterViewModel dialog, string name) => dialog.Categories.Single(c => c.Name == name);

    [Fact]
    public async Task ApplyingNothing_IsNoFilter()
    {
        var dialog = await DialogAsync();
        var closedWith = WatchClosing(dialog);

        dialog.ApplyCommand.Execute(null);

        Assert.True(closedWith());
        Assert.True(dialog.Result.IsEmpty);
        Assert.Equal(string.Empty, dialog.Summary);
    }

    [Fact]
    public async Task EveryPart_IsTurnedIntoTheFilter_AndSpelledOut()
    {
        var dialog = await DialogAsync();
        Category(dialog, "Food").IsSelected = true;
        Category(dialog, "Car").Subcategories.Single().IsSelected = true;
        dialog.TypeChoice = TypeChoice.Expense;
        dialog.MinAmountText = "10";
        dialog.MaxAmountText = "100,50";
        dialog.OneOffChoice = OneOffChoice.Only;

        dialog.ApplyCommand.Execute(null);

        var filter = dialog.Result;
        Assert.Equal([_foodId], filter.CategoryIds);
        Assert.Equal([_fuelId], filter.SubcategoryIds);
        Assert.Equal(EntryType.Expense, filter.Type);
        Assert.Equal(10m, filter.MinAmount);
        Assert.Equal(100.50m, filter.MaxAmount);
        Assert.True(filter.OneOff);
        Assert.Equal(4, filter.ActiveCount);
        Assert.Equal(
            $"Food, Car › Fuel · Expense · {Format.FormatMoney(10m)} – {Format.FormatMoney(100.50m)} · Only one-offs",
            dialog.Summary);
    }

    [Fact]
    public async Task ATickedCategory_AlreadyHoldsItsSubcategories()
    {
        var dialog = await DialogAsync();
        var food = Category(dialog, "Food");
        food.IsSelected = true;
        food.Subcategories.Single().IsSelected = true;

        dialog.ApplyCommand.Execute(null);

        Assert.Equal([_foodId], dialog.Result.CategoryIds);
        Assert.Empty(dialog.Result.SubcategoryIds);
        Assert.Equal("Food", dialog.Summary);
    }

    [Theory]
    [InlineData("10", "", "from € 10,00")]
    [InlineData("", "20", "up to € 20,00")]
    public async Task AnOpenEndedAmountRange_IsSaidThatWay(string min, string max, string summary)
    {
        var dialog = await DialogAsync();
        dialog.MinAmountText = min;
        dialog.MaxAmountText = max;

        dialog.ApplyCommand.Execute(null);

        Assert.Equal(summary, dialog.Summary);
        Assert.Equal(1, dialog.Result.ActiveCount);
    }

    [Fact]
    public async Task MoreThanThreeNames_AreShortened()
    {
        var dialog = await DialogAsync();
        await CategoryAsync("Rent");
        await CategoryAsync("Travel");
        dialog = new EntryFilterViewModel(EntryFilter.None, await Db.Categories.GetCategoryTreeAsync(), Format);
        foreach (var category in dialog.Categories)
        {
            category.IsSelected = true;
        }

        dialog.ApplyCommand.Execute(null);

        Assert.Equal("Car, Food and 2 more", dialog.Summary);
    }

    [Theory]
    [InlineData("abc", "", "The From amount is not an amount Saldo can read.", true, false)]
    [InlineData("-5", "", "The From amount is not an amount Saldo can read.", true, false)]
    [InlineData("", "abc", "The To amount is not an amount Saldo can read.", false, true)]
    [InlineData("100", "10", "The From amount is more than the To amount.", true, true)]
    public async Task AnAmountThatCannotBeUsed_IsMarked_AndTheDialogStaysOpen(
        string min, string max, string message, bool minMarked, bool maxMarked)
    {
        var dialog = await DialogAsync();
        var closedWith = WatchClosing(dialog);
        dialog.MinAmountText = min;
        dialog.MaxAmountText = max;

        dialog.ApplyCommand.Execute(null);

        Assert.Equal(message, dialog.ErrorMessage);
        Assert.Equal(minMarked, dialog.MinAmountInvalid);
        Assert.Equal(maxMarked, dialog.MaxAmountInvalid);
        Assert.Null(closedWith());
        Assert.True(dialog.Result.IsEmpty);
    }

    [Fact]
    public async Task TypingIntoAMarkedBox_ClearsItsMark()
    {
        var dialog = await DialogAsync();
        dialog.MinAmountText = "abc";
        dialog.ApplyCommand.Execute(null);
        Assert.True(dialog.MinAmountInvalid);

        dialog.MinAmountText = "12";

        Assert.False(dialog.MinAmountInvalid);
    }

    [Fact]
    public async Task TheDialog_OpensOnTheFilterThatIsSet()
    {
        var food = await CategoryAsync("Food");
        var car = await CategoryAsync("Car");
        var fuel = await SubcategoryAsync(car, "Fuel");
        var current = new EntryFilter
        {
            CategoryIds = new HashSet<int> { food.Id },
            SubcategoryIds = new HashSet<int> { fuel.Id },
            Type = EntryType.Income,
            MinAmount = 5m,
            MaxAmount = 50m,
            OneOff = false,
        };

        var dialog = new EntryFilterViewModel(current, await Db.Categories.GetCategoryTreeAsync(), Format);

        Assert.True(Category(dialog, "Food").IsSelected);
        Assert.False(Category(dialog, "Car").IsSelected);
        Assert.True(Category(dialog, "Car").Subcategories.Single().IsSelected);
        Assert.Equal(TypeChoice.Income, dialog.TypeChoice);
        Assert.Equal(OneOffChoice.Hide, dialog.OneOffChoice);
        Assert.Equal(Format.FormatAmountForEditing(5m), dialog.MinAmountText);
        Assert.Equal(Format.FormatAmountForEditing(50m), dialog.MaxAmountText);
        Assert.Same(current, dialog.Result);
    }

    [Fact]
    public async Task Cancel_LeavesTheFilterAsItWas()
    {
        var dialog = await DialogAsync();
        var closedWith = WatchClosing(dialog);
        Category(dialog, "Food").IsSelected = true;

        dialog.CancelCommand.Execute(null);

        Assert.False(closedWith());
        Assert.True(dialog.Result.IsEmpty);
    }

    [Fact]
    public async Task ClearAll_UnsetsEveryPart()
    {
        var dialog = await DialogAsync();
        Category(dialog, "Food").IsSelected = true;
        Category(dialog, "Car").Subcategories.Single().IsSelected = true;
        dialog.TypeChoice = TypeChoice.Income;
        dialog.OneOffChoice = OneOffChoice.Hide;
        dialog.MinAmountText = "1";
        dialog.MaxAmountText = "2";
        dialog.SearchText = "fo";

        dialog.ClearAllCommand.Execute(null);
        dialog.ApplyCommand.Execute(null);

        Assert.True(dialog.Result.IsEmpty);
        Assert.Equal(string.Empty, dialog.SearchText);
        Assert.All(dialog.Categories, c => Assert.True(c.IsVisible));
    }

    [Fact]
    public async Task Search_FindsCategoriesAndSubcategories_IgnoringCaseAndAccents()
    {
        var dialog = await DialogAsync();

        // A subcategory's name shows its category, with only the matching subcategory under it.
        dialog.SearchText = "FUEL";
        Assert.False(Category(dialog, "Food").IsVisible);
        Assert.True(Category(dialog, "Car").IsVisible);
        Assert.True(Category(dialog, "Car").Subcategories.Single().IsVisible);

        // A category's own name shows all of its subcategories.
        dialog.SearchText = "fóod";
        Assert.True(Category(dialog, "Food").IsVisible);
        Assert.True(Category(dialog, "Food").Subcategories.Single().IsVisible);
        Assert.False(Category(dialog, "Car").IsVisible);
        Assert.False(dialog.NothingFound);

        dialog.SearchText = "zzz";
        Assert.True(dialog.NothingFound);

        dialog.ClearSearchCommand.Execute(null);
        Assert.False(dialog.NothingFound);
        Assert.All(dialog.Categories, c => Assert.True(c.IsVisible));
    }
}
