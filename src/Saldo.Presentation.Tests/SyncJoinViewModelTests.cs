using Saldo.Core.Cloud.Sync;
using Saldo.Presentation.Tests.TestSupport;
using Saldo.Presentation.ViewModels;

namespace Saldo.Presentation.Tests;

/// <summary>
/// The question a device with data asks the first time it meets a cloud with data (0.6.0): what
/// each side holds, which changed last, and what each answer closes with.
/// </summary>
public class SyncJoinViewModelTests : ViewModelTest
{
    private static JoinSummary Summary(DateTime? here, DateTime? cloud) => new()
    {
        LocalEntries = 3,
        LocalChangedUtc = here,
        CloudEntries = 1,
        CloudWrittenUtc = cloud,
        CloudDevices = ["DESKTOP"],
    };

    [Fact]
    public void ItSaysWhatEachSideHolds_AndThatTheCloudIsNewer()
    {
        var question = new SyncJoinViewModel(Summary(new DateTime(2026, 6, 1, 10, 0, 0, DateTimeKind.Utc), new DateTime(2026, 6, 14, 10, 0, 0, DateTimeKind.Utc)), Format);

        Assert.True(question.HasSummary);
        Assert.StartsWith("3 entries, last changed ", question.HereText, StringComparison.Ordinal);
        Assert.StartsWith("1 entry, last synced ", question.CloudText, StringComparison.Ordinal);
        Assert.EndsWith("(from DESKTOP)", question.CloudText, StringComparison.Ordinal);
        Assert.Equal("The cloud's data changed more recently than this device's.", question.NewerText);
    }

    [Fact]
    public void ThisDeviceNewer_IsSaidToo_AndWithoutASummaryNothingIsClaimed()
    {
        var newer = new SyncJoinViewModel(Summary(new DateTime(2026, 6, 14, 10, 0, 0, DateTimeKind.Utc), new DateTime(2026, 6, 1, 10, 0, 0, DateTimeKind.Utc)), Format);
        Assert.Equal("This device's data changed more recently than the cloud's.", newer.NewerText);

        var unknown = new SyncJoinViewModel(null, Format);
        Assert.False(unknown.HasSummary);
        Assert.False(unknown.HasNewer);
    }

    [Fact]
    public void EachAnswer_ClosesWithItsChoice_AndLaterWithNone()
    {
        foreach (var (press, expected, done) in new (Action<SyncJoinViewModel>, JoinChoice?, bool)[]
        {
            (q => q.MergeCommand.Execute(null), JoinChoice.Merge, true),
            (q => q.ReplaceCommand.Execute(null), JoinChoice.Replace, true),
            (q => q.LaterCommand.Execute(null), null, false),
        })
        {
            var question = new SyncJoinViewModel(null, Format);
            bool? closed = null;
            question.RequestClose += (_, result) => closed = result;
            press(question);
            Assert.Equal(done, closed);
            Assert.Equal(expected, question.Choice);
        }
    }
}
