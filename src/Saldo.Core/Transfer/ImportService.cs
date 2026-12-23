using System.Globalization;
using Saldo.Core.Appearance;
using Saldo.Core.Data;
using Saldo.Core.Entities;
using Saldo.Core.Enums;
using Saldo.Core.Services;
using Microsoft.EntityFrameworkCore;

namespace Saldo.Core.Transfer;

/// <summary>Export, import and undo (0.5.0). See <see cref="ImportService"/>.</summary>
public interface IImportService
{
    /// <summary>Writes everything the ledger holds to <paramref name="path"/>, as Saldo's export (a zip).</summary>
    Task<ExportSummary> ExportAsync(string path, string saldoVersion, CancellationToken ct = default);

    /// <summary>The preview: what <see cref="ApplyAsync"/> would do with these choices. Writes nothing.</summary>
    Task<ImportPlan> PlanAsync(IncomingData data, ImportChoices choices, CancellationToken ct = default);

    /// <summary>Imports what the plan says, as one batch that <see cref="UndoAsync"/> can take back whole.</summary>
    Task<ImportResult> ApplyAsync(IncomingData data, ImportChoices choices, CancellationToken ct = default);

    /// <summary>The imports of the last 30 days, newest first: the ones that can still be undone.</summary>
    Task<IReadOnlyList<ImportRecord>> RecentAsync(CancellationToken ct = default);

    /// <summary>Takes one import back: what it added goes, what it changed is put back, except what was changed or used since.</summary>
    Task<UndoResult> UndoAsync(int batchId, CancellationToken ct = default);

    /// <summary>Forgets imports older than 30 days (the rows stay; Undo is no longer offered). Run at startup.</summary>
    Task<int> ForgetOldImportsAsync(CancellationToken ct = default);
}

/// <summary>
/// Brings a file into the ledger under data-safety rule 4: <b>an import never changes data it can't
/// give back</b>. There is a preview before anything is saved (<see cref="PlanAsync"/>); one import
/// is one batch, written in one transaction and undone as a whole (<see cref="UndoAsync"/>); nothing
/// existing is overwritten — a row the ledger already has (by its Uid) is skipped, and a likely
/// duplicate is left unticked — except, at the user's choice, the settings and the built-ins' names
/// and colours from a Saldo export, whose earlier values are kept for Undo.
/// <para>
/// The ledger's rules hold for every row: amounts in whole cents up to <see cref="Money.Largest"/>,
/// years 1900–2200, an entry in Debt names its debt, Investment, Pension and Debt are found by their
/// role, an opening balance only on a portfolio, one valuation per holding per day, one starting
/// balance.
/// </para>
/// </summary>
public sealed class ImportService(IDbContextFactory<SaldoDbContext> dbContextFactory, IDateTimeProvider clock) : IImportService
{
    public async Task<ExportSummary> ExportAsync(string path, string saldoVersion, CancellationToken ct = default)
    {
        await Background.Hop();
        await using var context = await dbContextFactory.CreateDbContextAsync(ct);
        return await SaldoExport.WriteAsync(context, path, saldoVersion, clock.UtcNow, ct);
    }

    public async Task<ImportPlan> PlanAsync(IncomingData data, ImportChoices choices, CancellationToken ct = default)
    {
        await Background.Hop();
        await using var context = await dbContextFactory.CreateDbContextAsync(ct);
        var planner = await Planner.CreateAsync(context, data, choices, clock, ct);
        return planner.Plan;
    }

    public async Task<ImportResult> ApplyAsync(IncomingData data, ImportChoices choices, CancellationToken ct = default)
    {
        await Background.Hop();
        await using var context = await dbContextFactory.CreateDbContextAsync(ct);
        await using var transaction = await context.Database.BeginTransactionAsync(ct);

        // The plan again, on this context: the ledger may have changed since the preview.
        var planner = await Planner.CreateAsync(context, data, choices, clock, ct);
        var plan = planner.Plan;
        if (!plan.HasAnything(choices.ApplySettings))
        {
            throw new UserErrorException("There is nothing new in that file to import.");
        }

        var now = clock.UtcNow;
        var batch = new ImportBatch { ImportedUtc = now, FileName = data.FileName, Source = data.Source };
        context.ImportBatches.Add(batch);

        void Added(string table, Guid uid, DateTime modified) => batch.Rows.Add(new ImportedRow
        {
            Table = table,
            RowKey = SaldoExport.Uid(uid),
            Value = Ticks(modified),
        });

        var categories = 0;
        foreach (var planned in plan.Categories.Where(c => c.WillCreate))
        {
            var category = planner.NewCategories[planned.Incoming];
            context.Categories.Add(category);
            Added("Categories", category.Uid, category.ModifiedUtc);
            categories++;
        }

        var subcategories = 0;
        foreach (var subcategory in planner.SubcategoriesToCreate())
        {
            context.Subcategories.Add(subcategory);
            Added("Subcategories", subcategory.Uid, subcategory.ModifiedUtc);
            subcategories++;
        }

        var entries = 0;
        foreach (var planned in plan.Entries.Where(e => e.Included))
        {
            var entry = planner.MakeEntry(planned.Incoming, now);
            context.Entries.Add(entry);
            Added("Entries", entry.Uid, entry.ModifiedUtc);
            entries++;
        }

        var valuations = 0;
        foreach (var planned in plan.Valuations.Where(v => v.Status == PlannedStatus.New))
        {
            var valuation = planner.MakeValuation(planned.Incoming, now);
            context.PortfolioValuations.Add(valuation);
            Added("PortfolioValuations", valuation.Uid, valuation.ModifiedUtc);
            valuations++;
        }

        var balanceAdded = false;
        if (plan.StartingBalance == PlannedStatus.New && data.StartingBalance is { } incomingBalance)
        {
            var balance = new StartingBalance
            {
                Uid = incomingBalance.Uid ?? Guid.NewGuid(),
                Date = incomingBalance.Date,
                Amount = Money.Checked(incomingBalance.Amount, allowZero: true),
                ModifiedUtc = incomingBalance.ModifiedUtc ?? now,
            };
            balance.SetOriginal(incomingBalance.OriginalAmount, incomingBalance.OriginalCurrency, allowZero: true);
            context.StartingBalances.Add(balance);
            Added("StartingBalances", balance.Uid, balance.ModifiedUtc);
            balanceAdded = true;
        }

        var checks = 0;
        foreach (var planned in plan.BalanceChecks.Where(c => c.Status == PlannedStatus.New))
        {
            var incoming = planned.Incoming;
            var check = new BalanceCheck
            {
                Uid = incoming.Uid ?? Guid.NewGuid(),
                Date = incoming.Date,
                Amount = Money.Checked(incoming.Amount, allowZero: true),
                CreatedUtc = incoming.CreatedUtc ?? now,
                ModifiedUtc = incoming.ModifiedUtc ?? now,
            };
            check.SetOriginal(incoming.OriginalAmount, incoming.OriginalCurrency, allowZero: true);

            // Only places that are what the total is made of: a file changed by hand keeps its total.
            check.Places = incoming.Places;
            if (check.GetPlaces().Sum(p => p.Amount) != check.Amount)
            {
                check.Places = null;
            }
            context.BalanceChecks.Add(check);
            Added("BalanceChecks", check.Uid, check.ModifiedUtc);
            checks++;
        }

        var changes = 0;
        if (choices.ApplySettings)
        {
            foreach (var change in plan.Changes)
            {
                planner.Apply(change, batch, now, context);
                changes++;
            }
        }

        batch.EntryCount = entries;
        await context.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return new ImportResult(batch.Id, entries, categories, subcategories, valuations, balanceAdded, changes) { BalanceChecks = checks };
    }

