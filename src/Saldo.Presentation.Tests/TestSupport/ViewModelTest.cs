using CommunityToolkit.Mvvm.Messaging;
using Saldo.Core.Dtos;
using Saldo.Core.Entities;
using Saldo.Core.Enums;
using Saldo.Core.Formatting;
using Saldo.Core.Tests.TestSupport;
using Saldo.Presentation.Messages;

namespace Saldo.Presentation.Tests.TestSupport;

/// <summary>
/// What a view model test stands on: a real, migrated SQLite database in its own temp folder with
/// the real services on it, a clock the test sets, the formatter with its defaults
/// (<c>€ 1.000,00</c>, <c>2026-06-15</c>), and stand-ins for the three things only a platform can
/// do. No window, no WPF.
/// </summary>
public abstract class ViewModelTest : IDisposable
{
    protected static readonly DateOnly Today = SqliteTestDatabase.DefaultToday;

    protected SqliteTestDatabase Db { get; } = new();

    protected FakeDateTimeProvider Clock => Db.Clock;

    protected IValueFormatter Format { get; } = new ValueFormatter(FormatSettings.Default);

    protected FakeDialogService Dialogs { get; } = new();

    protected FakePlatformService Platform { get; } = new();

    protected FakeThemeService Theme { get; } = new();

    protected async Task<Category> CategoryAsync(string name) => await Db.Categories.CreateCategoryAsync(name);

    /// <summary>The built-in Investment category, made the way the app makes it at startup.</summary>
    protected async Task<Category> InvestmentCategoryAsync() =>
        (await Db.Categories.EnsureFixedCategoriesAsync()).Single(c => c.PortfolioCategory == PortfolioCategory.Investment);

    protected async Task<Entry> EntryAsync(
        Category category,
        decimal amount,
        EntryType type = EntryType.Expense,
        DateOnly? date = null,
        bool openingBalance = false,
        Subcategory? subcategory = null,
        bool oneOff = false,
        string? description = null) =>
        await Db.Entries.AddEntryAsync(new EntryDraft
        {
            Date = date ?? Today,
            Amount = amount,
            Type = type,
            CategoryId = category.Id,
            SubcategoryId = subcategory?.Id,
            IsOpeningBalance = openingBalance,
            IsOneTimeBigExpense = oneOff,
            Description = description,
        });

    protected async Task<Subcategory> SubcategoryAsync(Category category, string name) =>
        await Db.Categories.CreateSubcategoryAsync(category.Id, name);

    /// <summary>Says that stored data changed, as the app does after every write.</summary>
    protected static void Announce(DataKind kind) => WeakReferenceMessenger.Default.Send(new DataChangedMessage(kind));

    public void Dispose()
    {
        // Pages listen for changes for as long as they live; one left over from this test must
        // not answer the next test's messages.
        WeakReferenceMessenger.Default.Reset();

        // A view model may still be writing down a choice it was given a moment ago (it waits
        // until a slider has settled). That write fails quietly once the database is gone, but
        // the folder cannot be removed while it is under way.
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                Db.Dispose();
                break;
            }
            catch (IOException) when (attempt < 20)
            {
                Thread.Sleep(100);
            }
        }

        GC.SuppressFinalize(this);
    }
}
