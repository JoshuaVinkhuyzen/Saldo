using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Saldo.Core.Data;
using Saldo.Core.Entities;
using Saldo.Core.Enums;
using Saldo.Core.Services;
using Saldo.Core.Transfer;

namespace Saldo.Core.Cloud.Sync;

/// <summary>
/// The ledger in a database, as sync sees it: every row (and carried setting) read into a
/// <see cref="SyncVersion"/>, and a merged state written back. Values are text exactly as they
/// travel: references as the Uids they point at, times in ticks, amounts plain with a dot, so a row
/// written on another device reads back with the same hash and is not taken for a change.
/// </summary>
public sealed class SyncLedger
{
    /// <summary>Put before a Uid, a name no one types: what a category is called for a moment while names move.</summary>
    private const string StandIn = "\u0001";

    private readonly SaldoDbContext _context;
    private readonly Dictionary<string, Category> _categories = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Subcategory> _subcategories = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    private readonly Dictionary<string, PortfolioValuation> _valuations = new(StringComparer.Ordinal);
    private readonly Dictionary<string, StartingBalance> _balances = new(StringComparer.Ordinal);
    private readonly Dictionary<string, BalanceCheck> _checks = new(StringComparer.Ordinal);
    private readonly Dictionary<string, AppSetting> _settings = new(StringComparer.Ordinal);
    private readonly HashSet<(string Kind, Guid Uid)> _deletedRecords = [];

    private SyncLedger(SaldoDbContext context) => _context = context;

    /// <summary>Every row and carried setting, by key, with no versions yet.</summary>
    public Dictionary<SyncKey, SyncVersion> Versions { get; } = [];

    /// <summary>Whether this device holds anything of its own: an entry, a valuation, a subcategory, a starting balance or a balance check.</summary>
    public bool HasData => _entries.Count > 0 || _valuations.Count > 0 || _subcategories.Count > 0 || _balances.Count > 0 || _checks.Count > 0;

    /// <summary>The entries in use (not deleted): what the first-sync question counts on this side.</summary>
    public int EntryCount => _entries.Values.Count(e => !e.IsDeleted);

    /// <summary>When anything of the ledger's own last changed here: an entry, a valuation, a subcategory, a starting balance or a check.</summary>
    public DateTime? LastChangeUtc =>
        _entries.Values.Select(e => (DateTime?)e.ModifiedUtc)
            .Concat(_valuations.Values.Select(v => (DateTime?)v.ModifiedUtc))
            .Concat(_subcategories.Values.Select(v => (DateTime?)v.ModifiedUtc))
            .Concat(_balances.Values.Select(v => (DateTime?)v.ModifiedUtc))
            .Concat(_checks.Values.Select(v => (DateTime?)v.ModifiedUtc))
            .Max();

    /// <summary>Reads the whole ledger through <paramref name="context"/>, tracked, ready to be written back.</summary>
    public static async Task<SyncLedger> ReadAsync(SaldoDbContext context, CancellationToken ct = default)
    {
        var ledger = new SyncLedger(context);
        await ledger.LoadAsync(ct);
        return ledger;
    }

