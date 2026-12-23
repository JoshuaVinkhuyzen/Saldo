using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Saldo.Core.Entities;
using Saldo.Core.Services;

namespace Saldo.Core.Cloud.Sync;

/// <summary>A clash found while merging: which row, what kind, the version kept and the one that lost.</summary>
public sealed record FoundConflict(SyncKey Key, SyncConflictKind Kind, SyncVersion? Lost, SyncVersion? Won)
{
    /// <summary>
    /// The same clash found on two devices is one conflict: its id comes from the row and the two
    /// versions, so the copies sync brings together fall on one another.
    /// </summary>
    public Guid Id
    {
        get
        {
            var text = $"{Key.Table}\n{Key.Key}\n{(int)Kind}\n{Lost?.Hash}\n{Won?.Hash}";
            return new Guid(SHA256.HashData(Encoding.UTF8.GetBytes(text)).AsSpan(0, 16));
        }
    }
}

/// <summary>
/// Merging every device's versions of the ledger into one (0.5.0). Pure: no database, no cloud, so
/// each rule is tested on its own.
/// <list type="number">
/// <item><b>Row by row</b>, by <see cref="VersionVector"/>: a version made knowing another replaces
/// it, whatever the clocks say.</item>
/// <item><b>Two versions neither of which saw the other</b> (a conflict, a removal against an edit
/// included): the later change wins, by the row's change time, and the other is kept as a
/// <see cref="FoundConflict"/>. Unless they hold the same, which is no conflict at all.</item>
/// <item><b>Rows that clash by rule rather than by Uid</b> (<see cref="ApplyRules"/>): two categories of
/// one name are merged into one, two valuations of one holding on one day and two starting
/// balances keep the later one and set the other aside, and a category removed on one device while
/// another used it is kept.</item>
/// </list>
/// Every device merging the same versions comes to the same ledger, so they agree without a server.
/// </summary>
public static class SyncMerge
{
    /// <summary>The built-in categories: when two clash, one of these is the one kept.</summary>
    private static readonly HashSet<string> BuiltIns =
        [Category.InvestmentUid.ToString("D"), Category.PensionUid.ToString("D"), Category.DebtUid.ToString("D")];

    /// <summary>
    /// Merges the versions of one row from several devices into one. The result knows every
    /// version it was made from, so it replaces each of them wherever it goes.
    /// </summary>
    public static SyncVersion Merge(SyncVersion a, SyncVersion b, ICollection<FoundConflict> found)
    {
        switch (a.Versions.Compare(b.Versions))
        {
            case VersionOrder.After:
                return a;
            case VersionOrder.Before:
                return b;
            case VersionOrder.Same:
                return Later(a, b);
        }

        var winner = Later(a, b);
        var loser = ReferenceEquals(winner, a) ? b : a;
        if (a.Meaning != b.Meaning)
        {
            found.Add(new FoundConflict(a.Key, SyncConflictKind.Edited, loser, winner));
        }

        return winner.WithVersions(a.Versions.Merge(b.Versions));
    }

    /// <summary>
    /// Of two versions neither of which saw the other, the one changed later, by the change time
    /// the device that made it gave it. A clock that is off can make the earlier one win; the other
    /// is kept all the same. A tie (rare: to the tenth of a microsecond) goes by the hash, so every
    /// device picks the same one.
    /// </summary>
    public static SyncVersion Later(SyncVersion a, SyncVersion b)
    {
        if (a.Stamp != b.Stamp)
        {
            return a.Stamp > b.Stamp ? a : b;
        }

        return string.CompareOrdinal(a.Hash, b.Hash) >= 0 ? a : b;
    }

    /// <summary>
    /// Every row of <paramref name="local"/> and of each other device's <paramref name="remotes"/>,
    /// merged. <paramref name="lastLive"/> collects, per row, the latest version that was not a
    /// removal, so a category removed while in use elsewhere can be brought back.
    /// </summary>
    public static Dictionary<SyncKey, SyncVersion> MergeAll(
        IReadOnlyDictionary<SyncKey, SyncVersion> local,
        IEnumerable<IReadOnlyDictionary<SyncKey, SyncVersion>> remotes,
        ICollection<FoundConflict> found,
        Dictionary<SyncKey, SyncVersion> lastLive)
    {
        var merged = new Dictionary<SyncKey, SyncVersion>(local);
        foreach (var version in local.Values)
        {
            NoteLive(lastLive, version);
        }

        foreach (var remote in remotes)
        {
            foreach (var (key, version) in remote)
            {
                NoteLive(lastLive, version);
                merged[key] = merged.TryGetValue(key, out var mine) ? Merge(mine, version, found) : version;
            }
        }

        return merged;
    }