    public async Task<IReadOnlyList<ImportRecord>> RecentAsync(CancellationToken ct = default)
    {
        await Background.Hop();
        await using var context = await dbContextFactory.CreateDbContextAsync(ct);
        var since = clock.UtcNow - ImportBatch.UndoableFor;
        var batches = await context.ImportBatches.AsNoTracking()
            .Where(b => b.ImportedUtc >= since)
            .Select(b => new
            {
                b.Id,
                b.ImportedUtc,
                b.FileName,
                b.Source,
                b.EntryCount,
                Others = b.Rows.Count(r => r.Column == null && r.Table != "Entries"),
                Changed = b.Rows.Any(r => r.Column != null),
            })
            .ToListAsync(ct);

        return batches
            .OrderByDescending(b => b.ImportedUtc)
            .ThenByDescending(b => b.Id)
            .Select(b => new ImportRecord(b.Id, b.ImportedUtc, b.FileName, b.Source, b.EntryCount, b.Others, b.Changed))
            .ToList();
    }

    public async Task<int> ForgetOldImportsAsync(CancellationToken ct = default)
    {
        await Background.Hop();
        await using var context = await dbContextFactory.CreateDbContextAsync(ct);
        var before = clock.UtcNow - ImportBatch.UndoableFor;
        var old = await context.ImportBatches.Where(b => b.ImportedUtc < before).Select(b => b.Id).ToListAsync(ct);
        if (old.Count == 0)
        {
            return 0;
        }

        await context.ImportedRows.Where(r => old.Contains(r.BatchId)).ExecuteDeleteAsync(ct);
        await context.ImportBatches.Where(b => old.Contains(b.Id)).ExecuteDeleteAsync(ct);
        return old.Count;
    }