    private async Task LoadAsync(CancellationToken ct)
    {
        foreach (var c in await _context.Categories.ToListAsync(ct))
        {
            _categories[Text(c.Uid)] = c;
        }

        foreach (var s in await _context.Subcategories.ToListAsync(ct))
        {
            _subcategories[Text(s.Uid)] = s;
        }

        foreach (var e in await _context.Entries.IgnoreQueryFilters().ToListAsync(ct))
        {
            _entries[Text(e.Uid)] = e;
        }

        foreach (var v in await _context.PortfolioValuations.ToListAsync(ct))
        {
            _valuations[Text(v.Uid)] = v;
        }

        foreach (var b in await _context.StartingBalances.ToListAsync(ct))
        {
            _balances[Text(b.Uid)] = b;
        }

        foreach (var c in await _context.BalanceChecks.ToListAsync(ct))
        {
            _checks[Text(c.Uid)] = c;
        }

        foreach (var s in await _context.AppSettings.ToListAsync(ct))
        {
            if (SaldoExport.SettingIsCarried(s.Key))
            {
                _settings[s.Key] = s;
            }
        }

        var categoryUid = _categories.Values.ToDictionary(c => c.Id, c => Text(c.Uid));
        var subcategoryUid = _subcategories.Values.ToDictionary(s => s.Id, s => Text(s.Uid));

        foreach (var (uid, c) in _categories)
        {
            Add(SyncTables.Categories, uid, c.ModifiedUtc, CategoryValues(c));
        }

        foreach (var (uid, s) in _subcategories)
        {
            Add(SyncTables.Subcategories, uid, s.ModifiedUtc, new()
            {
                ["Category"] = categoryUid.GetValueOrDefault(s.CategoryId),
                ["Name"] = s.Name,
                ["Archived"] = Bool(s.IsArchived),
                ["YearlyRate"] = s.YearlyRate is { } rate ? Number(rate) : null,
                ["CreatedUtc"] = Ticks(s.CreatedUtc),
                ["ModifiedUtc"] = Ticks(s.ModifiedUtc),
            });
        }

        foreach (var (uid, e) in _entries)
        {
            Add(SyncTables.Entries, uid, e.ModifiedUtc, new Dictionary<string, string?>
            {
                ["Date"] = Day(e.Date),
                ["Amount"] = Number(e.Amount),
                ["Type"] = e.Type.ToString(),
                ["Category"] = categoryUid.GetValueOrDefault(e.CategoryId),
                ["Subcategory"] = e.SubcategoryId is { } sub ? subcategoryUid.GetValueOrDefault(sub) : null,
                ["Description"] = e.Description,
                ["OneOff"] = Bool(e.IsOneTimeBigExpense),
                ["OpeningBalance"] = Bool(e.IsOpeningBalance),
                ["Deleted"] = Bool(e.IsDeleted),
                ["DeletedUtc"] = e.DeletedUtc is { } deleted ? Ticks(deleted) : null,
                ["CreatedUtc"] = Ticks(e.CreatedUtc),
                ["ModifiedUtc"] = Ticks(e.ModifiedUtc),
            }.With(e));
        }

        foreach (var (uid, v) in _valuations)
        {
            Add(SyncTables.Valuations, uid, v.ModifiedUtc, new Dictionary<string, string?>
            {
                ["Category"] = categoryUid.GetValueOrDefault(v.CategoryId),
                ["Subcategory"] = v.SubcategoryId is { } sub ? subcategoryUid.GetValueOrDefault(sub) : null,
                ["Date"] = Day(v.Date),
                ["Value"] = Number(v.Value),
                ["Notes"] = v.Notes,
                ["CreatedUtc"] = Ticks(v.CreatedUtc),
                ["ModifiedUtc"] = Ticks(v.ModifiedUtc),
            }.With(v));
        }

        foreach (var (uid, b) in _balances)
        {
            Add(SyncTables.StartingBalances, uid, b.ModifiedUtc, new Dictionary<string, string?>
            {
                ["Date"] = Day(b.Date),
                ["Amount"] = Number(b.Amount),
                ["ModifiedUtc"] = Ticks(b.ModifiedUtc),
            }.With(b));
        }

        foreach (var (uid, c) in _checks)
        {
            var values = new Dictionary<string, string?>
            {
                ["Date"] = Day(c.Date),
                ["Amount"] = Number(c.Amount),
                ["CreatedUtc"] = Ticks(c.CreatedUtc),
                ["ModifiedUtc"] = Ticks(c.ModifiedUtc),
            }.With(c);

            // Left out when there are none, as With does, so an older check hashes as it did.
            if (c.Places is { } places)
            {
                values["Places"] = places;
            }

            Add(SyncTables.BalanceChecks, uid, c.ModifiedUtc, values);
        }

        var formats = _settings.Values.Where(IsFormat).ToList();
        foreach (var s in _settings.Values.Where(s => !IsFormat(s)))
        {
            Add(SyncTables.Settings, s.Key, s.ModifiedUtc, new() { ["Value"] = s.Value, ["ModifiedUtc"] = Ticks(s.ModifiedUtc) });
        }

        if (formats.Count > 0)
        {
            var stamp = formats.Max(s => s.ModifiedUtc);
            var values = formats.ToDictionary(s => s.Key, s => (string?)s.Value);
            values["ModifiedUtc"] = Ticks(stamp);
            Add(SyncTables.Settings, SyncTables.FormatsKey, stamp, values);
        }

        // Rows removed for good: the latest note of each that is not here any more.
        foreach (var removed in (await _context.DeletedRecords.AsNoTracking().ToListAsync(ct)).OrderBy(d => d.DeletedUtc))
        {
            _deletedRecords.Add((removed.Kind, removed.Uid));
            var key = new SyncKey(removed.Kind, Text(removed.Uid));
            if (SyncTables.IsRow(removed.Kind) && (!Versions.TryGetValue(key, out var there) || there.Deleted))
            {
                Versions[key] = new SyncVersion(key, VersionVector.Empty, removed.DeletedUtc.Ticks, true, null);
            }
        }
    }