    private static void NoteLive(Dictionary<SyncKey, SyncVersion> lastLive, SyncVersion version)
    {
        if (!version.Deleted && SyncTables.IsRow(version.Key.Table)
            && (!lastLive.TryGetValue(version.Key, out var seen) || Later(seen, version) == version))
        {
            lastLive[version.Key] = version;
        }
    }

    /// <summary>
    /// Settles what the ledger's own rules allow only once, in <paramref name="state"/>. Every row a
    /// rule changes gets a new version from this device (<paramref name="device"/>,
    /// <paramref name="counter"/>), so the settlement travels. Every device settles the same state the
    /// same way. Returns how many rows a rule changed.
    /// </summary>
    public static int ApplyRules(
        Dictionary<SyncKey, SyncVersion> state,
        IReadOnlyDictionary<SyncKey, SyncVersion> lastLive,
        Guid device,
        long counter,
        DateTime nowUtc,
        ICollection<FoundConflict> found)
    {
        var rules = new Rules(state, lastLive, device, counter, nowUtc.Ticks, found);
        rules.MergeCategories();
        rules.MergeSubcategories();
        rules.KeepWhatIsUsed();
        rules.OnePerDay();
        rules.OneStartingBalance();
        rules.OneCheckPerDay();
        return rules.Changed;
    }

