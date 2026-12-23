using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Saldo.Core.Cloud.Sync;
using Saldo.Core.Entities;
using Saldo.Core.Services;
using Saldo.Core.Tests.TestSupport;

namespace Saldo.Core.Tests;

/// <summary>The merge's pieces on their own, and every released version's golden ledger carried whole to a new device.</summary>
public sealed class SyncMergeTests : IDisposable
{
    private static readonly Guid A = new("aaaaaaaa-0000-4000-8000-000000000001");
    private static readonly Guid B = new("bbbbbbbb-0000-4000-8000-000000000002");
    private static readonly SyncKey Row = new(SyncTables.Entries, "row");

    private readonly SyncTestCloud _cloud = new();

    public void Dispose() => _cloud.Dispose();

    [Fact]
    public void Version_vectors_order_versions_without_a_clock()
    {
        var start = VersionVector.Empty.With(A, 1);
        var edited = start.With(B, 4);
        var other = start.With(A, 2);

        Assert.Equal(VersionOrder.Before, start.Compare(edited));
        Assert.Equal(VersionOrder.After, edited.Compare(start));
        Assert.Equal(VersionOrder.Concurrent, edited.Compare(other));
        Assert.Equal(VersionOrder.Same, edited.Compare(VersionVector.Parse(edited.ToString())));
        Assert.Equal(VersionOrder.After, edited.Merge(other).Compare(other));
        Assert.Equal(VersionOrder.After, edited.Merge(other).Compare(edited));
    }

    [Fact]
    public void A_version_made_knowing_another_wins_even_with_an_earlier_clock()
    {
        var first = Version(VersionVector.Empty.With(A, 1), stamp: 2_000, amount: "10");
        var after = Version(first.Versions.With(B, 1), stamp: 1_000, amount: "12");
        var found = new List<FoundConflict>();

        Assert.Same(after, SyncMerge.Merge(first, after, found));
        Assert.Same(after, SyncMerge.Merge(after, first, found));
        Assert.Empty(found);
    }

    [Fact]
    public void Concurrent_versions_keep_the_later_and_note_the_other_unless_they_hold_the_same()
    {
        var mine = Version(VersionVector.Empty.With(A, 1), stamp: 1_000, amount: "10");
        var theirs = Version(VersionVector.Empty.With(B, 1), stamp: 2_000, amount: "12");
        var found = new List<FoundConflict>();

        var merged = SyncMerge.Merge(mine, theirs, found);
        Assert.Equal("12", merged["Amount"]);
        Assert.Equal(VersionOrder.After, merged.Versions.Compare(mine.Versions));
        Assert.Equal(VersionOrder.After, merged.Versions.Compare(theirs.Versions));
        var conflict = Assert.Single(found);
        Assert.Same(mine, conflict.Lost);

        // The same clash found the other way round is the same conflict.
        var again = new List<FoundConflict>();
        SyncMerge.Merge(theirs, mine, again);
        Assert.Equal(conflict.Id, Assert.Single(again).Id);

        // Two devices that made the same change (only the time differs): no conflict.
        var same = new List<FoundConflict>();
        SyncMerge.Merge(mine, Version(VersionVector.Empty.With(B, 1), stamp: 3_000, amount: "10"), same);
        Assert.Empty(same);
    }

    public static TheoryData<string> Versions => GoldenDatabaseTests.Versions;

    [Theory]
    [MemberData(nameof(Versions))]
    public async Task Each_golden_ledger_reaches_a_new_device_value_for_value(string version)
    {
        var pc = _cloud.Device("PC");
        SqliteConnection.ClearAllPools();
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Golden", $"saldo-{version}.db"), pc.Db.DatabaseFilePath, overwrite: true);
        await using (var context = await pc.Db.ContextFactory.CreateDbContextAsync())
        {
            await context.Database.MigrateAsync();
        }

        await pc.Db.Entries.TidyStoredAmountsAsync();
        await pc.ConnectAsync();
        await pc.SyncedAsync();

        var phone = _cloud.Device("Phone");
        await phone.ConnectAsync();
        await phone.SyncedAsync();

        await SyncTestCloud.AssertSameAsync(pc, phone);
    }

    private static SyncVersion Version(VersionVector versions, long stamp, string amount) =>
        new(Row, versions, stamp, false, new Dictionary<string, string?> { ["Amount"] = amount, ["ModifiedUtc"] = stamp.ToString(System.Globalization.CultureInfo.InvariantCulture) });
}
