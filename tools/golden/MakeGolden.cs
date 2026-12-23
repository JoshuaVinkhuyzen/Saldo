// Writes one golden database: a small, made-up ledger, written by a released version's own code.
//
// This file is compiled against that version's Saldo.Core, checked out at its release commit in a
// throwaway worktree, by tools/golden/make-golden.ps1, which also says which version it is
// (V010 to V100; a version from 0.6.0 on is built with the symbols since V050 too, since it holds all
// those did). Never run it any other way.
//
// It writes only to the file named on its command line. The version's own default data folder is
// switched off in the worktree before building (AppPaths throws), so nothing here can reach the
// real data, and everything below passes an explicit connection string and explicit paths.
//
// Made-up data only. Dates are fixed, and "today" is the version's release date, so the same
// version always writes the same rows. What it holds is listed in src/Saldo.Core.Tests/Golden/README.md.

using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Saldo.Core.Data;
using Saldo.Core.Dtos;
using Saldo.Core.Enums;
using Saldo.Core.Formatting;
using Saldo.Core.Services;
#if V050
using System.Text;
using Saldo.Core.Cloud;
using Saldo.Core.Cloud.Sync;
using Saldo.Core.Diagnostics;
using Saldo.Core.Transfer;
#endif

if (args.Length != 1)
{
    Console.Error.WriteLine("usage: MakeGolden <new database file>");
    return 2;
}

var file = Path.GetFullPath(args[0]);
if (File.Exists(file))
{
    Console.Error.WriteLine($"{file} exists already; this only writes a new file.");
    return 2;
}

if (file.Contains(Path.Combine("AppData", "Local", "Saldo"), StringComparison.OrdinalIgnoreCase))
{
    Console.Error.WriteLine("Refusing to write anywhere near the real data folder.");
    return 2;
}

#if V010
var today = new DateOnly(2026, 11, 11);
#elif V020
var today = new DateOnly(2026, 11, 13);
#elif V030
var today = new DateOnly(2026, 11, 18);
#elif V040
var today = new DateOnly(2026, 11, 21);
#elif V100 // the newest first: each is built with the ones before it, back to V050
var today = new DateOnly(2026, 12, 23);
#elif V060
var today = new DateOnly(2026, 12, 6);
#elif V050
var today = new DateOnly(2026, 11, 26);
#else
#error Say which version this is built against.
#endif

var clock = new FixedClock(today);
var connectionString = new SqliteConnectionStringBuilder { DataSource = file, Pooling = false }.ToString();
var options = new DbContextOptionsBuilder<SaldoDbContext>().UseSqlite(connectionString).Options;
var factory = new Factory(options, clock);

await using (var context = factory.CreateDbContext())
{
    await context.Database.MigrateAsync();
}

var settings = new SettingsService(factory);
#if V010
var categories = new CategoryService(factory);
var entries = new EntryService(factory);
#else
var categories = new CategoryService(factory, clock);
var entries = new EntryService(factory, clock);
#endif
var investments = new InvestmentService(factory, clock);
var fund = new EmergencyFundService(factory, settings, clock);
var formats = new FormatSettingsService(settings);

// The built-in portfolios, as the first start makes them.
#if V010
var builtIn = await categories.EnsureFixedCategoriesAsync();
#elif V020
var builtIn = await categories.EnsureFixedCategoriesAsync("Investment", "Pension");
#else
var builtIn = await categories.EnsureFixedCategoriesAsync("Investment", "Pension", "Debt");
#endif
var investment = builtIn.Single(c => c.PortfolioCategory == PortfolioCategory.Investment);
var pension = builtIn.Single(c => c.PortfolioCategory == PortfolioCategory.Pension);

// Ordinary categories, each with a colour of its own.
var salary = await NewCategoryAsync("Salary", "#2E7D32");
var rent = await NewCategoryAsync("Rent", "#6A1B9A");
var groceries = await NewCategoryAsync("Groceries", "#EF6C00");
var travel = await NewCategoryAsync("Travel", "#0277BD");
var gifts = await NewCategoryAsync("Gifts", "#AD1457");
await categories.SetCategoryColorAsync(investment.Id, "#00695C");