    private void Add(string table, string key, DateTime stamp, Dictionary<string, string?> values)
    {
        var id = new SyncKey(table, key);
        Versions[id] = new SyncVersion(id, VersionVector.Empty, stamp.Ticks, false, values);
    }

    /// <summary>Takes over what the amount was given as; a version without it was given in the main currency.</summary>
    private static void ReadOriginal(IConvertedAmount row, SyncVersion v)
    {
        row.OriginalAmount = v["OriginalAmount"] is { } amount ? decimal.Parse(amount, CultureInfo.InvariantCulture) : null;
        row.OriginalCurrency = v["OriginalCurrency"];
    }

    private static bool IsFormat(AppSetting setting) => setting.Key.StartsWith("Format.", StringComparison.Ordinal);

    private static Dictionary<string, string?> CategoryValues(Category c) => new()
    {
        ["Name"] = c.Name,
        ["Role"] = c.PortfolioCategory.ToString(),
        ["Color"] = c.Color,
        ["Archived"] = Bool(c.IsArchived),
        ["CreatedUtc"] = Ticks(c.CreatedUtc),
        ["ModifiedUtc"] = Ticks(c.ModifiedUtc),
    };

    // ---- writing back -----------------------------------------------------------------------------

    /// <summary>
    /// Makes the database hold <paramref name="target"/>: rows changed, added and removed, every one
    /// with the values and change stamps it has there. Removals leave a <see cref="DeletedRecord"/>
    /// with the time they were made. With <paramref name="replace"/>, whatever is here and not in
    /// the target goes too, with no note (it never reached the cloud), and so do the notes of
    /// removals and the imports that could be undone.
    /// Returns what kinds of data changed.
    /// </summary>
    public async Task<SyncChanges> ApplyAsync(IReadOnlyDictionary<SyncKey, SyncVersion> target, bool replace, CancellationToken ct = default)
    {
        _context.ApplyingSync = true;
        var changes = new SyncChanges();

        if (replace)
        {
            _context.DeletedRecords.RemoveRange(await _context.DeletedRecords.ToListAsync(ct));
            _context.ImportBatches.RemoveRange(await _context.ImportBatches.ToListAsync(ct));
            _deletedRecords.Clear();
        }

        // 1. Rows that go and that nothing points at: entries, valuations, starting balances, balance checks.
        RemoveGone(_entries, SyncTables.Entries, target, replace, changes);
        RemoveGone(_valuations, SyncTables.Valuations, target, replace, changes);
        RemoveGone(_balances, SyncTables.StartingBalances, target, replace, changes);
        RemoveGone(_checks, SyncTables.BalanceChecks, target, replace, changes);
        await _context.SaveChangesAsync(ct);

        // 2. Names and days that move out of each other's way first: a swap, or a category merged
        // into one of the same name, would trip the unique indexes. Categories that go keep a
        // stand-in name until what was in them has moved.
        var renamed = false;
        foreach (var (uid, c) in _categories)
        {
            var v = Live(target, SyncTables.Categories, uid);
            if (v is null || v["Name"] != c.Name)
            {
                c.Name = StandIn + uid;
                renamed = true;
            }
        }

        foreach (var (uid, s) in _subcategories)
        {
            var v = Live(target, SyncTables.Subcategories, uid);
            if (v is null || v["Name"] != s.Name)
            {
                s.Name = StandIn + uid;
                renamed = true;
            }
        }

        var parked = 0;
        foreach (var (uid, row) in _valuations)
        {
            if (Live(target, SyncTables.Valuations, uid) is { } v && v.Hash != Versions[new SyncKey(SyncTables.Valuations, uid)].Hash)
            {
                row.Date = DateOnly.MinValue.AddDays(++parked);
                renamed = true;
            }
        }

        // Balance checks are one per day too: a changed one is parked before another takes its day.
        foreach (var (uid, row) in _checks)
        {
            if (Live(target, SyncTables.BalanceChecks, uid) is { } v && v.Hash != Versions[new SyncKey(SyncTables.BalanceChecks, uid)].Hash)
            {
                row.Date = DateOnly.MinValue.AddDays(++parked);
                renamed = true;
            }
        }

        if (renamed)
        {
            await _context.SaveChangesAsync(ct);
        }

        // 3. Each table in turn, parents first, so a new row's references can be found.
        foreach (var table in SyncTables.Rows)
        {
            foreach (var v in LiveIn(target, table))
            {
                if (Differs(v))
                {
                    Write(v);
                    changes.Note(table);
                }
            }

            await _context.SaveChangesAsync(ct);
        }

        // 4. Subcategories and categories that go, now that nothing is in them.
        RemoveGone(_subcategories, SyncTables.Subcategories, target, replace, changes);
        await _context.SaveChangesAsync(ct);
        RemoveGone(_categories, SyncTables.Categories, target, replace, changes);
        foreach (var gone in target.Values.Where(v => v.Deleted && SyncTables.IsRow(v.Key.Table)))
        {
            NoteRemoval(gone);
        }

        ApplySettings(target, replace, changes);
        await _context.SaveChangesAsync(ct);
        _context.ApplyingSync = false;
        return changes;
    }

