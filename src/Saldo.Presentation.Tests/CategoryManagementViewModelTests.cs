using Saldo.Core.Enums;
using Saldo.Presentation.Messages;
using Saldo.Presentation.Tests.TestSupport;
using Saldo.Presentation.ViewModels;

namespace Saldo.Presentation.Tests;

/// <summary>
/// Settings → Categories: creating and renaming (names unique without regard to case, archived
/// ones included), archiving what is in use and deleting what is not, restoring, subcategories,
/// and the built-in Investment and Pension, which can be renamed and recoloured but never go.
/// </summary>
public class CategoryManagementViewModelTests : ViewModelTest
{
    private async Task<CategoryManagementViewModel> TabAsync()
    {
        var tab = new CategoryManagementViewModel(Db.Categories);
        await tab.LoadAsync();
        return tab;
    }

    private static CategoryRowViewModel Row(CategoryManagementViewModel tab, string name) =>
        tab.Categories.Concat(tab.Archived).Single(r => r.Name == name);

    // ---- creating and renaming -----------------------------------------------------------------

    [Fact]
    public async Task AddingACategory_ListsIt_SaysSo_AndTellsTheOtherPages()
    {
        var tab = await TabAsync();
        var heard = new Announcements();
        tab.NewCategoryName = "  Food ";

        await tab.AddCategoryCommand.ExecuteAsync(null);

        Assert.Null(tab.ErrorMessage);
        var food = Row(tab, "Food");
        Assert.Equal("not used yet", food.UsageText);
        Assert.True(food.CanDelete);
        Assert.False(food.CanArchive);
        Assert.Equal("Added “Food”.", tab.StatusMessage);
        Assert.Equal(string.Empty, tab.NewCategoryName);
        Assert.Equal([DataKind.Categories], heard.Heard);
    }

    [Fact]
    public async Task TheList_IsByName()
    {
        await CategoryAsync("rent");
        await CategoryAsync("Food");
        await CategoryAsync("car");

        var tab = await TabAsync();

        Assert.Equal(["car", "Food", "rent"], tab.Categories.Select(r => r.Name));
    }

    [Fact]
    public async Task ANameThatDiffersOnlyInCase_IsAClash()
    {
        await CategoryAsync("Food");
        var tab = await TabAsync();
        var heard = new Announcements();
        tab.NewCategoryName = "FOOD";

        await tab.AddCategoryCommand.ExecuteAsync(null);

        Assert.Equal("A category named “Food” already exists.", tab.ErrorMessage);
        Assert.Null(tab.StatusMessage);
        Assert.Equal("FOOD", tab.NewCategoryName);
        Assert.Single(tab.Categories);
        Assert.Empty(heard.Heard);
    }

    [Fact]
    public async Task AClashWithAnArchivedName_SaysItCanBeRestored()
    {
        var old = await CategoryAsync("Old car");
        await Db.Categories.ArchiveCategoryAsync(old.Id);
        var tab = await TabAsync();
        tab.NewCategoryName = "old CAR";

        await tab.AddCategoryCommand.ExecuteAsync(null);

        Assert.Equal("A category named “Old car” exists but is archived. Restore it in Settings, under Categories.", tab.ErrorMessage);
    }

    [Fact]
    public async Task AnEmptyName_IsRefused()
    {
        var tab = await TabAsync();
        tab.NewCategoryName = "   ";

        await tab.AddCategoryCommand.ExecuteAsync(null);

        Assert.Equal("Enter a name.", tab.ErrorMessage);
    }

    [Fact]
    public async Task Renaming_StoresTheNewName_AndShowsSaveOnlyWhileItDiffers()
    {
        await CategoryAsync("Food");
        var tab = await TabAsync();
        var food = Row(tab, "Food");
        Assert.False(food.IsDirty);

        food.Name = "Groceries ";
        Assert.True(food.IsDirty);
        await tab.SaveCategoryCommand.ExecuteAsync(food);

        Assert.Equal("Saved “Groceries”.", tab.StatusMessage);
        Assert.False(Row(tab, "Groceries").IsDirty);
        Assert.Contains(await Db.Categories.GetActiveCategoriesAsync(), c => c.Name == "Groceries");
    }

    [Fact]
    public async Task RenamingIntoAnotherCategorysName_IsAClash_WhateverTheCase()
    {
        await CategoryAsync("Food");
        await CategoryAsync("Rent");
        var tab = await TabAsync();
        var rent = Row(tab, "Rent");

        rent.Name = "food";
        await tab.SaveCategoryCommand.ExecuteAsync(rent);

        Assert.Equal("A category named “Food” already exists.", tab.ErrorMessage);
        Assert.DoesNotContain(await Db.Categories.GetActiveCategoriesAsync(), c => c.Name == "food");
    }