var supermarket = await categories.CreateSubcategoryAsync(groceries.Id, "Supermarket");
var market = await categories.CreateSubcategoryAsync(groceries.Id, "Market");
var flights = await categories.CreateSubcategoryAsync(travel.Id, "Flights");
var hotels = await categories.CreateSubcategoryAsync(travel.Id, "Hotels");
var indexFund = await categories.CreateSubcategoryAsync(investment.Id, "Index fund");
var brokerB = await categories.CreateSubcategoryAsync(investment.Id, "Broker B");
var scheme = await categories.CreateSubcategoryAsync(pension.Id, "Employer scheme");

// Money already in the index fund when the ledger began: an opening balance, booked with its
// first valuation the way the Investments page books it.
await investments.AddValuationAsync(investment.Id, indexFund.Id, new DateOnly(2025, 6, 30), 4000m, "Start", bookOpeningBalance: true);

// Sixteen months of ordinary life, July 2025 to October 2026.
for (var month = new DateOnly(2025, 7, 1); month <= new DateOnly(2026, 10, 1); month = month.AddMonths(1))
{
    var n = (month.Year - 2025) * 12 + month.Month;
    await AddAsync(month.AddDays(24), 3150m + (n % 3) * 25m, EntryType.Income, salary.Id, null, "Pay");
    await AddAsync(month, 1125m, EntryType.Expense, rent.Id, null, "Rent");
    await AddAsync(month.AddDays(5), 61.40m + n, EntryType.Expense, groceries.Id, supermarket.Id, null);
    await AddAsync(month.AddDays(19), 23.15m + n % 4, EntryType.Expense, groceries.Id, n % 2 == 0 ? market.Id : null, "Saturday market");
    await AddAsync(month.AddDays(1), 200m, EntryType.Expense, investment.Id, indexFund.Id, "Monthly");
    if (month.Month % 3 == 0)
    {
        await AddAsync(month.AddDays(1), 150m, EntryType.Expense, pension.Id, scheme.Id, "Top-up");
    }
}

// The odd ones.
await AddAsync(new DateOnly(2025, 12, 12), 74.99m, EntryType.Expense, gifts.Id, null, "Present for Sam");
await AddAsync(new DateOnly(2026, 3, 2), 1240m, EntryType.Expense, travel.Id, flights.Id, "Flights to Lisbon", oneOff: true);
await AddAsync(new DateOnly(2026, 3, 20), 386.50m, EntryType.Expense, travel.Id, hotels.Id, "Hotel, four nights");
await AddAsync(new DateOnly(2026, 4, 15), 410m, EntryType.Income, travel.Id, flights.Id, "Refund for a cancelled flight");
await AddAsync(new DateOnly(2026, 5, 3), 2500m, EntryType.Expense, investment.Id, brokerB.Id, "Into Broker B");
await AddAsync(new DateOnly(2026, 6, 1), 300m, EntryType.Expense, investment.Id, null, "Not in a fund yet");
await AddAsync(new DateOnly(2026, 8, 30), 120m, EntryType.Income, investment.Id, indexFund.Id, "Took some out");
await AddAsync(new DateOnly(2026, 9, 9), 899m, EntryType.Expense, groceries.Id, null, "New fridge", oneOff: true);
await AddAsync(new DateOnly(2027, 1, 25), 3200m, EntryType.Income, salary.Id, null, "Dated ahead");

var mistake = await AddAsync(new DateOnly(2026, 10, 10), 55.55m, EntryType.Expense, groceries.Id, null, "Typed twice");
await entries.DeleteEntryAsync(mistake.Id);

#if V010
// 0.1.0 took amounts as typed, unrounded (0.2.0 rounds them once, at start-up).
await AddAsync(new DateOnly(2026, 10, 14), 12.345m, EntryType.Expense, groceries.Id, supermarket.Id, "Three decimals");
#endif

