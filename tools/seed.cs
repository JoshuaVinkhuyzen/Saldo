#:project ../src/Saldo.Core/Saldo.Core.csproj
#:property PublishAot=false

using Microsoft.EntityFrameworkCore;
using Saldo.Core.Appearance;
using Saldo.Core.Data;
using Saldo.Core.Entities;
using Saldo.Core.Enums;

// Development seeder. Fills the dev database with plausible 2024–2026 history so the Ledger,
// the pivot and the charts can be reviewed against something that behaves like real data.
// Deterministic: the same seed always produces the same ledger.
//
// It seeds the folder the app itself would open: SALDO_DATA_DIR when that is set (the app reads
// the same variable), otherwise %LOCALAPPDATA%\Saldo.

var rng = new Random(20261108);

// "--large" seeds a few thousand entries rather than about nine hundred: from 2018, and 6-16 a
// week instead of 2-10. For timing the heaviest screens (docs/plans.md, the Avalonia speed test).
var large = args.Contains("--large");

var start = large ? new DateOnly(2018, 1, 1) : new DateOnly(2024, 1, 1);
var end = DateOnly.FromDateTime(DateTime.Today);

var elsewhere = Environment.GetEnvironmentVariable("SALDO_DATA_DIR");
var paths = string.IsNullOrWhiteSpace(elsewhere) ? AppPathsOptions.Default : AppPathsOptions.In(Path.GetFullPath(elsewhere));
Directory.CreateDirectory(paths.DataDirectory);

var options = new DbContextOptionsBuilder<SaldoDbContext>()
    .UseSqlite(paths.ConnectionString)
    .Options;

await using var db = new SaldoDbContext(options);
await db.Database.MigrateAsync();

// Start clean so re-running does not pile duplicates on top. Settings are left as they are.
await db.PortfolioValuations.ExecuteDeleteAsync();
await db.Entries.IgnoreQueryFilters().ExecuteDeleteAsync();
await db.Subcategories.ExecuteDeleteAsync();
await db.Categories.ExecuteDeleteAsync();
await db.StartingBalances.ExecuteDeleteAsync();
await db.BalanceChecks.ExecuteDeleteAsync();
await db.DeletedRecords.ExecuteDeleteAsync();

Console.WriteLine($"Seeding {paths.DatabaseFilePath}");
Console.WriteLine($"  {start:yyyy-MM-dd} → {end:yyyy-MM-dd}");

// name, portfolio role, income share (0 = always expense, 1 = always income),
// amount range, weekly pick weight, subcategories
var specs = new (string Name, PortfolioCategory Role, double IncomeShare, decimal Low, decimal High, int Weight, string[] Subs)[]
{
    ("Food",                  PortfolioCategory.None,       0.00, 4m,    120m,  26, ["Groceries", "Lunch", "Dinner", "Eating out", "Party"]),
    ("Car",                   PortfolioCategory.None,       0.00, 15m,   480m,   8, ["Fuel", "Insurance", "Maintenance", "Parking"]),
    ("Going Out",             PortfolioCategory.None,       0.00, 8m,    90m,   10, ["Drinks", "Cinema", "Concert"]),
    ("Home",                  PortfolioCategory.None,       0.00, 10m,   260m,   7, ["Furniture", "Repairs", "Supplies"]),
    ("Health",                PortfolioCategory.None,       0.00, 12m,   340m,   4, ["Pharmacy", "Dentist", "Insurance"]),
    ("Personal Care",         PortfolioCategory.None,       0.00, 6m,    70m,    4, ["Haircut", "Toiletries"]),
    ("Clothes",               PortfolioCategory.None,       0.00, 15m,   180m,   4, []),
    ("Video Games",           PortfolioCategory.None,       0.00, 8m,    70m,    4, []),
    ("Music",                 PortfolioCategory.None,       0.00, 5m,    40m,    2, []),
    ("Books",                 PortfolioCategory.None,       0.00, 8m,    55m,    3, []),
    ("Gift",                  PortfolioCategory.None,       0.10, 10m,   150m,   3, []),
    ("Travel",                PortfolioCategory.None,       0.00, 40m,   1800m,  5, ["Flights", "Hotel", "Transport", "Food"]),
    ("Education",             PortfolioCategory.None,       0.35, 20m,   900m,   4, ["Books", "Tuition fee", "Laptop", "Course"]),
    ("Banking",               PortfolioCategory.None,       0.00, 2m,    12m,    2, []),
    ("Other",                 PortfolioCategory.None,       0.15, 5m,    120m,   3, []),
    ("Side Hustle",           PortfolioCategory.None,       0.95, 25m,   400m,   3, []),
    ("Tax Authorities",       PortfolioCategory.None,       0.55, 60m,   1200m,  2, []),
    ("Government",            PortfolioCategory.None,       0.90, 95m,   160m,   2, []),
    ("Freelance work", PortfolioCategory.None,       0.80, 40m,   900m,   6, ["Hardware", "Software", "Client work"]),
    // The two built-in portfolio categories. Weight 0 keeps them out of the random weekly
    // spending: their only entries are the monthly contributions below, which is what the
    // valuations are grown from — so the projection's growth rate comes out as the growth the
    // valuations were built with (about 11 % and 5 % a year), not a loss.
    ("Investment",            PortfolioCategory.Investment, 0.00, 0m,    0m,     0, ["Index fund", "Broker B"]),
    ("Pension",               PortfolioCategory.Pension,    0.00, 0m,    0m,     0, ["Employer scheme"]),
    // The built-in Debt: each debt a subcategory. Its entries are the monthly repayments below,
    // and its balance updates the lender's statements, worked out from them with interest.
    ("Debt",                  PortfolioCategory.Debt,       0.00, 0m,    0m,     0, ["Student loan", "Car loan", "Mortgage"]),
};

