using Saldo.Core.Dtos;
using Saldo.Core.Enums;
using Saldo.Core.Formatting;
using Saldo.Core.Safety;
using Saldo.Core.Services;
using Saldo.Core.Transfer;

namespace Saldo.Core.Tests.TestSupport;

/// <summary>
/// A database's rows the way an export and an import see them: by their Uid, with the integer ids
/// (which only mean something inside one file) replaced by the Uid they point at. Two databases
/// with the same view hold the same ledger, value for value.
/// </summary>
public sealed class UidView
{
    private static readonly string[] Tables = ["Categories", "Subcategories", "Entries", "PortfolioValuations", "StartingBalances", "BalanceChecks"];

    public Dictionary<string, Dictionary<string, Dictionary<string, string?>>> Rows { get; } = [];

    public Dictionary<string, string?> Settings { get; } = [];

    public static UidView Of(string path, bool includeDeleted = false)
    {
        var inventory = DatabaseInventory.Read(path);
        var view = new UidView();
        var uidOf = new Dictionary<(string Table, string Id), string?>();
        foreach (var table in Tables)
        {
            foreach (var (id, row) in inventory.Table(table)?.Rows ?? new Dictionary<string, IReadOnlyDictionary<string, string?>>())
            {
                uidOf[(table, id)] = row["Uid"];
            }
        }

        foreach (var table in Tables)
        {
            var rows = new Dictionary<string, Dictionary<string, string?>>();
            foreach (var row in inventory.Table(table)?.Rows.Values ?? [])
            {
                if (!includeDeleted && table == "Entries" && row["IsDeleted"] == "1")
                {
                    continue;
                }

                var values = new Dictionary<string, string?>();
                foreach (var (column, value) in row)
                {
                    switch (column)
                    {
                        case "Id" or "HoldingKey":
                            break;
                        case "CategoryId":
                            values["Category"] = value is null ? null : uidOf[("Categories", value)];
                            break;
                        case "SubcategoryId":
                            values["Subcategory"] = value is null ? null : uidOf[("Subcategories", value)];
                            break;
                        default:
                            values[column] = value;
                            break;
                    }
                }

                rows[row["Uid"]!] = values;
            }

            view.Rows[table] = rows;
        }

        foreach (var (key, value) in inventory.Settings.Where(s => SaldoExport.SettingIsCarried(s.Key)))
        {
            view.Settings[key] = value;
        }

        return view;
    }

    /// <summary>Every way <paramref name="actual"/> differs from this one; empty when they hold the same.</summary>
    public List<string> Differences(UidView actual, Func<string, string, string, bool>? excuse = null)
    {
        var differences = new List<string>();
        foreach (var (table, rows) in Rows)
        {
            var other = actual.Rows[table];
            foreach (var (uid, row) in rows)
            {
                if (!other.TryGetValue(uid, out var otherRow))
                {
                    differences.Add($"{table} {uid}: missing");
                    continue;
                }

                foreach (var (column, value) in row)
                {
                    if (otherRow.GetValueOrDefault(column) != value && excuse?.Invoke(table, uid, column) != true)
                    {
                        differences.Add($"{table} {uid}.{column}: {value} became {otherRow.GetValueOrDefault(column)}");
                    }
                }
            }

            differences.AddRange(other.Keys.Where(k => !rows.ContainsKey(k)).Select(k => $"{table} {k}: added"));
        }

        foreach (var (key, value) in Settings)
        {
            if (actual.Settings.GetValueOrDefault(key) != value)
            {
                differences.Add($"setting {key}: {value} became {actual.Settings.GetValueOrDefault(key)}");
            }
        }

        return differences;
    }
}