// Valuations: per holding, and one on the category itself (the money in no subcategory).
await investments.AddValuationAsync(investment.Id, indexFund.Id, new DateOnly(2025, 12, 31), 5480.25m, "Year end");
await investments.AddValuationAsync(investment.Id, indexFund.Id, new DateOnly(2026, 9, 30), 7310.80m);
await investments.AddValuationAsync(investment.Id, brokerB.Id, new DateOnly(2026, 6, 30), 2575m);
await investments.AddValuationAsync(investment.Id, null, new DateOnly(2026, 7, 1), 310m, "Cash in the account");
await investments.AddValuationAsync(pension.Id, scheme.Id, new DateOnly(2025, 12, 31), 18250m, "Statement");
await investments.AddValuationAsync(pension.Id, scheme.Id, new DateOnly(2026, 6, 30), 19020.10m, "Statement");

#if V030 || V040 || V050
// Debts: two with a rate, one without; balance updates; repayments and borrowing more.
var debts = new DebtService(factory, categories, clock);
var studentLoan = await debts.AddDebtAsync("Student loan", 18500m, new DateOnly(2025, 6, 30), 2.56m);
var carLoan = await debts.AddDebtAsync("Car loan", 9000m, new DateOnly(2025, 9, 1), 6.9m);
var card = await debts.AddDebtAsync("Credit card", 450m, new DateOnly(2026, 1, 31), null);
var debt = carLoan.CategoryId;
for (var month = new DateOnly(2025, 7, 1); month <= new DateOnly(2026, 10, 1); month = month.AddMonths(1))
{
    await AddAsync(month.AddDays(14), 120m, EntryType.Expense, debt, studentLoan.Id, "DUO");
    if (month >= new DateOnly(2025, 10, 1))
    {
        await AddAsync(month.AddDays(2), 275m, EntryType.Expense, debt, carLoan.Id, null);
    }
}

await debts.AddBalanceAsync(studentLoan.Id, new DateOnly(2025, 12, 31), 17900.40m, "Yearly statement");
await debts.AddBalanceAsync(carLoan.Id, new DateOnly(2026, 6, 30), 7860.15m);
await AddAsync(new DateOnly(2026, 2, 14), 180m, EntryType.Income, debt, card.Id, "Used the card");
await AddAsync(new DateOnly(2026, 3, 1), 630m, EntryType.Expense, debt, card.Id, "Paid the card off");
await debts.AddBalanceAsync(card.Id, new DateOnly(2026, 3, 31), 0m, "Paid off");

// What was saved when the ledger began.
var starting = new StartingBalanceService(factory, clock);
await starting.SetAsync(2500m, new DateOnly(2025, 6, 30));
#endif

// The archived ones: archived after their entries were written, as a user would.
await categories.ArchiveCategoryAsync(gifts.Id);
await categories.ArchiveSubcategoryAsync(hotels.Id);

// Every setting the version has, changed from its default.
var chosenFormats = new FormatSettings
{
    CurrencySymbol = "US$",
    CurrencyCode = "USD",
    SymbolBeforeAmount = false,
    SpaceBetweenSymbolAndAmount = false,
    DecimalSeparator = ".",
    GroupSeparator = ",",
    DateFormat = "dd/MM/yyyy",
};
#if V050
chosenFormats = chosenFormats with { FirstDayOfWeek = DayOfWeek.Sunday };
#endif
await formats.SaveAsync(chosenFormats);
await settings.SetAsync(SettingKeys.Theme, "Midnight");
await settings.SetAsync(SettingKeys.Language, "nl");
await settings.SetAsync(SettingKeys.SetupCompleted, true);
await settings.SetAsync(SettingKeys.GuidesEnabled, false);
await settings.SetAsync(SettingKeys.GuideSeenPrefix + "Ledger", true);
await settings.SetAsync(SettingKeys.GoogleDriveWanted, true);
await settings.SetAsync(SettingKeys.ProjectionYears, 15);
await settings.SetAsync(SettingKeys.ConservativeRate, 2.5m);
await settings.SetAsync(SettingKeys.ExpectedRate, 5m);
await settings.SetAsync(SettingKeys.AggressiveRate, 8.5m);
#if V010
await fund.SetConfiguredMonthsAsync(9);
await fund.SetIncludeOneOffsAsync(true);
#else
await fund.SaveChoicesAsync(9, true);
await settings.SetAsync("Ledger.ChartCollapsed", true);
await settings.SetAsync("Investments.ShowForecast", false);