    public async Task<UndoResult> UndoAsync(int batchId, CancellationToken ct = default)
    {
        await Background.Hop();
        await using var context = await dbContextFactory.CreateDbContextAsync(ct);
        await using var transaction = await context.Database.BeginTransactionAsync(ct);

        var batch = await context.ImportBatches.Include(b => b.Rows).FirstOrDefaultAsync(b => b.Id == batchId, ct)
            ?? throw new UserErrorException("That import can no longer be undone.");

        Dictionary<Guid, ImportedRow> AddedIn(string table) => batch.Rows
            .Where(r => r.Table == table && r.Column is null && Guid.TryParse(r.RowKey, out _))
            .GroupBy(r => Guid.Parse(r.RowKey))
            .ToDictionary(g => g.Key, g => g.First());

        // A row goes when it is as the import left it; one changed since is the user's and stays.
        static bool Unchanged(ImportedRow row, DateTime modified) => row.Value == Ticks(modified);

        int entriesRemoved = 0, entriesKept = 0, othersRemoved = 0, othersKept = 0;

        var entryRows = AddedIn("Entries");
        var entryUids = entryRows.Keys.ToList();
        var entries = await context.Entries.IgnoreQueryFilters().Where(e => entryUids.Contains(e.Uid)).ToListAsync(ct);
        foreach (var entry in entries)
        {
            // Deleted since: the user didn't want it either.
            if (entry.IsDeleted || Unchanged(entryRows[entry.Uid], entry.ModifiedUtc))
            {
                context.Entries.Remove(entry);
                entriesRemoved++;
            }
            else
            {
                entriesKept++;
            }
        }

        var valuationRows = AddedIn("PortfolioValuations");
        var valuationUids = valuationRows.Keys.ToList();
        var valuations = await context.PortfolioValuations.Where(v => valuationUids.Contains(v.Uid)).ToListAsync(ct);
        foreach (var valuation in valuations)
        {
            if (Unchanged(valuationRows[valuation.Uid], valuation.ModifiedUtc))
            {
                context.PortfolioValuations.Remove(valuation);
                othersRemoved++;
            }
            else
            {
                othersKept++;
            }
        }

        var balanceRows = AddedIn("StartingBalances");
        var balanceUids = balanceRows.Keys.ToList();
        foreach (var balance in await context.StartingBalances.Where(b => balanceUids.Contains(b.Uid)).ToListAsync(ct))
        {
            if (Unchanged(balanceRows[balance.Uid], balance.ModifiedUtc))
            {
                context.StartingBalances.Remove(balance);
                othersRemoved++;
            }
            else
            {
                othersKept++;
            }
        }

        var checkRows = AddedIn("BalanceChecks");
        var checkUids = checkRows.Keys.ToList();
        foreach (var check in await context.BalanceChecks.Where(c => checkUids.Contains(c.Uid)).ToListAsync(ct))
        {
            if (Unchanged(checkRows[check.Uid], check.ModifiedUtc))
            {
                context.BalanceChecks.Remove(check);
                othersRemoved++;
            }
            else
            {
                othersKept++;
            }
        }

        // What still uses a category or subcategory once those rows are gone.
        var removedEntryIds = entries.Where(e => context.Entry(e).State == EntityState.Deleted).Select(e => e.Id).ToHashSet();
        var removedValuationIds = valuations.Where(v => context.Entry(v).State == EntityState.Deleted).Select(v => v.Id).ToHashSet();
        var entryUses = (await context.Entries.IgnoreQueryFilters().AsNoTracking().Select(e => new { e.Id, e.CategoryId, e.SubcategoryId }).ToListAsync(ct))
            .Where(e => !removedEntryIds.Contains(e.Id)).ToList();
        var valuationUses = (await context.PortfolioValuations.AsNoTracking().Select(v => new { v.Id, v.CategoryId, v.SubcategoryId }).ToListAsync(ct))
            .Where(v => !removedValuationIds.Contains(v.Id)).ToList();

        var subcategoryRows = AddedIn("Subcategories");
        var subcategoryUids = subcategoryRows.Keys.ToList();
        var subcategories = await context.Subcategories.Where(s => subcategoryUids.Contains(s.Uid)).ToListAsync(ct);
        var keptSubcategories = new HashSet<int>();
        foreach (var subcategory in subcategories)
        {
            var used = entryUses.Any(e => e.SubcategoryId == subcategory.Id) || valuationUses.Any(v => v.SubcategoryId == subcategory.Id);
            if (!used && Unchanged(subcategoryRows[subcategory.Uid], subcategory.ModifiedUtc))
            {
                context.Subcategories.Remove(subcategory);
                othersRemoved++;
            }
            else
            {
                keptSubcategories.Add(subcategory.Id);
                othersKept++;
            }
        }

        var categoryRows = AddedIn("Categories");
        var categoryUids = categoryRows.Keys.ToList();
        var categories = await context.Categories.Where(c => categoryUids.Contains(c.Uid)).ToListAsync(ct);
        var removedSubcategoryIds = subcategories.Where(s => !keptSubcategories.Contains(s.Id)).Select(s => s.Id).ToHashSet();
        var otherSubcategories = await context.Subcategories.AsNoTracking().Select(s => new { s.Id, s.CategoryId }).ToListAsync(ct);
        foreach (var category in categories)
        {
            var used = entryUses.Any(e => e.CategoryId == category.Id)
                || valuationUses.Any(v => v.CategoryId == category.Id)
                || otherSubcategories.Any(s => s.CategoryId == category.Id && !removedSubcategoryIds.Contains(s.Id));
            if (!used && Unchanged(categoryRows[category.Uid], category.ModifiedUtc))
            {
                context.Categories.Remove(category);
                othersRemoved++;
            }
            else
            {
                othersKept++;
            }
        }

        context.ImportBatches.Remove(batch);
        await context.SaveChangesAsync(ct);

        // Values put back as they were, change stamps and all, past the context's own stamping.
        var changedSettings = false;
        foreach (var change in batch.Rows.Where(r => r.Column is not null))
        {
            changedSettings |= await PutBackAsync(context, change, ct);
        }

        await transaction.CommitAsync(ct);
        return new UndoResult(entriesRemoved, entriesKept, othersRemoved, othersKept, changedSettings);
    }

    /// <summary>Puts one changed value back, if it is still what the import wrote. True when it did.</summary>
    private static async Task<bool> PutBackAsync(SaldoDbContext context, ImportedRow change, CancellationToken ct)
    {
        if (change.Table == "AppSettings")
        {
            var key = change.RowKey;
            var current = await context.AppSettings.AsNoTracking().Where(s => s.Key == key).Select(s => s.Value).FirstOrDefaultAsync(ct);
            if (current != change.Value)
            {
                return false;
            }

            var (previous, previousModified) = SplitSetting(change.PreviousValue);
            if (previous is null)
            {
                await context.AppSettings.Where(s => s.Key == key).ExecuteDeleteAsync(ct);
            }
            else
            {
                await context.AppSettings.Where(s => s.Key == key).ExecuteUpdateAsync(
                    set => set.SetProperty(s => s.Value, previous).SetProperty(s => s.ModifiedUtc, previousModified), ct);
            }

            return true;
        }

        if (change.Table == "Categories" && Guid.TryParse(change.RowKey, out var uid))
        {
            var category = await context.Categories.AsNoTracking().FirstOrDefaultAsync(c => c.Uid == uid, ct);
            if (category is null || change.PreviousValue is null)
            {
                return false;
            }

            switch (change.Column)
            {
                case "Name" when category.Name == change.Value:
                    await context.Categories.Where(c => c.Uid == uid).ExecuteUpdateAsync(set => set.SetProperty(c => c.Name, change.PreviousValue), ct);
                    return true;
                case "Color" when category.Color == change.Value:
                    await context.Categories.Where(c => c.Uid == uid).ExecuteUpdateAsync(set => set.SetProperty(c => c.Color, change.PreviousValue), ct);
                    return true;
                case "ModifiedUtc" when Ticks(category.ModifiedUtc) == change.Value:
                    var previous = new DateTime(long.Parse(change.PreviousValue, CultureInfo.InvariantCulture));
                    await context.Categories.Where(c => c.Uid == uid).ExecuteUpdateAsync(set => set.SetProperty(c => c.ModifiedUtc, previous), ct);
                    return true;
            }
        }

        return false;
    }