    /// <summary>Puts one version's values in its row, adding the row when there is none.</summary>
    private void Write(SyncVersion v)
    {
        var uid = v.Key.Key;
        switch (v.Key.Table)
        {
            case SyncTables.Categories:
                var c = _categories.GetValueOrDefault(uid);
                if (c is null)
                {
                    c = new Category { Name = v["Name"]!, Uid = Guid.Parse(uid) };
                    _context.Categories.Add(c);
                    _categories[uid] = c;
                }

                c.Name = v["Name"]!;
                c.PortfolioCategory = Enum.Parse<PortfolioCategory>(v["Role"]!);
                c.Color = v["Color"]!;
                c.IsArchived = v["Archived"] == "true";
                c.CreatedUtc = FromTicks(v["CreatedUtc"]);
                c.ModifiedUtc = FromTicks(v["ModifiedUtc"]);
                break;

            case SyncTables.Subcategories:
                var s = _subcategories.GetValueOrDefault(uid);
                if (s is null)
                {
                    s = new Subcategory { Name = v["Name"]!, Uid = Guid.Parse(uid) };
                    _context.Subcategories.Add(s);
                    _subcategories[uid] = s;
                }

                s.CategoryId = CategoryId(v["Category"]);
                s.Name = v["Name"]!;
                s.IsArchived = v["Archived"] == "true";
                s.YearlyRate = v["YearlyRate"] is { } rate ? decimal.Parse(rate, CultureInfo.InvariantCulture) : null;
                s.CreatedUtc = FromTicks(v["CreatedUtc"]);
                s.ModifiedUtc = FromTicks(v["ModifiedUtc"]);
                break;

            case SyncTables.Entries:
                var e = _entries.GetValueOrDefault(uid);
                if (e is null)
                {
                    e = new Entry { Uid = Guid.Parse(uid) };
                    _context.Entries.Add(e);
                    _entries[uid] = e;
                }

                e.Date = DateOnly.ParseExact(v["Date"]!, "yyyy-MM-dd", CultureInfo.InvariantCulture);
                e.Amount = decimal.Parse(v["Amount"]!, CultureInfo.InvariantCulture);
                e.Type = Enum.Parse<EntryType>(v["Type"]!);
                e.CategoryId = CategoryId(v["Category"]);
                e.SubcategoryId = v["Subcategory"] is { } entrySub ? SubcategoryId(entrySub) : null;
                e.Description = v["Description"];
                e.IsOneTimeBigExpense = v["OneOff"] == "true";
                e.IsOpeningBalance = v["OpeningBalance"] == "true";
                e.IsDeleted = v["Deleted"] == "true";
                e.DeletedUtc = v["DeletedUtc"] is { } deleted ? FromTicks(deleted) : null;
                e.CreatedUtc = FromTicks(v["CreatedUtc"]);
                ReadOriginal(e, v);
                e.ModifiedUtc = FromTicks(v["ModifiedUtc"]);
                break;

            case SyncTables.Valuations:
                var row = _valuations.GetValueOrDefault(uid);
                if (row is null)
                {
                    row = new PortfolioValuation { Uid = Guid.Parse(uid) };
                    _context.PortfolioValuations.Add(row);
                    _valuations[uid] = row;
                }

                row.CategoryId = CategoryId(v["Category"]);
                row.SubcategoryId = v["Subcategory"] is { } valuationSub ? SubcategoryId(valuationSub) : null;
                row.Date = DateOnly.ParseExact(v["Date"]!, "yyyy-MM-dd", CultureInfo.InvariantCulture);
                row.Value = decimal.Parse(v["Value"]!, CultureInfo.InvariantCulture);
                row.Notes = v["Notes"];
                row.CreatedUtc = FromTicks(v["CreatedUtc"]);
                ReadOriginal(row, v);
                row.ModifiedUtc = FromTicks(v["ModifiedUtc"]);
                break;

            case SyncTables.StartingBalances:
                var b = _balances.GetValueOrDefault(uid);
                if (b is null)
                {
                    b = new StartingBalance { Uid = Guid.Parse(uid) };
                    _context.StartingBalances.Add(b);
                    _balances[uid] = b;
                }

                b.Date = DateOnly.ParseExact(v["Date"]!, "yyyy-MM-dd", CultureInfo.InvariantCulture);
                b.Amount = decimal.Parse(v["Amount"]!, CultureInfo.InvariantCulture);
                ReadOriginal(b, v);
                b.ModifiedUtc = FromTicks(v["ModifiedUtc"]);
                break;

            case SyncTables.BalanceChecks:
                var check = _checks.GetValueOrDefault(uid);
                if (check is null)
                {
                    check = new BalanceCheck { Uid = Guid.Parse(uid) };
                    _context.BalanceChecks.Add(check);
                    _checks[uid] = check;
                }

                check.Date = DateOnly.ParseExact(v["Date"]!, "yyyy-MM-dd", CultureInfo.InvariantCulture);
                check.Amount = decimal.Parse(v["Amount"]!, CultureInfo.InvariantCulture);
                check.CreatedUtc = FromTicks(v["CreatedUtc"]);
                ReadOriginal(check, v);
                check.Places = v["Places"];
                check.ModifiedUtc = FromTicks(v["ModifiedUtc"]);
                break;
        }
    }