// Start-up rounds what 0.1.0 stored, once, and remembers it did (SaldoStartup.TidyUpAsync).
await entries.TidyStoredAmountsAsync();
await settings.SetAsync(SettingKeys.AmountsTidied, true);
#endif
#if V030 || V040 || V050
await fund.SaveSavingsRateAsync(2.25m);
#endif

#if V100
await WriteV100Async(); // before 0.5.0's part, so its sync carries these rows too
#endif

#if V050
await WriteV050Async();
#endif

// One file, no write-ahead log beside it.
await using (var context = factory.CreateDbContext())
{
    await context.Database.ExecuteSqlRawAsync("PRAGMA wal_checkpoint(TRUNCATE)");
    await context.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=DELETE");
}

SqliteConnection.ClearAllPools();
Console.WriteLine($"Wrote {file}");
return 0;

async Task<Saldo.Core.Entities.Category> NewCategoryAsync(string name, string color)
{
#if V010
    var category = await categories.CreateCategoryAsync(name);
    await categories.SetCategoryColorAsync(category.Id, color);
    return category;
#else
    return await categories.CreateCategoryAsync(name, color);
#endif
}

async Task<Saldo.Core.Entities.Entry> AddAsync(DateOnly date, decimal amount, EntryType type, int categoryId, int? subcategoryId, string? description, bool oneOff = false) =>
    await entries.AddEntryAsync(new EntryDraft
    {
        Date = date,
        Amount = amount,
        Type = type,
        CategoryId = categoryId,
        SubcategoryId = subcategoryId,
        Description = description,
        IsOneTimeBigExpense = oneOff,
    });

#if V100
// ---- 1.0.0: amounts given in another currency, and balance checks made of savings places -------
async Task WriteV100Async()
{
    // Migration OriginalCurrency: an entry, a valuation and a balance check given in another currency.
    await entries.AddEntryAsync(new EntryDraft { Date = new DateOnly(2026, 9, 20), Amount = 46m, OriginalAmount = 40m, OriginalCurrency = "GBP", Type = EntryType.Expense, CategoryId = travel.Id, Description = "Museum in London" });
    await investments.AddValuationAsync(investment.Id, brokerB.Id, new DateOnly(2026, 9, 30), 2610m, "In euros", originalValue: 2400m, originalCurrency: "EUR");
    var checks = new BalanceCheckService(factory, clock);
    await checks.SaveAsync([new Saldo.Core.Entities.SavingsPlace { Amount = 18400m, OriginalAmount = 17250m, OriginalCurrency = "EUR" }], new DateOnly(2026, 8, 31));

    // Migration SavingsPlaces: a check made of three places, one of them in another currency.
    await checks.SaveAsync(
        [
            new Saldo.Core.Entities.SavingsPlace { Name = "Bank", Amount = 17500m },
            new Saldo.Core.Entities.SavingsPlace { Name = "Travel pocket", Amount = 46m, OriginalAmount = 40m, OriginalCurrency = "GBP" },
            new Saldo.Core.Entities.SavingsPlace { Name = "Cash", Amount = 250m },
        ],
        new DateOnly(2026, 10, 31));

    // A vote for OneDrive that was counted.
    await settings.SetAsync(SettingKeys.OneDriveVoteId, "00000000-0000-4000-8000-000000000100");
    await settings.SetAsync(SettingKeys.OneDriveVoted, true);
}
#endif