/// <summary>A ledger with every kind of row, made through the services, and the steps of a round trip.</summary>
public static class TransferSupport
{
    /// <summary>
    /// Categories (archived and recoloured too), subcategories (one archived), entries of every kind
    /// (one-offs, an opening balance, a refund, one deleted, one dated ahead, a long description with
    /// a comma, a quote and a line break), valuations, two debts with balance updates and repayments,
    /// a starting balance, and changed settings.
    /// </summary>
    public static async Task SeedAsync(SqliteTestDatabase db)
    {
        var categories = db.Categories;
        var entries = db.Entries;
        var fixedOnes = await categories.EnsureFixedCategoriesAsync("Beleggen", "Pensioen", "Schulden");
        var (investment, pension) = (fixedOnes[0], fixedOnes[1]);
        await categories.SetCategoryColorAsync(investment.Id, "#123456");

        var salary = await categories.CreateCategoryAsync("Salary");
        var food = await categories.CreateCategoryAsync("Food", "#AA3300");
        var travel = await categories.CreateCategoryAsync("Travel");
        var gifts = await categories.CreateCategoryAsync("Gifts");
        await categories.CreateCategoryAsync("Never used");
        var groceries = await categories.CreateSubcategoryAsync(food.Id, "Groceries");
        var lunch = await categories.CreateSubcategoryAsync(food.Id, "Lunch");
        var hotels = await categories.CreateSubcategoryAsync(travel.Id, "Hotels");
        var index = await categories.CreateSubcategoryAsync(investment.Id, "Index fund");
        var scheme = await categories.CreateSubcategoryAsync(pension.Id, "Employer scheme");

        async Task<int> Add(DateOnly date, decimal amount, EntryType type, int category, int? sub = null, string? description = null, bool oneOff = false, bool opening = false) =>
            (await entries.AddEntryAsync(new EntryDraft
            {
                Date = date,
                Amount = amount,
                Type = type,
                CategoryId = category,
                SubcategoryId = sub,
                Description = description,
                IsOneTimeBigExpense = oneOff,
                IsOpeningBalance = opening,
            })).Id;

        for (var month = 1; month <= 5; month++)
        {
            await Add(new DateOnly(2026, month, 25), 3100m, EntryType.Income, salary.Id, description: "Pay");
            await Add(new DateOnly(2026, month, 3), 54.37m + month, EntryType.Expense, food.Id, groceries.Id, "Supermarket");
            await Add(new DateOnly(2026, month, 9), 12.5m, EntryType.Expense, food.Id, lunch.Id);
            await Add(new DateOnly(2026, month, 1), 250m, EntryType.Expense, investment.Id, index.Id, "Monthly");
        }

        await Add(new DateOnly(2026, 2, 14), 899.99m, EntryType.Expense, travel.Id, hotels.Id, "Rome, \"the\" hotel,\r\nthree nights", oneOff: true);
        await Add(new DateOnly(2026, 2, 20), 45m, EntryType.Income, travel.Id, description: "Refund");
        await Add(new DateOnly(2026, 3, 1), 600m, EntryType.Expense, pension.Id, scheme.Id, "Quarterly");
        await Add(new DateOnly(2026, 1, 15), 30m, EntryType.Expense, gifts.Id, description: "Birthday");
        await Add(new DateOnly(2026, 4, 2), 1250.10m, EntryType.Expense, food.Id, description: "Ørsted café — €");
        await Add(new DateOnly(2026, 7, 1), 99m, EntryType.Expense, food.Id, description: "Dated ahead");
        var deleted = await Add(new DateOnly(2026, 3, 3), 5m, EntryType.Expense, food.Id, description: "Deleted");
        await entries.DeleteEntryAsync(deleted);

        // An opening balance, booked with the index fund's first valuation, and later valuations.
        await db.Investments.AddValuationAsync(investment.Id, index.Id, new DateOnly(2025, 12, 31), 10_000m, "Start");
        await Add(new DateOnly(2025, 12, 31), 10_000m, EntryType.Expense, investment.Id, index.Id, "Already there", opening: true);
        await db.Investments.AddValuationAsync(investment.Id, index.Id, new DateOnly(2026, 3, 31), 11_250.55m);
        await db.Investments.AddValuationAsync(investment.Id, null, new DateOnly(2026, 3, 31), 100m, "Loose money");
        await db.Investments.AddValuationAsync(pension.Id, scheme.Id, new DateOnly(2026, 4, 30), 25_000m);

        // Debts with balance updates, repayments and borrowing more.
        var loan = await db.Debts.AddDebtAsync("Student loan", 12_000m, new DateOnly(2025, 12, 1), 2.56m);
        var card = await db.Debts.AddDebtAsync("Credit card", 300m, new DateOnly(2026, 1, 1), null);
        var debt = (await categories.GetPortfolioCategoriesAsync(PortfolioCategory.Debt)).Single();
        await Add(new DateOnly(2026, 1, 20), 150m, EntryType.Expense, debt.Id, loan.Id, "Repayment");
        await Add(new DateOnly(2026, 2, 20), 40m, EntryType.Income, debt.Id, card.Id, "Card used");
        await db.Debts.AddBalanceAsync(loan.Id, new DateOnly(2026, 4, 1), 11_700m, "Statement");

        await db.StartingBalance.SetAsync(4_000m, new DateOnly(2025, 12, 31));

        // Archived after use.
        await categories.ArchiveCategoryAsync(gifts.Id);
        await categories.ArchiveSubcategoryAsync(hotels.Id);

        await db.Settings.SetManyAsync(new Dictionary<string, string>
        {
            [SettingKeys.Theme] = "Midnight",
            [SettingKeys.Language] = "nl",
            [SettingKeys.EmergencyFundMonths] = "9",
            [SettingKeys.EmergencyFundIncludeOneOffs] = "True",
            [SettingKeys.SavingsRate] = "2.25",
            [SettingKeys.ExpectedRate] = "5.5",
            [SettingKeys.ProjectionYears] = "15",
            [SettingKeys.SetupCompleted] = "True",
        });
        await new FormatSettingsService(db.Settings).SaveAsync(new FormatSettings
        {
            CurrencySymbol = "US$",
            CurrencyCode = "USD",
            SymbolBeforeAmount = false,
            SpaceBetweenSymbolAndAmount = false,
            DecimalSeparator = ".",
            GroupSeparator = ",",
            DateFormat = "dd/MM/yyyy",
            FirstDayOfWeek = DayOfWeek.Sunday,
        });
    }