    /// <summary>The live row of a key, if this device has one.</summary>
    private object? RowOf(SyncKey key) => key.Table switch
    {
        SyncTables.Categories => _categories.GetValueOrDefault(key.Key),
        SyncTables.Subcategories => _subcategories.GetValueOrDefault(key.Key),
        SyncTables.Entries => _entries.GetValueOrDefault(key.Key),
        SyncTables.Valuations => _valuations.GetValueOrDefault(key.Key),
        SyncTables.StartingBalances => _balances.GetValueOrDefault(key.Key),
        SyncTables.BalanceChecks => _checks.GetValueOrDefault(key.Key),
        _ => null,
    };

    /// <summary>
    /// Makes one version the current one here, as a change made on this device now: it is stamped
    /// now and travels at the next sync. Putting a conflict's other side back goes through here.
    /// A removal removes the row (an entry goes to the bin); a row that something still uses is refused.
    /// </summary>
    /// <param name="makeRoom">Rows that must go first: the valuation or balance check on the same day, the other starting balance.</param>
    /// <exception cref="UserErrorException">It can't be put back as things are.</exception>
    public async Task PutAsync(SyncVersion version, IEnumerable<SyncKey> makeRoom, DateTime nowUtc, CancellationToken ct = default)
    {
        _context.ApplyingSync = false;
        var removed = false;
        foreach (var key in makeRoom)
        {
            if (RowOf(key) is { } other)
            {
                _context.Remove(other);
                Forget(key);
                removed = true;
            }
        }

        if (removed)
        {
            await _context.SaveChangesAsync(ct);
        }

        if (version.IsGone)
        {
            if (RowOf(version.Key) is Entry entry)
            {
                entry.IsDeleted = true;
                entry.DeletedUtc = nowUtc;
                entry.ModifiedUtc = nowUtc;
            }
            else if (RowOf(version.Key) is { } row)
            {
                if (IsUsed(version.Key))
                {
                    throw new UserErrorException("That can't be removed again: something uses it now.");
                }

                _context.Remove(row);
                Forget(version.Key);
            }
        }
        else
        {
            var stamp = nowUtc.Ticks.ToString(CultureInfo.InvariantCulture);
            try
            {
                Write(version.WithValues(version.Versions, new Dictionary<string, string?> { ["ModifiedUtc"] = stamp }));
            }
            catch (InvalidOperationException)
            {
                throw new UserErrorException("That can't be put back: the category it was in is gone.");
            }

            // A row brought back is no longer a removal.
            var gone = Guid.Parse(version.Key.Key);
            _context.DeletedRecords.RemoveRange(await _context.DeletedRecords.Where(d => d.Uid == gone).ToListAsync(ct));
        }

        await _context.SaveChangesAsync(ct);
    }