    internal static string Ticks(DateTime time) => time.Ticks.ToString(CultureInfo.InvariantCulture);

    /// <summary>A setting's earlier value and change time, kept as "ticks|value"; null when it was not set.</summary>
    internal static string? JoinSetting(AppSetting? setting) => setting is null ? null : Ticks(setting.ModifiedUtc) + "|" + setting.Value;

    private static (string? Value, DateTime Modified) SplitSetting(string? kept)
    {
        if (kept is null)
        {
            return (null, default);
        }

        var bar = kept.IndexOf('|');
        return (kept[(bar + 1)..], new DateTime(long.Parse(kept[..bar], CultureInfo.InvariantCulture)));
    }

    /// <summary>
    /// Works the plan out against one context: where each category and subcategory goes, what each row
    /// becomes. <see cref="ApplyAsync"/> then writes the very objects it made.
    /// </summary>
    private sealed class Planner
    {
        private readonly IncomingData _data;
        private readonly ImportChoices _choices;
        private readonly List<Category> _categories;
        private readonly List<Subcategory> _subcategories;
        private readonly Dictionary<string, AppSetting> _settings;
        private readonly DateTime _now;
        private readonly DateOnly _today;

        private readonly Dictionary<IncomingCategory, Category> _targets = [];
        private readonly Dictionary<IncomingSubcategory, Subcategory?> _subTargets = [];
        private readonly Dictionary<(Category Category, string Name), Subcategory> _newSubcategories = new(new SubKeyComparer());
        private readonly HashSet<Subcategory> _usedNewSubcategories = [];
        private readonly List<Subcategory> _createOrder = [];
        private readonly HashSet<Guid> _takenUids;

        private Planner(IncomingData data, ImportChoices choices, List<Category> categories, List<Subcategory> subcategories, Dictionary<string, AppSetting> settings, HashSet<Guid> takenUids, IDateTimeProvider clock)
        {
            _data = data;
            _choices = choices;
            _categories = categories;
            _subcategories = subcategories;
            _settings = settings;
            _takenUids = takenUids;
            _now = clock.UtcNow;
            _today = clock.Today;
            Plan = new ImportPlan { Data = data };
        }

        public ImportPlan Plan { get; }

        /// <summary>The categories the plan would create, by the file's category.</summary>
        public Dictionary<IncomingCategory, Category> NewCategories { get; } = [];

        public static async Task<Planner> CreateAsync(SaldoDbContext context, IncomingData data, ImportChoices choices, IDateTimeProvider clock, CancellationToken ct)
        {
            var categories = await context.Categories.OrderBy(c => c.Id).ToListAsync(ct);
            var subcategories = await context.Subcategories.OrderBy(s => s.Id).ToListAsync(ct);
            var settings = await context.AppSettings.ToDictionaryAsync(s => s.Key, StringComparer.Ordinal, ct);

            var entryUids = (await context.Entries.IgnoreQueryFilters().AsNoTracking().Select(e => e.Uid).ToListAsync(ct)).ToHashSet();
            var entryKeys = await context.Entries.AsNoTracking()
                .Select(e => new { e.Date, e.Amount, e.Type, e.Description })
                .ToListAsync(ct);
            var valuationUids = (await context.PortfolioValuations.AsNoTracking().Select(v => v.Uid).ToListAsync(ct)).ToHashSet();
            var holdings = (await context.PortfolioValuations.AsNoTracking().Select(v => new { v.CategoryId, v.SubcategoryId, v.Date }).ToListAsync(ct))
                .Select(v => (v.CategoryId, v.SubcategoryId ?? 0, v.Date)).ToHashSet();
            var balance = await StartingBalanceService.FindAsync(context.StartingBalances.AsNoTracking(), ct);
            var checks = await context.BalanceChecks.AsNoTracking().Select(c => new { c.Uid, c.Date }).ToListAsync(ct);

            var taken = categories.Select(c => c.Uid).Concat(subcategories.Select(s => s.Uid)).ToHashSet();
            var planner = new Planner(data, choices, categories, subcategories, settings, taken, clock);
            planner.PlanCategories();
            planner.PlanEntries(entryUids, entryKeys.Select(e => DuplicateKey(e.Date, e.Amount, e.Type, e.Description)));
            planner.PlanValuations(valuationUids, holdings);
            planner.PlanStartingBalance(balance);
            planner.PlanBalanceChecks(checks.Select(c => c.Uid).ToHashSet(), checks.Select(c => c.Date).ToHashSet(), balance);
            planner.PlanChanges();
            planner.Settle();
            return planner;
        }

        // ---- categories --------------------------------------------------------------------