    public static ImportService Import(SqliteTestDatabase db) => new(db.ContextFactory, db.Clock);

    /// <summary>Exports <paramref name="db"/> to a zip in its folder and reads it back as an import would.</summary>
    public static async Task<IncomingData> ExportAsync(SqliteTestDatabase db, string name = "export.zip")
    {
        var path = Path.Combine(db.TempDirectory, name);
        await Import(db).ExportAsync(path, "0.5.0-test");
        var bytes = await File.ReadAllBytesAsync(path);
        Assert.True(SaldoExport.IsExport(bytes));
        return SaldoExport.Read(bytes, name);
    }

    /// <summary>Reads a CSV text as the import screen would, with its guessed mapping.</summary>
    public static (IReadOnlyList<ImportSheet> Sheets, ColumnMapping Mapping) Sheet(string csv, FormatSettings? formats = null)
    {
        var sheets = SheetReader.Read(System.Text.Encoding.UTF8.GetBytes(csv), "bank.csv");
        return (sheets, ColumnGuess.Guess(sheets, formats ?? FormatSettings.Default));
    }

    public static IncomingData Read(string csv, FormatSettings? formats = null, string fallback = "Imported")
    {
        var (sheets, mapping) = Sheet(csv, formats);
        return SpreadsheetImport.Read(sheets[mapping.SheetIndex], mapping, formats ?? FormatSettings.Default, "bank.csv", fallback);
    }
}