    private sealed class Rules(
        Dictionary<SyncKey, SyncVersion> state,
        IReadOnlyDictionary<SyncKey, SyncVersion> lastLive,
        Guid device,
        long counter,
        long now,
        ICollection<FoundConflict> found)
    {
        public int Changed { get; private set; }

        private IEnumerable<SyncVersion> Live(string table) =>
            state.Values.Where(v => v.Key.Table == table && !v.Deleted).OrderBy(v => v.Key.Key, StringComparer.Ordinal).ToList();

        private void Set(SyncVersion version)
        {
            state[version.Key] = version;
            Changed++;
        }

        private VersionVector Next(SyncVersion version) => version.Versions.With(device, counter);

        private void Change(SyncVersion version, IReadOnlyDictionary<string, string?> changes) =>
            Set(version.WithValues(Next(version), changes));

        private void Remove(SyncVersion version) => Set(version.AsDeleted(Next(version), Math.Max(now, version.Stamp + 1)));

        // ---- names: two categories (or two subcategories of one) called the same become one ------

        public void MergeCategories()
        {
            // One per role (Investment, Pension, Debt): the built-ins have fixed Uids, but a ledger
            // from before they did may have adopted its own.
            foreach (var group in Live(SyncTables.Categories).Where(c => c["Role"] is { } role && role != "None").GroupBy(c => c["Role"]).Where(g => g.Count() > 1).ToList())
            {
                MergeInto(group.ToList(), SyncTables.Categories);
            }

            foreach (var group in Live(SyncTables.Categories).GroupBy(c => c["Name"] ?? string.Empty, CategoryService.NameOrder).Where(g => g.Count() > 1).ToList())
            {
                MergeInto(group.ToList(), SyncTables.Categories);
            }
        }

        public void MergeSubcategories()
        {
            foreach (var group in Live(SyncTables.Subcategories)
                         .GroupBy(s => (Parent: s["Category"] ?? string.Empty, Name: s["Name"] ?? string.Empty), new ParentAndName())
                         .Where(g => g.Count() > 1)
                         .ToList())
            {
                MergeInto(group.ToList(), SyncTables.Subcategories);
            }
        }

        /// <summary>
        /// The one kept is a built-in if there is one, else the oldest, so the same one is kept on
        /// every device. What used the others is moved over; their colours and names are kept in a
        /// note, in case.
        /// </summary>
        private void MergeInto(List<SyncVersion> same, string table)
        {
            var kept = same
                .OrderByDescending(v => BuiltIns.Contains(v.Key.Key))
                .ThenBy(v => long.TryParse(v["CreatedUtc"], CultureInfo.InvariantCulture, out var created) ? created : long.MaxValue)
                .ThenBy(v => v.Key.Key, StringComparer.Ordinal)
                .First();

            foreach (var other in same.Where(v => v != kept))
            {
                var reference = table == SyncTables.Categories ? "Category" : "Subcategory";
                foreach (var user in state.Values.Where(v => !v.Deleted && v[reference] == other.Key.Key).ToList())
                {
                    Change(user, new Dictionary<string, string?> { [reference] = kept.Key.Key });
                }

                var keptNow = state[kept.Key];
                var changes = new Dictionary<string, string?>();
                if (keptNow["Archived"] == "true" && other["Archived"] == "false")
                {
                    changes["Archived"] = "false";
                }

                if (table == SyncTables.Subcategories && keptNow["YearlyRate"] is null && other["YearlyRate"] is not null)
                {
                    changes["YearlyRate"] = other["YearlyRate"];
                }

                if (changes.Count > 0)
                {
                    Change(keptNow, changes);
                }

                found.Add(new FoundConflict(other.Key, SyncConflictKind.Merged, other, state[kept.Key]));
                Remove(other);
            }
        }

        // ---- a removal never leaves a row without what it points at -----------------------------

        public void KeepWhatIsUsed()
        {
            // Subcategories first: one brought back may need its category back too.
            foreach (var (reference, table) in new[] { ("Subcategory", SyncTables.Subcategories), ("Category", SyncTables.Categories) })
            {
                foreach (var user in state.Values.Where(v => !v.Deleted && v[reference] is not null).ToList())
                {
                    var parentKey = new SyncKey(table, user[reference]!);
                    if (state.TryGetValue(parentKey, out var parent) && !parent.Deleted)
                    {
                        continue;
                    }

                    if (user.IsGone)
                    {
                        // An entry in the bin goes with what it was in, as it does when a category
                        // is deleted here.
                        Remove(user);
                    }
                    else if (lastLive.TryGetValue(parentKey, out var live))
                    {
                        var versions = Next(parent ?? live).Merge(live.Versions).With(device, counter);
                        var back = new SyncVersion(parentKey, versions, Math.Max(now, Math.Max(live.Stamp, parent?.Stamp ?? 0) + 1), false, live.Values);
                        found.Add(new FoundConflict(parentKey, SyncConflictKind.KeptInUse, parent, back));
                        Set(back);
                    }
                    else
                    {
                        // Nothing anywhere says what it pointed at: it is set aside, whole, to be put back by hand.
                        found.Add(new FoundConflict(user.Key, SyncConflictKind.Edited, user, null));
                        Remove(user);
                    }
                }
            }
        }

        // ---- one valuation per holding per day, one starting balance per ledger -------------------

        public void OnePerDay()
        {
            foreach (var day in Live(SyncTables.Valuations)
                         .GroupBy(v => (v["Category"], v["Subcategory"], v["Date"]))
                         .Where(g => g.Count() > 1)
                         .ToList())
            {
                KeepLatest(day.ToList(), SyncConflictKind.SameDay);
            }
        }

        public void OneStartingBalance()
        {
            var balances = Live(SyncTables.StartingBalances).ToList();
            if (balances.Count > 1)
            {
                KeepLatest(balances, SyncConflictKind.StartingBalance);
            }
        }

        /// <summary>One balance check per day (0.5.0): two on one day, made on two devices, keep the later; the other is set aside.</summary>
        public void OneCheckPerDay()
        {
            foreach (var day in Live(SyncTables.BalanceChecks).GroupBy(c => c["Date"]).Where(g => g.Count() > 1).ToList())
            {
                KeepLatest(day.ToList(), SyncConflictKind.SameDay);
            }
        }

        private void KeepLatest(List<SyncVersion> clashing, SyncConflictKind kind)
        {
            var kept = clashing.Aggregate(Later);
            foreach (var other in clashing.Where(v => v != kept))
            {
                found.Add(new FoundConflict(other.Key, kind, other, kept));
                Remove(other);
            }
        }
    }

    private sealed class ParentAndName : IEqualityComparer<(string Parent, string Name)>
    {
        public bool Equals((string Parent, string Name) x, (string Parent, string Name) y) =>
            x.Parent == y.Parent && CategoryService.NameOrder.Equals(x.Name, y.Name);

        public int GetHashCode((string Parent, string Name) obj) =>
            HashCode.Combine(obj.Parent, CategoryService.NameOrder.GetHashCode(obj.Name));
    }
}