    [Fact]
    public async Task RenamingToTheSameNameInAnotherCase_IsAllowed()
    {
        await CategoryAsync("food");
        var tab = await TabAsync();
        var food = Row(tab, "food");

        food.Name = "Food";
        await tab.SaveCategoryCommand.ExecuteAsync(food);

        Assert.Null(tab.ErrorMessage);
        Assert.Equal("Food", Assert.Single(tab.Categories).Name);
    }

    [Fact]
    public async Task WhatWasOpen_StaysOpen_AfterAChange()
    {
        await CategoryAsync("Food");
        var tab = await TabAsync();
        tab.ToggleExpandedCommand.Execute(Row(tab, "Food"));
        tab.NewCategoryName = "Rent";

        await tab.AddCategoryCommand.ExecuteAsync(null);

        Assert.True(Row(tab, "Food").IsExpanded);
        Assert.False(Row(tab, "Rent").IsExpanded);
    }

    // ---- colours -------------------------------------------------------------------------------

    [Fact]
    public async Task ASwatch_Recolours()
    {
        await CategoryAsync("Food");
        var tab = await TabAsync();
        var swatch = Row(tab, "Food").Swatches[3];

        await tab.SetColorCommand.ExecuteAsync(swatch);

        Assert.Equal("“Food” has its new colour.", tab.StatusMessage);
        Assert.Equal(swatch.Color, Row(tab, "Food").Color, ignoreCase: true);
    }

    [Fact]
    public async Task ATypedColour_MustLookLikeOne()
    {
        await CategoryAsync("Food");
        var tab = await TabAsync();
        var food = Row(tab, "Food");

        food.Color = "red";
        await tab.ApplyColorCommand.ExecuteAsync(food);
        Assert.Equal("Colour must look like '#rrggbb'.", tab.ErrorMessage);

        food.Color = " #12ab34 ";
        await tab.ApplyColorCommand.ExecuteAsync(food);
        Assert.Null(tab.ErrorMessage);
        Assert.Equal("#12AB34", Row(tab, "Food").Color);
    }

    // ---- archiving, deleting and restoring -----------------------------------------------------

    [Fact]
    public async Task ACategoryInUse_CanBeArchivedButNotDeleted_AndOneNotInUse_TheOtherWayRound()
    {
        var food = await CategoryAsync("Food");
        await CategoryAsync("Spare");
        await EntryAsync(food, 10m);

        var tab = await TabAsync();

        Assert.Equal("1 entry", Row(tab, "Food").UsageText);
        Assert.True(Row(tab, "Food").CanArchive);
        Assert.False(Row(tab, "Food").CanDelete);
        Assert.False(Row(tab, "Spare").CanArchive);
        Assert.True(Row(tab, "Spare").CanDelete);
    }

    [Fact]
    public async Task Archiving_MovesItToTheFoot_AndRestoringBringsItBack()
    {
        var food = await CategoryAsync("Food");
        await EntryAsync(food, 10m);
        await EntryAsync(food, 20m);
        var tab = await TabAsync();
        Assert.False(tab.HasArchived);

        await tab.ArchiveCategoryCommand.ExecuteAsync(Row(tab, "Food"));

        Assert.Equal("“Food” is archived. Its entries keep it; it can be restored below.", tab.StatusMessage);
        Assert.Empty(tab.Categories);
        var archived = Assert.Single(tab.Archived);
        Assert.True(archived.IsArchived);
        Assert.False(archived.CanArchive);
        Assert.False(archived.CanDelete);
        Assert.True(tab.HasArchived);
        Assert.Equal("1 archived category", tab.ArchivedHeading);
        Assert.Empty(await Db.Categories.GetActiveCategoriesAsync());

        tab.ToggleArchivedCommand.Execute(null);
        Assert.True(tab.ShowArchived);

        await tab.RestoreCategoryCommand.ExecuteAsync(archived);

        Assert.Equal("“Food” is back.", tab.StatusMessage);
        Assert.Equal("2 entries", Row(tab, "Food").UsageText);
        Assert.Empty(tab.Archived);
        Assert.False(tab.HasArchived);
        Assert.False(tab.ShowArchived);
    }