var categories = new Dictionary<string, Category>();
var subs = new Dictionary<(string, string), Subcategory>();
var index = 0;

foreach (var spec in specs)
{
    var category = new Category
    {
        Name = spec.Name,
        PortfolioCategory = spec.Role,
        Color = CategoryColors.ForIndex(index++),
        CreatedUtc = DateTime.UtcNow,
    };

    // The built-in categories are the same row in every database (see Category.InvestmentUid);
    // every other row gets its identity when it is saved.
    if (spec.Role != PortfolioCategory.None)
    {
        category.Uid = spec.Role switch
        {
            PortfolioCategory.Investment => Category.InvestmentUid,
            PortfolioCategory.Pension => Category.PensionUid,
            _ => Category.DebtUid,
        };
    }

    db.Categories.Add(category);
    categories[spec.Name] = category;
}

await db.SaveChangesAsync();

foreach (var spec in specs)
{
    foreach (var name in spec.Subs)
    {
        var sub = new Subcategory
        {
            Name = name,
            CategoryId = categories[spec.Name].Id,
            CreatedUtc = DateTime.UtcNow,
        };
        db.Subcategories.Add(sub);
        subs[(spec.Name, name)] = sub;
    }
}

await db.SaveChangesAsync();
Console.WriteLine($"{categories.Count} categories, {subs.Count} subcategories");

// Weighted pick list, built once.
var pool = specs.SelectMany(s => Enumerable.Repeat(s, s.Weight)).ToArray();

decimal Money(decimal low, decimal high) =>
    Math.Round(low + (decimal)rng.NextDouble() * (high - low), 2);

// The cumulative line should have a shape worth looking at: roughly break-even in 2024,
// clearly negative through 2025, recovering in 2026.
double SpendBias(DateOnly d) => d.Year switch { 2024 => 0.92, 2025 => 1.62, _ => 0.88 };

var entries = new List<Entry>();
var now = DateTime.UtcNow;

void Add(DateOnly date, decimal amount, EntryType type, string category, string? sub = null, string? note = null, bool big = false, bool opening = false)
{
    entries.Add(new Entry
    {
        Date = date,
        Amount = amount,
        Type = type,
        CategoryId = categories[category].Id,
        SubcategoryId = sub is null ? null : subs[(category, sub)].Id,
        Description = note,
        IsOneTimeBigExpense = big,
        IsOpeningBalance = opening,
        CreatedUtc = now,
        ModifiedUtc = now,
    });
}

// Fixed monthly rhythm: income, rent, and the two contributions.
for (var month = new DateOnly(start.Year, start.Month, 1); month <= end; month = month.AddMonths(1))
{
    var payday = month.AddDays(Math.Min(24, DateTime.DaysInMonth(month.Year, month.Month) - 1));
    if (payday <= end)
    {
        // Raised by what the debts below cost a month, so the running total keeps its shape; for
        // --large, by what its busier weeks spend too, so it still ends above zero (0.4.0).
        Add(payday, large ? Money(7000m, 7800m) : Money(6100m, 6900m), EntryType.Income, "Freelance work", "Client work", "Monthly invoicing");
    }

    if (month <= end)
    {
        // Rent recurs; it is a large expense but not a one-off, so it stays unflagged.
        Add(month, Money(1420m, 1520m), EntryType.Expense, "Home", "Repairs", "Rent");
        Add(month.AddDays(1), 500m, EntryType.Expense, "Investment", "Index fund", "Monthly index fund buy");
        Add(month.AddDays(1), 150m, EntryType.Expense, "Investment", "Broker B", "Monthly share purchase");
        Add(month.AddDays(1), 100m, EntryType.Expense, "Pension", "Employer scheme", "Monthly pension contribution");
    }
}