#if V050
// ---- 0.5.0: its settings, balance checks, import batches and sync ------------------------------
async Task WriteV050Async()
{
#if V100
    const string ExportedBy = "1.0.0";
#else
    const string ExportedBy = "0.5.0";
#endif
    await settings.SetAsync(SettingKeys.ScreenRotation, "Landscape");
    await settings.SetAsync(SettingKeys.BackupDestination, "Device");
    await settings.SetAsync(SettingKeys.CheckForUpdates, false);
    await settings.SetAsync(SettingKeys.SkippedUpdate, "0.6.0");

    // Balance checks: one before every entry (on the starting balance's day), one between entries
    // that differs from what the ledger adds up to (so the running total jumps), one saved twice
    // on its day (the second replaces the figure), and one removed.
    var checks = new BalanceCheckService(factory, clock);
    await checks.SaveAsync(2480m, new DateOnly(2025, 6, 30));
    await checks.SaveAsync(15000m, new DateOnly(2026, 3, 31));
    await checks.SaveAsync(17950m, new DateOnly(2026, 7, 31));
    clock.Later(60);
    await checks.SaveAsync(18025.50m, new DateOnly(2026, 7, 31));
    var removed = await checks.SaveAsync(19000m, new DateOnly(2026, 9, 30));
    await checks.DeleteAsync(removed.Id);

    var work = Path.GetDirectoryName(file)!;
    var import = new ImportService(factory, clock);

    // An import of a bank's CSV: three entries, one in a category new to the ledger.
    const string bank =
        "Datum;Naam / Omschrijving;Af Bij;Bedrag (EUR);Categorie\r\n" +
        "20261102;Dierenarts;Af;45,00;Pets\r\n" +
        "20261103;Bakker;Af;4,10;Groceries\r\n" +
        "20261105;Cashback;Bij;12,50;Groceries\r\n";
    var sheets = SheetReader.Read(Encoding.UTF8.GetBytes(bank), "bank.csv");
    var mapping = ColumnGuess.Guess(sheets, FormatSettings.Default);
    var fromBank = SpreadsheetImport.Read(sheets[mapping.SheetIndex], mapping, FormatSettings.Default, "bank.csv", "Imported");
    clock.Later(60);
    var first = await import.ApplyAsync(fromBank, new ImportChoices());
    Console.WriteLine($"Imported the CSV: {first.Entries} entries, {first.Categories} categories.");

    // An import of another made-up ledger's Saldo export, with its settings: one setting differs.
    var otherFile = Path.Combine(work, "other", "saldo.db");
    Directory.CreateDirectory(Path.GetDirectoryName(otherFile)!);
    var otherFactory = new Factory(Options(otherFile), clock);
    await using (var context = otherFactory.CreateDbContext())
    {
        await context.Database.MigrateAsync();
    }

    var otherCategories = new CategoryService(otherFactory, clock);
    var otherEntries = new EntryService(otherFactory, clock);
    var utilities = await otherCategories.CreateCategoryAsync("Utilities", "#5D4037");
    var water = await otherCategories.CreateSubcategoryAsync(utilities.Id, "Water");
    await otherEntries.AddEntryAsync(new EntryDraft { Date = new DateOnly(2026, 11, 4), Amount = 31.20m, Type = EntryType.Expense, CategoryId = utilities.Id, SubcategoryId = water.Id, Description = "Other ledger" });
    await otherEntries.AddEntryAsync(new EntryDraft { Date = new DateOnly(2026, 11, 6), Amount = 88.75m, Type = EntryType.Expense, CategoryId = utilities.Id, Description = "Other ledger" });
    await new SettingsService(otherFactory).SetAsync(SettingKeys.SavingsRate, 3.1m);
    var zip = Path.Combine(work, "other-export.zip");
    await new ImportService(otherFactory, clock).ExportAsync(zip, ExportedBy);
    clock.Later(60);
    var second = await import.ApplyAsync(SaldoExport.Read(await File.ReadAllBytesAsync(zip), "other-export.zip"), new ImportChoices { ApplySettings = true });
    Console.WriteLine($"Imported the export: {second.Entries} entries, {second.Changes} changes.");

    // Sync: this ledger and a second made-up device, through a folder standing in for the cloud.
    var cloudRoot = Path.Combine(work, "cloud");
    Directory.CreateDirectory(cloudRoot);
    var pathsA = new AppPathsOptions { DataDirectory = Path.Combine(work, "device-a"), DatabaseFilePath = file, BackupsDirectory = Path.Combine(work, "device-a", "Backups") };
    var pc = Device(pathsA, factory, clock, "Fixture PC", cloudRoot);

    var phoneClock = new FixedClock(today);
    var phoneFile = Path.Combine(work, "device-b", "saldo.db");
    Directory.CreateDirectory(Path.GetDirectoryName(phoneFile)!);
    var phoneFactory = new Factory(Options(phoneFile), phoneClock);
    await using (var context = phoneFactory.CreateDbContext())
    {
        await context.Database.MigrateAsync();
    }

    await new CategoryService(phoneFactory, phoneClock).EnsureFixedCategoriesAsync("Investment", "Pension", "Debt");
    var phone = Device(AppPathsOptions.In(Path.GetDirectoryName(phoneFile)!), phoneFactory, phoneClock, "Fixture phone", cloudRoot);

    const string passphrase = "a made-up passphrase for the golden database";
    await ConnectAsync(pc.Cloud, passphrase);
    await SyncedAsync(pc.Sync, "PC, first");
    await ConnectAsync(phone.Cloud, passphrase);
    await SyncedAsync(phone.Sync, "phone, first");
    await SyncedAsync(pc.Sync, "PC, second");

    // Two entries changed on both devices before either saw the other: the phone's changes are later.
    var phoneEntries = new EntryService(phoneFactory, phoneClock);
    var edited = new List<(Saldo.Core.Entities.Entry Entry, decimal Mine, decimal Theirs)>();
    await using (var context = factory.CreateDbContext())
    {
        edited.Add((await context.Entries.SingleAsync(e => e.Description == "Rent" && e.Date == new DateOnly(2026, 10, 1)), 1150m, 1175m));
        edited.Add((await context.Entries.SingleAsync(e => e.Description == "Pay" && e.Date == new DateOnly(2026, 10, 25)), 3190m, 3210m));
    }

    // The phone's clock reads a day on from this one's, so its changes are the later ones and win.
    phoneClock.Later(24 * 60);
    foreach (var (entry, mine, theirs) in edited)
    {
        clock.Later(1);
        await entries.UpdateEntryAsync(entry.Id, Draft(entry, mine));
        phoneClock.Later(1);
        await using var phoneContext = phoneFactory.CreateDbContext();
        var copy = await phoneContext.Entries.AsNoTracking().SingleAsync(e => e.Uid == entry.Uid);
        await phoneEntries.UpdateEntryAsync(copy.Id, Draft(copy, theirs));
    }

    await SyncedAsync(pc.Sync, "PC, with its edits");
    await SyncedAsync(phone.Sync, "phone, with its edits");
    await SyncedAsync(pc.Sync, "PC, conflicts");

    // One of the two is put back on this device; the other stays open.
    var conflicts = await pc.Sync.ListConflictsAsync();
    Console.WriteLine($"Conflicts: {conflicts.Count}");
    clock.Later(10);
    // Rent, by its amount: two conflicts of one moment come in no fixed order.
    await pc.Sync.PutBackAsync(conflicts.Single(c => c.Lost?["Amount"]?.ToString() is "1150" or "1150.0").Id);
    await SyncedAsync(pc.Sync, "PC, put back");
    await SyncedAsync(phone.Sync, "phone, last");
    await SyncedAsync(pc.Sync, "PC, last");
    foreach (var conflict in await pc.Sync.ListConflictsAsync())
    {
        Console.WriteLine($"  conflict {conflict.Kind} {conflict.Table}: {conflict.Status}, won {conflict.Won?["Amount"]}, lost {conflict.Lost?["Amount"]}");
    }

    SqliteConnection.ClearAllPools();
}

