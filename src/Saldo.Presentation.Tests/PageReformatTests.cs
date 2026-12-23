using CommunityToolkit.Mvvm.Messaging;
using Saldo.Core.Tests.TestSupport;
using Saldo.Presentation.Messages;

namespace Saldo.Presentation.Tests;

/// <summary>
/// After new formats every binding reads its value afresh (A-L1, 0.4.0): an Income of 0 kept
/// "$0.00" after the setup picked euro, since its value never changed and so was never written again.
/// </summary>
public sealed class PageReformatTests : IDisposable
{
    private readonly FakeDateTimeProvider _clock = new(SqliteTestDatabase.DefaultToday);

    public void Dispose() => WeakReferenceMessenger.Default.Reset();

    private static List<string?> Changes(CountingPage page)
    {
        var names = new List<string?>();
        page.PropertyChanged += (_, e) => names.Add(e.PropertyName);
        return names;
    }

    [Fact]
    public async Task NewFormats_OnScreen_ReloadAndThenRefreshEveryBinding()
    {
        var page = new CountingPage(_clock);
        await page.ActivateAsync();
        var changes = Changes(page);

        WeakReferenceMessenger.Default.Send(new DataChangedMessage(DataKind.Formats));
        await Task.Yield();

        Assert.Equal(2, page.Loads);
        Assert.Equal([string.Empty], changes);
    }

    [Fact]
    public async Task NewFormats_OffScreen_RefreshEveryBindingWhenThePageIsNextShown()
    {
        var page = new CountingPage(_clock);
        await page.ActivateAsync();
        page.Deactivate();
        var changes = Changes(page);

        WeakReferenceMessenger.Default.Send(new DataChangedMessage(DataKind.Formats));
        Assert.Empty(changes);
        await page.ActivateAsync();

        Assert.Equal([string.Empty], changes);
    }

    [Fact]
    public async Task OtherChanges_LeaveTheBindingsToTheirOwnChanges()
    {
        var page = new CountingPage(_clock);
        await page.ActivateAsync();
        var changes = Changes(page);

        WeakReferenceMessenger.Default.Send(new DataChangedMessage(DataKind.Entries));
        await page.ActivateAsync();

        Assert.Equal(2, page.Loads);
        Assert.Empty(changes);

        // Once refreshed, the next ordinary reload does not refresh again.
        WeakReferenceMessenger.Default.Send(new DataChangedMessage(DataKind.Formats));
        WeakReferenceMessenger.Default.Send(new DataChangedMessage(DataKind.Entries));
        Assert.Equal([string.Empty], changes);
    }
}