    [Fact]
    public async Task DeletingACategoryNotInUse_RemovesItForGood()
    {
        await CategoryAsync("Spare");
        var tab = await TabAsync();

        await tab.DeleteCategoryCommand.ExecuteAsync(Row(tab, "Spare"));

        Assert.Equal("“Spare” is deleted.", tab.StatusMessage);
        Assert.Empty(tab.Categories);
        Assert.Empty(await Db.Categories.GetCategoryTreeAsync(includeArchived: true));
    }

    [Fact]
    public async Task DeletingACategoryInUse_IsRefused()
    {
        var food = await CategoryAsync("Food");
        await EntryAsync(food, 10m);
        var tab = await TabAsync();

        await tab.DeleteCategoryCommand.ExecuteAsync(Row(tab, "Food"));

        Assert.Equal("“Food” is used by entries, so it can't be deleted. Archive it instead.", tab.ErrorMessage);
        Assert.Single(tab.Categories);
    }

    [Fact]
    public async Task ACategoryWhoseEntriesWereDeleted_IsNotInUse()
    {
        var food = await CategoryAsync("Food");
        var entry = await EntryAsync(food, 10m);
        await Db.Entries.DeleteEntryAsync(entry.Id);

        var tab = await TabAsync();

        Assert.True(Row(tab, "Food").CanDelete);
        await tab.DeleteCategoryCommand.ExecuteAsync(Row(tab, "Food"));
        Assert.Null(tab.ErrorMessage);
    }

    // ---- subcategories -------------------------------------------------------------------------

    [Fact]
    public async Task ASubcategory_IsAddedUnderItsCategory()
    {
        await CategoryAsync("Car");
        var tab = await TabAsync();
        var car = Row(tab, "Car");
        car.NewSubcategoryName = " Fuel ";

        await tab.AddSubcategoryCommand.ExecuteAsync(car);

        Assert.Equal("Added “Fuel”.", tab.StatusMessage);
        var fuel = Assert.Single(Row(tab, "Car").Subcategories);
        Assert.Equal("Fuel", fuel.Name);
        Assert.True(fuel.CanDelete);
    }

    [Fact]
    public async Task AnEmptySubcategoryName_IsIgnored()
    {
        await CategoryAsync("Car");
        var tab = await TabAsync();
        var car = Row(tab, "Car");
        car.NewSubcategoryName = "  ";

        await tab.AddSubcategoryCommand.ExecuteAsync(car);

        Assert.Null(tab.ErrorMessage);
        Assert.Null(tab.StatusMessage);
        Assert.Empty(car.Subcategories);
    }

    [Fact]
    public async Task SubcategoryNames_AreUniqueWithinTheirCategory_Only()
    {
        var car = await CategoryAsync("Car");
        await CategoryAsync("Boat");
        await SubcategoryAsync(car, "Fuel");
        var tab = await TabAsync();

        Row(tab, "Car").NewSubcategoryName = "FUEL";
        await tab.AddSubcategoryCommand.ExecuteAsync(Row(tab, "Car"));
        Assert.Equal("A subcategory named “Fuel” already exists under Car.", tab.ErrorMessage);

        Row(tab, "Boat").NewSubcategoryName = "Fuel";
        await tab.AddSubcategoryCommand.ExecuteAsync(Row(tab, "Boat"));
        Assert.Null(tab.ErrorMessage);
        Assert.Single(Row(tab, "Boat").Subcategories);
    }

    [Fact]
    public async Task ASubcategoryClashWithAnArchivedOne_SaysItCanBeRestored()
    {
        var car = await CategoryAsync("Car");
        var fuel = await SubcategoryAsync(car, "Fuel");
        await Db.Categories.ArchiveSubcategoryAsync(fuel.Id);
        var tab = await TabAsync();

        Row(tab, "Car").NewSubcategoryName = "fuel";
        await tab.AddSubcategoryCommand.ExecuteAsync(Row(tab, "Car"));

        Assert.Equal("A subcategory named “Fuel” exists under Car but is archived. Restore it in Settings, under Categories.", tab.ErrorMessage);
    }