    private bool IsUsed(SyncKey key)
    {
        switch (key.Table)
        {
            case SyncTables.Categories:
                var category = _categories[key.Key].Id;
                return _entries.Values.Any(e => !e.IsDeleted && e.CategoryId == category)
                    || _valuations.Values.Any(v => v.CategoryId == category)
                    || _subcategories.Values.Any(s => s.CategoryId == category);
            case SyncTables.Subcategories:
                var subcategory = _subcategories[key.Key].Id;
                return _entries.Values.Any(e => !e.IsDeleted && e.SubcategoryId == subcategory)
                    || _valuations.Values.Any(v => v.SubcategoryId == subcategory);
            default:
                return false;
        }
    }

    private void Forget(SyncKey key)
    {
        _ = key.Table switch
        {
            SyncTables.Categories => _categories.Remove(key.Key),
            SyncTables.Subcategories => _subcategories.Remove(key.Key),
            SyncTables.Entries => _entries.Remove(key.Key),
            SyncTables.Valuations => _valuations.Remove(key.Key),
            SyncTables.StartingBalances => _balances.Remove(key.Key),
            SyncTables.BalanceChecks => _checks.Remove(key.Key),
            _ => false,
        };
    }

    private bool Differs(SyncVersion target) =>
        !Versions.TryGetValue(target.Key, out var mine) || mine.Deleted || mine.Hash != target.Hash;

    private void RemoveGone<T>(Dictionary<string, T> rows, string table, IReadOnlyDictionary<SyncKey, SyncVersion> target, bool replace, SyncChanges changes)
        where T : class
    {
        foreach (var (uid, row) in rows.ToList())
        {
            var wanted = target.GetValueOrDefault(new SyncKey(table, uid));
            if (wanted is null ? replace : wanted.Deleted)
            {
                _context.Remove(row);
                rows.Remove(uid);
                changes.Note(table);
            }
        }
    }

    private void NoteRemoval(SyncVersion gone)
    {
        var uid = Guid.Parse(gone.Key.Key);
        if (_deletedRecords.Add((gone.Key.Table, uid)))
        {
            _context.DeletedRecords.Add(new DeletedRecord { Uid = uid, Kind = gone.Key.Table, DeletedUtc = new DateTime(gone.Stamp, DateTimeKind.Utc) });
        }
    }

    private void ApplySettings(IReadOnlyDictionary<SyncKey, SyncVersion> target, bool replace, SyncChanges changes)
    {
        var wanted = new Dictionary<string, (string? Value, DateTime Stamp)>(StringComparer.Ordinal);
        var removed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var v in target.Values.Where(v => v.Key.Table == SyncTables.Settings))
        {
            if (v.Key.Key == SyncTables.FormatsKey)
            {
                if (v.Deleted)
                {
                    removed.UnionWith(_settings.Keys.Where(k => k.StartsWith("Format.", StringComparison.Ordinal)));
                    continue;
                }

                foreach (var (key, value) in v.Values!.Where(p => p.Key != "ModifiedUtc"))
                {
                    wanted[key] = (value, new DateTime(v.Stamp, DateTimeKind.Utc));
                }

                // The formats come as a set: one this device has and the set doesn't goes.
                removed.UnionWith(_settings.Keys.Where(k => k.StartsWith("Format.", StringComparison.Ordinal) && !v.Values!.ContainsKey(k)));
            }
            else if (v.Deleted)
            {
                removed.Add(v.Key.Key);
            }
            else
            {
                wanted[v.Key.Key] = (v["Value"], new DateTime(v.Stamp, DateTimeKind.Utc));
            }
        }