static DbContextOptions<SaldoDbContext> Options(string path) =>
    new DbContextOptionsBuilder<SaldoDbContext>().UseSqlite(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString()).Options;

static EntryDraft Draft(Saldo.Core.Entities.Entry entry, decimal amount) => new()
{
    Date = entry.Date,
    Amount = amount,
    Type = entry.Type,
    CategoryId = entry.CategoryId,
    SubcategoryId = entry.SubcategoryId,
    Description = entry.Description,
    IsOneTimeBigExpense = entry.IsOneTimeBigExpense,
};

static (CloudBackupService Cloud, SyncService Sync) Device(AppPathsOptions paths, Factory factory, FixedClock clock, string name, string cloudRoot)
{
    var log = new QuietLog();
    var secrets = new SecretStore(Path.Combine(paths.DataDirectory, "Keys"), new PlainProtector(), log);
    var backups = new BackupService(factory, paths, clock, log);
    var cloud = new CloudBackupService(new FolderCloudConnector(new FolderCloudStorage(cloudRoot)), backups, secrets, paths, clock, log) { KeyIterations = 2_000 };
    return (cloud, new SyncService(cloud, factory, backups, secrets, paths, clock, log) { DeviceName = name });
}

static async Task ConnectAsync(CloudBackupService cloud, string passphrase)
{
    await cloud.SignInAsync();
    if (await cloud.FindPassphraseSetupAsync() == PassphraseSetup.New)
    {
        await cloud.SetPassphraseAsync(passphrase);
    }
    else
    {
        await cloud.UnlockAsync(passphrase);
    }
}