// Money that was already invested when the ledger starts, booked as an opening balance: counted
// as paid in (so it does not show up as profit) but not as spending in the first month.
foreach (var (name, sub, opening) in Holdings())
{
    if (opening > 0m)
    {
        Add(start, opening, EntryType.Expense, name, sub, "Opening balance", opening: true);
    }
}

// Debts: a repayment a month, and now and then a statement saying what is owed, interest
// included. The statements are worked out the way a lender would: each month the interest at
// (1 + rate)^(1/12), less the repayment.
var debtStatements = new List<(string Debt, DateOnly Date, decimal Owed, string Note)>();
var debtRates = new Dictionary<string, decimal>();
foreach (var (debt, opened, owedAtStart, rate, repayment, statementEvery) in Debts(start))
{
    debtRates[debt] = rate;
    var monthly = Math.Pow(1 + (double)(rate / 100m), 1.0 / 12) - 1;
    var owed = owedAtStart;
    debtStatements.Add((debt, opened, owed, "Loan statement"));
    var months = 0;
    for (var month = opened.AddMonths(1); month <= end && owed > 0m; month = month.AddMonths(1))
    {
        var interest = Math.Round(owed * (decimal)monthly, 2, MidpointRounding.AwayFromZero);
        var paid = Math.Min(repayment, owed + interest);
        owed = owed + interest - paid;
        Add(month, paid, EntryType.Expense, "Debt", debt, debt == "Mortgage" ? "Mortgage payment" : "Monthly repayment");
        if (++months % statementEvery == 0)
        {
            debtStatements.Add((debt, month, owed, "Statement"));
        }
    }
}

// A couple of holidays, so 2025 has a visible dip and some genuine one-offs.
Add(new DateOnly(2025, 7, 12), 1840.55m, EntryType.Expense, "Travel", "Flights", "Summer trip — flights", big: true);
Add(new DateOnly(2025, 7, 12), 1265.00m, EntryType.Expense, "Travel", "Hotel", "Summer trip — hotel", big: true);
Add(new DateOnly(2025, 9, 3), 1420.00m, EntryType.Expense, "Education", "Laptop", "New laptop", big: true);

static int WeekKey(DateOnly d)
{
    var dt = d.ToDateTime(TimeOnly.MinValue);
    return System.Globalization.ISOWeek.GetYear(dt) * 100 + System.Globalization.ISOWeek.GetWeekOfYear(dt);
}

// Everything added so far is fixed rhythm; it counts against the week's budget so that the
// total per week really is 2-10, not 2-10 on top of the standing orders.
var fixedPerWeek = entries.GroupBy(e => WeekKey(e.Date)).ToDictionary(g => g.Key, g => g.Count());

// Two to ten entries a week (6-16 for --large), drawn from the weighted pool.
for (var weekStart = start; weekStart <= end; weekStart = weekStart.AddDays(7))
{
    var target = large ? rng.Next(6, 17) : rng.Next(2, 11);
    var already = fixedPerWeek.GetValueOrDefault(WeekKey(weekStart));
    var count = Math.Max(0, target - already);

    for (var i = 0; i < count; i++)
    {
        var day = weekStart.AddDays(rng.Next(0, 7));
        if (day > end)
        {
            continue;
        }

        var spec = pool[rng.Next(pool.Length)];
        var isIncome = rng.NextDouble() < spec.IncomeShare;
        var amount = Money(spec.Low, spec.High);

        if (!isIncome)
        {
            amount = Math.Round(amount * (decimal)SpendBias(day), 2);
        }

        var sub = spec.Subs.Length > 0 && rng.NextDouble() < 0.75
            ? spec.Subs[rng.Next(spec.Subs.Length)]
            : null;

        Add(day,
            amount,
            isIncome ? EntryType.Income : EntryType.Expense,
            spec.Name,
            sub,
            big: !isIncome && amount > 250m);
    }
}

db.Entries.AddRange(entries);
await db.SaveChangesAsync();

// Portfolio snapshots, monthly and per holding (each broker, fund or scheme is a subcategory),
// tracking the contributions plus each holding's own growth with a little month-to-month noise.
var valuations = new List<PortfolioValuation>();

foreach (var (name, sub, opening) in Holdings())
{
    var (contribution, growth) = sub switch
    {
        "Index fund" => (500m, 1.009),
        "Broker B" => (150m, 1.006),
        _ => (100m, 1.004),
    };
    var value = opening;
    for (var month = new DateOnly(start.Year, start.Month, 1); month <= end; month = month.AddMonths(1))
    {
        var noise = 1 + (rng.NextDouble() - 0.5) * 0.02;
        value = Math.Round((value + contribution) * (decimal)(growth * noise), 2);

        valuations.Add(new PortfolioValuation
        {
            CategoryId = categories[name].Id,
            SubcategoryId = subs[(name, sub)].Id,
            Date = month.AddDays(DateTime.DaysInMonth(month.Year, month.Month) - 1) > end
                ? end
                : month.AddDays(DateTime.DaysInMonth(month.Year, month.Month) - 1),
            Value = value,
            Notes = "Month-end statement",
            CreatedUtc = now,
        });
    }
}