        if (replace)
        {
            removed.UnionWith(_settings.Keys.Where(k => !wanted.ContainsKey(k)));
        }

        foreach (var key in removed.Where(k => !wanted.ContainsKey(k)))
        {
            if (_settings.Remove(key, out var setting))
            {
                _context.AppSettings.Remove(setting);
                changes.Settings = true;
            }
        }

        foreach (var (key, (value, stamp)) in wanted)
        {
            // Never a setting this device keeps to itself (the theme), whatever a file says.
            if (value is null || !SaldoExport.SettingIsCarried(key))
            {
                continue;
            }

            if (!_settings.TryGetValue(key, out var setting))
            {
                setting = new AppSetting { Key = key, Value = value, ModifiedUtc = stamp };
                _context.AppSettings.Add(setting);
                _settings[key] = setting;
                changes.Settings = true;
            }
            else if (setting.Value != value || setting.ModifiedUtc != stamp)
            {
                changes.Settings |= setting.Value != value;
                setting.Value = value;
                setting.ModifiedUtc = stamp;
            }
        }
    }

    private int CategoryId(string? uid) =>
        uid is not null && _categories.TryGetValue(uid, out var c) ? c.Id : throw new InvalidOperationException("A row points at a category sync does not have.");

    private int SubcategoryId(string uid) =>
        _subcategories.TryGetValue(uid, out var s) ? s.Id : throw new InvalidOperationException("A row points at a subcategory sync does not have.");

    private static SyncVersion? Live(IReadOnlyDictionary<SyncKey, SyncVersion> target, string table, string uid) =>
        target.GetValueOrDefault(new SyncKey(table, uid)) is { Deleted: false } v ? v : null;

    private static IEnumerable<SyncVersion> LiveIn(IReadOnlyDictionary<SyncKey, SyncVersion> target, string table) =>
        target.Values.Where(v => v.Key.Table == table && !v.Deleted).OrderBy(v => v.Key.Key, StringComparer.Ordinal);

    // ---- values as text ---------------------------------------------------------------------------

    public static string Text(Guid uid) => uid.ToString("D");

    private static string Bool(bool value) => value ? "true" : "false";

    private static string Ticks(DateTime value) => value.Ticks.ToString(CultureInfo.InvariantCulture);

    private static DateTime FromTicks(string? ticks) => new(long.Parse(ticks!, CultureInfo.InvariantCulture), DateTimeKind.Utc);

    private static string Day(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>A decimal without trailing zeros, so 12.50 and 12.5 are one value.</summary>
    public static string Number(decimal value) => value.ToString("0.############################", CultureInfo.InvariantCulture);
}

/// <summary>What a sync changed on this device, so the pages that show it reload.</summary>
public sealed class SyncChanges
{
    public bool Entries { get; set; }

    public bool Categories { get; set; }

    public bool Valuations { get; set; }

    /// <summary>A carried setting: the look, the language, the formats or a page's choice.</summary>
    public bool Settings { get; set; }

    public bool Any => Entries || Categories || Valuations || Settings;

    public void Note(string table)
    {
        switch (table)
        {
            case SyncTables.Categories or SyncTables.Subcategories:
                Categories = true;
                break;
            case SyncTables.Valuations:
                Valuations = true;
                break;
            default:
                Entries = true;
                break;
        }
    }

    public void Add(SyncChanges other)
    {
        Entries |= other.Entries;
        Categories |= other.Categories;
        Valuations |= other.Valuations;
        Settings |= other.Settings;
    }
}

internal static class SyncValues
{
    /// <summary>
    /// Adds what an amount was given as, and only when it was given in another currency: a row
    /// without one then hashes as it did before Saldo knew about currencies, so the first sync after
    /// the update doesn't take every row for a change.
    /// </summary>
    public static Dictionary<string, string?> With(this Dictionary<string, string?> values, IConvertedAmount row)
    {
        if (row.OriginalAmount is { } amount && row.OriginalCurrency is { } currency)
        {
            values["OriginalAmount"] = SyncLedger.Number(amount);
            values["OriginalCurrency"] = currency;
        }

        return values;
    }
}