    [Fact]
    public async Task ASubcategory_IsRenamed_ArchivedInUse_Restored_AndDeletedWhenUnused()
    {
        var car = await CategoryAsync("Car");
        var fuel = await SubcategoryAsync(car, "Fuel");
        await SubcategoryAsync(car, "Tolls");
        await EntryAsync(car, 50m, subcategory: fuel);
        var tab = await TabAsync();
        SubcategoryRowViewModel Sub(string name) => Row(tab, "Car").Subcategories.Single(s => s.Name == name);

        Assert.True(Sub("Fuel").CanArchive);
        Assert.False(Sub("Fuel").CanDelete);
        Assert.Equal("1 entry", Sub("Fuel").UsageText);

        Sub("Fuel").Name = "Petrol";
        Assert.True(Sub("Petrol").IsDirty);
        await tab.RenameSubcategoryCommand.ExecuteAsync(Sub("Petrol"));
        Assert.Equal("Saved “Petrol”.", tab.StatusMessage);

        await tab.ArchiveSubcategoryCommand.ExecuteAsync(Sub("Petrol"));
        Assert.Equal("“Petrol” is archived. Its entries keep it; it can be restored here.", tab.StatusMessage);
        Assert.True(Sub("Petrol").IsArchived);
        Assert.Equal(["Tolls"], (await Db.Categories.GetSubcategoriesAsync(car.Id)).Select(s => s.Name));

        await tab.RestoreSubcategoryCommand.ExecuteAsync(Sub("Petrol"));
        Assert.False(Sub("Petrol").IsArchived);

        await tab.DeleteSubcategoryCommand.ExecuteAsync(Sub("Petrol"));
        Assert.Equal("“Petrol” is used by entries, so it can't be deleted. Archive it instead.", tab.ErrorMessage);

        await tab.DeleteSubcategoryCommand.ExecuteAsync(Sub("Tolls"));
        Assert.Null(tab.ErrorMessage);
        Assert.Equal(["Petrol"], Row(tab, "Car").Subcategories.Select(s => s.Name));
    }

    // ---- the built-ins -------------------------------------------------------------------------

    [Fact]
    public async Task TheBuiltIns_AreMarked_AndHaveNeitherArchiveNorDelete()
    {
        await Db.Categories.EnsureFixedCategoriesAsync();

        var tab = await TabAsync();

        var investment = Row(tab, "Investment");
        var pension = Row(tab, "Pension");
        Assert.True(investment.IsFixed);
        Assert.Equal("Built in · investments", investment.FixedLabel);
        Assert.Equal("Built in · pension", pension.FixedLabel);
        Assert.All([investment, pension], row =>
        {
            Assert.False(row.CanArchive);
            Assert.False(row.CanDelete);
        });
    }

    [Fact]
    public async Task ABuiltIn_InUse_StillCannotBeArchived()
    {
        var investment = await InvestmentCategoryAsync();
        await EntryAsync(investment, 100m);

        var tab = await TabAsync();

        Assert.False(Row(tab, investment.Name).CanArchive);
    }

    [Fact]
    public async Task ABuiltIn_CanBeRenamedAndRecoloured_AndKeepsItsRole()
    {
        await Db.Categories.EnsureFixedCategoriesAsync();
        var tab = await TabAsync();
        var investment = Row(tab, "Investment");

        investment.Name = "Shares";
        await tab.SaveCategoryCommand.ExecuteAsync(investment);
        await tab.SetColorCommand.ExecuteAsync(Row(tab, "Shares").Swatches[5]);

        Assert.Null(tab.ErrorMessage);
        var shares = Row(tab, "Shares");
        Assert.True(shares.IsFixed);
        Assert.Equal(shares.Swatches[5].Color, shares.Color, ignoreCase: true);
        var stored = (await Db.Categories.GetPortfolioCategoriesAsync(PortfolioCategory.Investment)).Single();
        Assert.Equal("Shares", stored.Name);
    }

    [Fact]
    public async Task ABuiltIn_RefusesToBeArchivedOrDeleted_EvenWhenAsked()
    {
        // The buttons are not there; this is the service's own guard, said in the tab's words.
        await Db.Categories.EnsureFixedCategoriesAsync();
        var tab = await TabAsync();
        const string Refusal = "Investment, Pension and Debt are built in and can't be archived or deleted. Add subcategories to them instead.";

        await tab.ArchiveCategoryCommand.ExecuteAsync(Row(tab, "Investment"));
        Assert.Equal(Refusal, tab.ErrorMessage);

        await tab.DeleteCategoryCommand.ExecuteAsync(Row(tab, "Pension"));
        Assert.Equal(Refusal, tab.ErrorMessage);

        Assert.Equal(3, tab.Categories.Count);
    }