db.PortfolioValuations.AddRange(valuations.DistinctBy(v => (v.CategoryId, v.SubcategoryId, v.Date)));
await db.SaveChangesAsync();

// Each debt's rate, and the lender's statements as balance updates.
foreach (var (debt, rate) in debtRates)
{
    subs[("Debt", debt)].YearlyRate = rate;
}

db.PortfolioValuations.AddRange(debtStatements.Select(s => new PortfolioValuation
{
    CategoryId = categories["Debt"].Id,
    SubcategoryId = subs[("Debt", s.Debt)].Id,
    Date = s.Date,
    Value = s.Owed,
    Notes = s.Note,
    CreatedUtc = now,
}));
await db.SaveChangesAsync();
Console.WriteLine($"{debtRates.Count} debts, {debtStatements.Count} balance updates");

// What was saved the day before the first entry, so the running total (and the emergency fund's
// guess) starts from it; and a savings rate, for the fund's look ahead.
var startingBalance = new StartingBalance { Date = start.AddDays(-1), Amount = 4000m };
db.StartingBalances.Add(startingBalance);
var savingsRate = await db.AppSettings.FindAsync("Savings.Rate");
if (savingsRate is null)
{
    db.AppSettings.Add(new AppSetting { Key = "Savings.Rate", Value = "2.5" });
}
else
{
    savingsRate.Value = "2.5";
}

await db.SaveChangesAsync();
Console.WriteLine($"starting balance {startingBalance.Amount:N2} on {startingBalance.Date:yyyy-MM-dd}, savings rate 2.5 %");

// A balance check on the first of last month (0.5.0): € 120 above what the Ledger adds up to by
// then, as if an entry had been forgotten; or, where the seeded Ledger has gone below zero (it
// spends more than it earns), what "the bank" says. The running total follows it from that day.
var checkDay = new DateOnly(end.Year, end.Month, 1).AddMonths(-1);
var counted = startingBalance.Amount + entries
    .Where(e => !e.IsOpeningBalance && e.Date <= checkDay)
    .Sum(e => e.Type == EntryType.Income ? e.Amount : -e.Amount);
var checkAmount = counted + 120m >= 0m ? counted + 120m : 8_500m;
db.BalanceChecks.Add(new BalanceCheck { Date = checkDay, Amount = checkAmount, CreatedUtc = now });
await db.SaveChangesAsync();
Console.WriteLine($"balance check {checkAmount:N2} on {checkDay:yyyy-MM-dd} (counted {counted:N2})");

Console.WriteLine($"{entries.Count} entries, {valuations.Count} valuations");
Console.WriteLine($"income  {entries.Where(e => e.Type == EntryType.Income).Sum(e => e.Amount):N2}");
Console.WriteLine($"expense {entries.Where(e => e.Type == EntryType.Expense && !e.IsOpeningBalance).Sum(e => e.Amount):N2}");
Console.WriteLine($"opening balances: {entries.Where(e => e.IsOpeningBalance).Sum(e => e.Amount):N2}");
Console.WriteLine($"one-off flagged: {entries.Count(e => e.IsOneTimeBigExpense)}");

// Leave the file whole: fold the write-ahead log back into the database and close every pooled
// connection, so nothing is left half-written when this process exits. The dev database was found
// corrupt twice after seeding between force-killed app runs (CLAUDE.md, known problem 10).
await db.Database.ExecuteSqlRawAsync("PRAGMA wal_checkpoint(TRUNCATE);");
await db.DisposeAsync();
Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

// The debts: when Saldo began following each, what was owed then, the yearly rate in percent, the
// monthly repayment, and how many months apart the lender's statements come.
static (string Debt, DateOnly Opened, decimal Owed, decimal Rate, decimal Repayment, int StatementEvery)[] Debts(DateOnly start) =>
[
    ("Student loan", start, 18_500m, 2.56m, 120m, 12),
    ("Car loan", new DateOnly(2025, 3, 1), 14_000m, 6.9m, 310m, 6),
    ("Mortgage", start, 245_000m, 3.8m, 1_150m, 12),
];

// The holdings valued above: portfolio, subcategory, and what it already held at the start.
static (string Name, string Sub, decimal Opening)[] Holdings() =>
[
    ("Investment", "Index fund", 2400m),
    ("Investment", "Broker B", 1800m),
    ("Pension", "Employer scheme", 900m),
];