        private void PlanCategories()
        {
            var counts = _data.Entries.Where(e => e.Category is not null).GroupBy(e => e.Category!).ToDictionary(g => g.Key, g => g.Count());
            var newNames = new HashSet<string>(CategoryService.NameOrder);
            var newRoles = new HashSet<PortfolioCategory>();

            foreach (var incoming in _data.Categories)
            {
                var named = _categories.FirstOrDefault(c => CategoryService.NameOrder.Equals(c.Name, incoming.Name));
                var canCreate = named is null && !newNames.Contains(incoming.Name) && incoming.Name.Trim().Length is > 0 and <= Category.MaxNameLength;
                var count = counts.GetValueOrDefault(incoming);

                Category? target = null;
                CategoryMatch match;
                if (incoming.Uid is { } uid && _categories.FirstOrDefault(c => c.Uid == uid) is { } same)
                {
                    (target, match) = (same, CategoryMatch.Same);
                }
                else if (incoming.Role != PortfolioCategory.None && _categories.FirstOrDefault(c => c.PortfolioCategory == incoming.Role) is { } byRole)
                {
                    (target, match) = (byRole, CategoryMatch.Role);
                }
                else if (_choices.Categories.TryGetValue(incoming, out var choice) && choice.ExistingId is { } chosenId && _categories.FirstOrDefault(c => c.Id == chosenId) is { } chosen)
                {
                    (target, match) = (chosen, CategoryMatch.Existing);
                }
                else if (_choices.Categories.TryGetValue(incoming, out choice) && choice.Creates && canCreate)
                {
                    match = CategoryMatch.New;
                }
                else if (named is not null)
                {
                    (target, match) = (named, CategoryMatch.Existing);
                }
                else if (canCreate)
                {
                    match = CategoryMatch.New;
                }
                else
                {
                    // Two of the file's categories with one name: the second goes into the first's.
                    target = null;
                    match = CategoryMatch.New;
                }

                if (match == CategoryMatch.New)
                {
                    var existingNew = NewCategories.FirstOrDefault(n => CategoryService.NameOrder.Equals(n.Value.Name, incoming.Name)).Value;
                    var role = incoming.Role != PortfolioCategory.None && newRoles.Add(incoming.Role) ? incoming.Role : PortfolioCategory.None;
                    var category = existingNew ?? new Category
                    {
                        Uid = incoming.Uid is { } u && _takenUids.Add(u) ? u : NewUid(),
                        Name = incoming.Name.Trim(),
                        PortfolioCategory = role,
                        Color = incoming.Color is { } color && CategoryColors.IsValid(color)
                            ? color.ToUpperInvariant()
                            : CategoryColors.ForIndex(_categories.Count + NewCategories.Count),
                        IsArchived = incoming.IsArchived,
                        CreatedUtc = incoming.CreatedUtc ?? _now,
                        ModifiedUtc = incoming.ModifiedUtc ?? _now,
                    };
                    NewCategories[incoming] = category;
                    newNames.Add(category.Name);
                    target = category;
                }

                _targets[incoming] = target!;
                Plan.Categories.Add(new PlannedCategory
                {
                    Incoming = incoming,
                    Match = match,
                    ExistingId = match == CategoryMatch.New ? null : target!.Id,
                    TargetName = target!.Name,
                    TargetRole = target.PortfolioCategory,
                    CanCreate = canCreate || match == CategoryMatch.New,
                    EntryCount = count,
                });
            }
        }

        /// <summary>Where a subcategory from the file goes: one the ledger has, a new one, or null for a debt Saldo doesn't know.</summary>
        private Subcategory? Target(IncomingSubcategory incoming)
        {
            if (_subTargets.TryGetValue(incoming, out var known))
            {
                return known;
            }

            var category = _targets[incoming.Parent];
            Subcategory? target = null;
            if (category.Id != 0)
            {
                target = (incoming.Uid is { } uid ? _subcategories.FirstOrDefault(s => s.Uid == uid && s.CategoryId == category.Id) : null)
                    ?? _subcategories.FirstOrDefault(s => s.CategoryId == category.Id && CategoryService.NameOrder.Equals(s.Name, incoming.Name));
            }

            if (target is null && _newSubcategories.TryGetValue((category, incoming.Name.Trim()), out var made))
            {
                target = made;
            }

            // A debt starts with what is owed (Add debt asks), so a spreadsheet can't bring a new one in.
            if (target is null && !(category.PortfolioCategory == PortfolioCategory.Debt && _data.Source == ImportSource.Spreadsheet))
            {
                target = new Subcategory
                {
                    Uid = incoming.Uid is { } u && _takenUids.Add(u) ? u : NewUid(),
                    Name = incoming.Name.Trim(),
                    Category = category.Id == 0 ? category : null,
                    CategoryId = category.Id,
                    IsArchived = incoming.IsArchived,
                    YearlyRate = incoming.YearlyRate,
                    CreatedUtc = incoming.CreatedUtc ?? _now,
                    ModifiedUtc = incoming.ModifiedUtc ?? _now,
                };
                _newSubcategories[(category, target.Name)] = target;
            }

            _subTargets[incoming] = target;
            return target;
        }

        private Guid NewUid()
        {
            Guid uid;
            do
            {
                uid = Guid.NewGuid();
            }
            while (!_takenUids.Add(uid));
            return uid;
        }

        private static bool IsNew(Subcategory subcategory) => subcategory.Id == 0;

        /// <summary>Marks a new subcategory as made by the import, in the order first needed.</summary>
        private void Use(Subcategory subcategory)
        {
            if (_usedNewSubcategories.Add(subcategory))
            {
                _createOrder.Add(subcategory);
            }
        }

        // ---- entries -----------------------------------------------------------------------