    [Fact]
    public async Task ABuiltIn_TakesSubcategories()
    {
        await Db.Categories.EnsureFixedCategoriesAsync();
        var tab = await TabAsync();
        var investment = Row(tab, "Investment");
        investment.NewSubcategoryName = "Broker";

        await tab.AddSubcategoryCommand.ExecuteAsync(investment);

        Assert.Equal("Broker", Assert.Single(Row(tab, "Investment").Subcategories).Name);
    }

    // ---- the New category / New subcategory dialog ---------------------------------------------

    private async Task<EntryEditViewModel> EntryDialogAsync()
    {
        var dialog = new EntryEditViewModel(Db.Entries, Db.Categories, Dialogs, Format, Clock);
        await dialog.InitializeAsync();
        return dialog;
    }

    [Fact]
    public async Task TheNewCategoryDialog_CreatesTheCategory_AndTheEntryDialogSelectsIt()
    {
        var entry = await EntryDialogAsync();
        NewNameViewModel? asked = null;
        Dialogs.OnShow = async dialog =>
        {
            asked = (NewNameViewModel)dialog;
            asked.Name = " Pets ";
            asked.SelectedColor = asked.Colors[2];
            await asked.SaveCommand.ExecuteAsync(null);
            return true;
        };

        await entry.NewCategoryCommand.ExecuteAsync(null);

        Assert.NotNull(asked);
        Assert.Equal("New category", asked.Title);
        Assert.True(asked.ShowsColors);
        Assert.Equal("Pets", entry.SelectedCategory?.Name);
        var pets = (await Db.Categories.GetActiveCategoriesAsync()).Single(c => c.Name == "Pets");
        Assert.Equal(asked.Colors[2], pets.Color, ignoreCase: true);
    }

    [Fact]
    public async Task TheNewNameDialog_ShowsAClash_AndStaysOpen()
    {
        await CategoryAsync("Food");
        var entry = await EntryDialogAsync();
        NewNameViewModel? asked = null;
        bool? closedWith = null;
        Dialogs.OnShow = async dialog =>
        {
            asked = (NewNameViewModel)dialog;
            asked.RequestClose += (_, done) => closedWith = done;
            asked.Name = "food";
            await asked.SaveCommand.ExecuteAsync(null);
            return closedWith ?? false;
        };

        await entry.NewCategoryCommand.ExecuteAsync(null);

        Assert.Equal("A category named “Food” already exists.", asked?.ErrorMessage);
        Assert.Null(closedWith);
        Assert.Single(await Db.Categories.GetActiveCategoriesAsync());
    }

    [Fact]
    public void TheNewNameDialog_CannotSaveAnEmptyName()
    {
        var created = new List<string>();
        var dialog = new NewNameViewModel("New subcategory", "Under Car", (name, _) =>
        {
            created.Add(name);
            return Task.CompletedTask;
        });

        Assert.False(dialog.SaveCommand.CanExecute(null));
        dialog.Name = "   ";
        Assert.False(dialog.SaveCommand.CanExecute(null));
        dialog.Name = "Fuel";
        Assert.True(dialog.SaveCommand.CanExecute(null));
        Assert.False(dialog.ShowsColors);
        Assert.False(dialog.ShowsParents);
        Assert.Equal("Under Car", dialog.Context);
    }

    [Fact]
    public async Task TheNewSubcategoryDialog_CreatesItUnderTheChosenCategory()
    {
        var car = await CategoryAsync("Car");
        var entry = await EntryDialogAsync();
        entry.SelectedCategory = entry.AvailableCategories.Single(c => c.Id == car.Id);
        Dialogs.OnShow = async dialog =>
        {
            var name = (NewNameViewModel)dialog;
            Assert.Equal("Under Car", name.Context);
            name.Name = "Fuel";
            await name.SaveCommand.ExecuteAsync(null);
            return true;
        };

        await entry.NewSubcategoryCommand.ExecuteAsync(null);

        Assert.Equal("Fuel", entry.SelectedSubcategory?.Name);
        Assert.Equal(["Fuel"], (await Db.Categories.GetSubcategoriesAsync(car.Id)).Select(s => s.Name));
    }

    [Fact]
    public async Task CancellingTheNewNameDialog_CreatesNothing()
    {
        var entry = await EntryDialogAsync();
        Dialogs.OnShow = dialog =>
        {
            var name = (NewNameViewModel)dialog;
            name.Name = "Pets";
            name.CancelCommand.Execute(null);
            return Task.FromResult(false);
        };

        await entry.NewCategoryCommand.ExecuteAsync(null);

        Assert.Empty(await Db.Categories.GetActiveCategoriesAsync());
    }
}