static async Task SyncedAsync(SyncService sync, string what)
{
    var result = await sync.SyncAsync();
    if (result.Outcome == SyncOutcome.NeedsChoice)
    {
        result = await sync.SyncAsync(JoinChoice.Merge);
    }

    Console.WriteLine($"Sync ({what}): {result.Outcome}, {result.NewConflicts} new conflict(s)");
    if (result.Outcome != SyncOutcome.Synced)
    {
        throw new InvalidOperationException($"Sync ({what}) did not go through: {result.Outcome}, {sync.Status.Issue}");
    }
}
#endif

internal sealed class FixedClock(DateOnly today) : IDateTimeProvider
{
    private DateTime _now = today.ToDateTime(new TimeOnly(9, 0), DateTimeKind.Utc);

    public DateOnly Today => today;

    // A second further on each time it is asked, so stamps keep their order and stay the same run after run.
    public DateTime UtcNow => _now = _now.AddSeconds(1);

    /// <summary>Moves the clock on, so what is written next is later than anything before it.</summary>
    public void Later(int minutes) => _now = _now.AddMinutes(minutes);
}

internal sealed class Factory(DbContextOptions<SaldoDbContext> options, IDateTimeProvider clock) : IDbContextFactory<SaldoDbContext>
{
#if V010
    public SaldoDbContext CreateDbContext() => new(options);
#else
    public SaldoDbContext CreateDbContext() => new(options, clock);
#endif
}

#if V050
/// <summary>Keys kept as they are: the fixture's devices are made up, and so is their passphrase.</summary>
internal sealed class PlainProtector : ISecretProtector
{
    public byte[] Protect(byte[] secret) => secret;

    public byte[] Unprotect(byte[] protectedSecret) => protectedSecret;
}

internal sealed class QuietLog : ILog
{
    public string FilePath => "golden.log";

    public void Info(string message)
    {
    }

    public void Error(string message, Exception? exception = null) => Console.Error.WriteLine($"{message} {exception}");
}
#endif