        private void PlanEntries(HashSet<Guid> entryUids, IEnumerable<string> existingKeys)
        {
            var duplicates = existingKeys.GroupBy(k => k, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
            var seen = new HashSet<Guid>();

            foreach (var incoming in _data.Entries)
            {
                PlannedEntry Skip(ImportNote note, string where = "") => new() { Incoming = incoming, Status = PlannedStatus.Skipped, Included = false, Note = note, Where = where };

                if (incoming.Problem is { } problem)
                {
                    Plan.Entries.Add(Skip(problem));
                    continue;
                }

                var category = _targets[incoming.Category!];
                var subcategory = incoming.Subcategory is { } s ? Target(s) : null;
                var where = subcategory is null ? category.Name : $"{category.Name} › {subcategory.Name}";

                if (incoming.Uid is { } uid && (entryUids.Contains(uid) || !seen.Add(uid)))
                {
                    Plan.Entries.Add(new PlannedEntry
                    {
                        Incoming = incoming,
                        Status = entryUids.Contains(uid) ? PlannedStatus.AlreadyThere : PlannedStatus.Skipped,
                        Included = false,
                        Note = entryUids.Contains(uid) ? new ImportNote("Already in Saldo.") : new ImportNote("This row is in the file twice."),
                        Where = where,
                    });
                    continue;
                }

                if (category.PortfolioCategory == PortfolioCategory.Debt)
                {
                    if (incoming.Subcategory is null)
                    {
                        Plan.Entries.Add(Skip(new ImportNote("An entry in Debt must say which debt it is for."), where));
                        continue;
                    }

                    if (subcategory is null)
                    {
                        Plan.Entries.Add(Skip(new ImportNote("Saldo doesn't know the debt “{0}”. Add it on the Debt page first, then import again.", incoming.Subcategory.Name), where));
                        continue;
                    }
                }

                var key = DuplicateKey(incoming.Date, incoming.Amount, incoming.Type, incoming.Description);
                var status = PlannedStatus.New;
                if (duplicates.TryGetValue(key, out var left) && left > 0)
                {
                    duplicates[key] = left - 1;
                    status = PlannedStatus.LikelyDuplicate;
                }

                var included = _choices.Ticked.TryGetValue(incoming.Line, out var ticked) ? ticked : status == PlannedStatus.New;
                Plan.Entries.Add(new PlannedEntry
                {
                    Incoming = incoming,
                    Status = status,
                    Included = included,
                    Note = status == PlannedStatus.LikelyDuplicate
                        ? new ImportNote("Saldo already has an entry on that day with the same amount and description.")
                        : incoming.Remark ?? (incoming.Date > _today ? new ImportNote("Dated ahead: it counts from its day.") : null),
                    Where = where,
                });

                if (included && subcategory is not null && IsNew(subcategory))
                {
                    Use(subcategory);
                }
            }
        }

        /// <summary>What makes two entries look like one: the day, the amount in cents, the type, the description without case or edge spaces.</summary>
        private static string DuplicateKey(DateOnly date, decimal amount, EntryType type, string? description) =>
            string.Create(CultureInfo.InvariantCulture, $"{date:yyyy-MM-dd}|{Money.Round(amount):0.00}|{(int)type}|{(description ?? string.Empty).Trim().ToLowerInvariant()}");

        public Entry MakeEntry(IncomingEntry incoming, DateTime now)
        {
            var category = _targets[incoming.Category!];
            var subcategory = incoming.Subcategory is { } s ? Target(s) : null;

            // The ledger's rules for the two flags, as the entry dialog has them.
            var isOpeningBalance = incoming.IsOpeningBalance && category.PortfolioCategory.IsPortfolio();
            var type = isOpeningBalance ? EntryType.Expense : incoming.Type;
            var entry = new Entry
            {
                Uid = incoming.Uid ?? Guid.NewGuid(),
                Date = incoming.Date,
                Amount = Money.Checked(incoming.Amount),
                Type = type,
                Description = string.IsNullOrWhiteSpace(incoming.Description) ? null : incoming.Description.Trim(),
                IsOpeningBalance = isOpeningBalance,
                IsOneTimeBigExpense = incoming.IsOneTimeBigExpense && type == EntryType.Expense && !isOpeningBalance,
                CreatedUtc = incoming.CreatedUtc ?? now,
                ModifiedUtc = incoming.ModifiedUtc ?? now,
            };
            entry.SetOriginal(incoming.OriginalAmount, incoming.OriginalCurrency);

            if (category.Id == 0)
            {
                entry.Category = category;
            }
            else
            {
                entry.CategoryId = category.Id;
            }

            if (subcategory is not null)
            {
                if (IsNew(subcategory))
                {
                    entry.Subcategory = subcategory;
                }
                else
                {
                    entry.SubcategoryId = subcategory.Id;
                }
            }

            return entry;
        }

        // ---- valuations, the starting balance ----------------------------------------------

        private void PlanValuations(HashSet<Guid> valuationUids, HashSet<(int, int, DateOnly)> holdings)
        {
            var seen = new HashSet<(object, object?, DateOnly)>();
            foreach (var incoming in _data.Valuations)
            {
                PlannedValuation Plan(PlannedStatus status, ImportNote? note = null) => new() { Incoming = incoming, Status = status, Note = note };

                if (incoming.Uid is { } uid && valuationUids.Contains(uid))
                {
                    this.Plan.Valuations.Add(Plan(PlannedStatus.AlreadyThere, new ImportNote("Already in Saldo.")));
                    continue;
                }

                var category = _targets[incoming.Category];
                var subcategory = incoming.Subcategory is { } s ? Target(s) : null;
                ImportNote? problem =
                    !category.PortfolioCategory.IsPortfolio() && category.PortfolioCategory != PortfolioCategory.Debt
                        ? new ImportNote("A valuation belongs to Investment, Pension or a debt.")
                    : category.PortfolioCategory == PortfolioCategory.Debt && subcategory is null
                        ? new ImportNote("A balance update must say which debt it is for.")
                    : incoming.Value < 0m || incoming.Value > Money.Largest
                        ? new ImportNote("Saldo can't read this row.")
                    : incoming.Date.Year is < EntryService.EarliestYear or > EntryService.LatestYear
                        ? new ImportNote("Choose a date between {0} and {1}.", EntryService.EarliestYear, EntryService.LatestYear)
                    : null;
                if (problem is not null)
                {
                    this.Plan.Valuations.Add(Plan(PlannedStatus.Skipped, problem));
                    continue;
                }

                var existingHolding = category.Id != 0 && (subcategory is null || !IsNew(subcategory))
                    && holdings.Contains((category.Id, subcategory?.Id ?? 0, incoming.Date));
                if (existingHolding || !seen.Add((category, subcategory, incoming.Date)))
                {
                    this.Plan.Valuations.Add(Plan(PlannedStatus.Skipped, new ImportNote("Saldo already has a value for this on that day, and keeps it.")));
                    continue;
                }

                this.Plan.Valuations.Add(Plan(PlannedStatus.New));
                if (subcategory is not null && IsNew(subcategory))
                {
                    Use(subcategory);
                }
            }
        }

        public PortfolioValuation MakeValuation(IncomingValuation incoming, DateTime now)
        {
            var category = _targets[incoming.Category];
            var subcategory = incoming.Subcategory is { } s ? Target(s) : null;
            var valuation = new PortfolioValuation
            {
                Uid = incoming.Uid ?? Guid.NewGuid(),
                Date = incoming.Date,
                Value = Money.Checked(incoming.Value, allowZero: true),
                Notes = string.IsNullOrWhiteSpace(incoming.Notes) ? null : incoming.Notes,
                CreatedUtc = incoming.CreatedUtc ?? now,
                ModifiedUtc = incoming.ModifiedUtc ?? now,
            };
            valuation.SetOriginal(incoming.OriginalAmount, incoming.OriginalCurrency, allowZero: true);

            if (category.Id == 0)
            {
                valuation.Category = category;
            }
            else
            {
                valuation.CategoryId = category.Id;
            }

            if (subcategory is not null)
            {
                if (IsNew(subcategory))
                {
                    valuation.Subcategory = subcategory;
                }
                else
                {
                    valuation.SubcategoryId = subcategory.Id;
                }
            }

            return valuation;
        }

        private void PlanStartingBalance(StartingBalance? existing)
        {
            if (_data.StartingBalance is not { } incoming)
            {
                return;
            }

            (Plan.StartingBalance, Plan.StartingBalanceNote) =
                existing is not null && existing.Uid == incoming.Uid ? (PlannedStatus.AlreadyThere, new ImportNote("Already in Saldo."))
                : existing is not null ? (PlannedStatus.Skipped, new ImportNote("You already have a starting balance, and Saldo keeps it."))
                : incoming.Date > _today || incoming.Date.Year < EntryService.EarliestYear ? (PlannedStatus.Skipped, new ImportNote("A starting balance can't be dated after today."))
                : incoming.Amount < 0m || incoming.Amount > Money.Largest ? (PlannedStatus.Skipped, new ImportNote("Saldo can't read this row."))
                : (PlannedStatus.New, null);
        }

        /// <summary>
        /// Balance checks come in under the ledger's rules: a Uid the ledger has is already there, a
        /// day that has a check keeps it (one per day), nothing dated ahead, and nothing before the
        /// starting balance the ledger will have, since the running total counts from there.
        /// </summary>
        private void PlanBalanceChecks(HashSet<Guid> uids, HashSet<DateOnly> days, StartingBalance? existing)
        {
            var startDate = existing?.Date ?? (Plan.StartingBalance == PlannedStatus.New ? _data.StartingBalance?.Date : null);
            foreach (var incoming in _data.BalanceChecks.OrderBy(c => c.Line))
            {
                (PlannedStatus Status, ImportNote? Note) planned =
                    incoming.Uid is { } uid && uids.Contains(uid) ? (PlannedStatus.AlreadyThere, new ImportNote("Already in Saldo."))
                    : incoming.Date > _today ? (PlannedStatus.Skipped, new ImportNote("A balance check can't be dated after today."))
                    : incoming.Date.Year < EntryService.EarliestYear || incoming.Amount < 0m || incoming.Amount > Money.Largest
                        ? (PlannedStatus.Skipped, new ImportNote("Saldo can't read this row."))
                    : startDate is { } start && incoming.Date < start
                        ? (PlannedStatus.Skipped, new ImportNote("A balance check can't be dated before the starting balance."))
                    : !days.Add(incoming.Date) ? (PlannedStatus.Skipped, new ImportNote("Saldo already has a value for this on that day, and keeps it."))
                    : (PlannedStatus.New, null);
                Plan.BalanceChecks.Add(new PlannedBalanceCheck { Incoming = incoming, Status = planned.Status, Note = planned.Note });
            }
        }

        // ---- settings and the built-ins' names ---------------------------------------------

        private void PlanChanges()
        {
            if (_data.Source != ImportSource.SaldoExport)
            {
                return;
            }

            // The formats only make sense together: all of the file's, or none if they would not work.
            var formats = _settings.Where(s => s.Key.StartsWith("Format.", StringComparison.Ordinal)).ToDictionary(s => s.Key, s => s.Value.Value, StringComparer.Ordinal);
            foreach (var (key, value) in _data.Settings.Where(s => s.Key.StartsWith("Format.", StringComparison.Ordinal)))
            {
                formats[key] = value;
            }

            var formatsWork = FormatSettingsService.Validate(FormatSettingsService.FromStored(formats)) is null;

            foreach (var (key, value) in _data.Settings.OrderBy(s => s.Key, StringComparer.Ordinal))
            {
                if (!SaldoExport.SettingIsCarried(key) || (key.StartsWith("Format.", StringComparison.Ordinal) && !formatsWork))
                {
                    continue;
                }

                var current = _settings.GetValueOrDefault(key)?.Value;
                if (current != value)
                {
                    Plan.Changes.Add(new PlannedChange("AppSettings", key, "Value", key, current, value));
                }
            }

            // Investment, Pension and Debt as the file calls and colours them, when the ledger has its own.
            foreach (var planned in Plan.Categories.Where(c => c.Match is CategoryMatch.Same or CategoryMatch.Role && c.TargetRole != PortfolioCategory.None))
            {
                var category = _targets[planned.Incoming];
                var name = planned.Incoming.Name.Trim();
                if (name.Length is > 0 and <= Category.MaxNameLength && name != category.Name
                    && !_categories.Any(c => c.Id != category.Id && CategoryService.NameOrder.Equals(c.Name, name))
                    && !NewCategories.Values.Any(c => CategoryService.NameOrder.Equals(c.Name, name)))
                {
                    Plan.Changes.Add(new PlannedChange("Categories", SaldoExport.Uid(category.Uid), "Name", category.Name, category.Name, name));
                }

                if (planned.Incoming.Color is { } color && CategoryColors.IsValid(color) && !string.Equals(color, category.Color, StringComparison.OrdinalIgnoreCase))
                {
                    Plan.Changes.Add(new PlannedChange("Categories", SaldoExport.Uid(category.Uid), "Color", category.Name, category.Color, color.ToUpperInvariant()));
                }
            }
        }

        public void Apply(PlannedChange change, ImportBatch batch, DateTime now, SaldoDbContext context)
        {
            if (change.Table == "AppSettings")
            {
                var existing = _settings.GetValueOrDefault(change.Key);
                batch.Rows.Add(new ImportedRow { Table = "AppSettings", RowKey = change.Key, Column = "Value", Value = change.After, PreviousValue = JoinSetting(existing) });
                if (existing is null)
                {
                    var added = new AppSetting { Key = change.Key, Value = change.After };
                    _settings[change.Key] = added;
                    context.AppSettings.Add(added);
                }
                else
                {
                    existing.Value = change.After;
                }

                return;
            }

            var category = _categories.First(c => SaldoExport.Uid(c.Uid) == change.Key);
            if (!batch.Rows.Any(r => r.Table == "Categories" && r.RowKey == change.Key && r.Column == "ModifiedUtc"))
            {
                batch.Rows.Add(new ImportedRow { Table = "Categories", RowKey = change.Key, Column = "ModifiedUtc", Value = Ticks(now), PreviousValue = Ticks(category.ModifiedUtc) });
            }

            batch.Rows.Add(new ImportedRow { Table = "Categories", RowKey = change.Key, Column = change.Column, Value = change.After, PreviousValue = change.Before });
            if (change.Column == "Name")
            {
                category.Name = change.After;
            }
            else
            {
                category.Color = change.After;
            }

            category.ModifiedUtc = now;
        }

        // ---- what is created ---------------------------------------------------------------

        /// <summary>Decides which new categories and subcategories are made: from a Saldo export all of them; from a spreadsheet those something goes into.</summary>
        private void Settle()
        {
            var export = _data.Source == ImportSource.SaldoExport;
            if (export)
            {
                foreach (var incoming in _data.Categories)
                {
                    foreach (var subcategory in incoming.Subcategories)
                    {
                        if (Target(subcategory) is { } target && IsNew(target))
                        {
                            Use(target);
                        }
                    }
                }
            }

            var used = Plan.Entries.Where(e => e.Included).Select(e => e.Incoming.Category!).Select(c => _targets[c])
                .Concat(_usedNewSubcategories.Select(s => s.Category!).Where(c => c is not null))
                .ToHashSet();
            foreach (var planned in Plan.Categories)
            {
                if (planned.Match == CategoryMatch.New && NewCategories.TryGetValue(planned.Incoming, out var category))
                {
                    // Several of the file's categories can share one new one; it is made once.
                    var first = Plan.Categories.First(p => p.Match == CategoryMatch.New && NewCategories.GetValueOrDefault(p.Incoming) == category);
                    planned.WillCreate = first == planned && (export || used.Contains(category));
                }

                planned.NewSubcategories.AddRange(planned.Incoming.Subcategories
                    .Select(i => _subTargets.GetValueOrDefault(i))
                    .OfType<Subcategory>()
                    .Where(_usedNewSubcategories.Contains)
                    .Select(s => s.Name)
                    .Distinct(CategoryService.NameOrder)
                    .OrderBy(n => n, CategoryService.NameOrder));
            }
        }

        public IEnumerable<Subcategory> SubcategoriesToCreate() => _createOrder;

        private sealed class SubKeyComparer : IEqualityComparer<(Category Category, string Name)>
        {
            public bool Equals((Category Category, string Name) x, (Category Category, string Name) y) =>
                ReferenceEquals(x.Category, y.Category) && CategoryService.NameOrder.Equals(x.Name, y.Name);

            public int GetHashCode((Category Category, string Name) key) =>
                HashCode.Combine(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(key.Category), CategoryService.NameOrder.GetHashCode(key.Name));
        }
    }
}
