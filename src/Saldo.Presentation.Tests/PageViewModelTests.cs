using CommunityToolkit.Mvvm.Messaging;
using Saldo.Core.Services;
using Saldo.Core.Tests.TestSupport;
using Saldo.Presentation.Messages;
using Saldo.Presentation.ViewModels;

namespace Saldo.Presentation.Tests;

/// <summary>
/// When a page loads: on being shown, if something changed since it last loaded — and not on
/// every visit, which is what made going back to a page slow.
/// </summary>
public sealed class PageViewModelTests : IDisposable
{
    private readonly FakeDateTimeProvider _clock = new(SqliteTestDatabase.DefaultToday);

    public void Dispose() => WeakReferenceMessenger.Default.Reset();

    private static void Announce(DataKind kind) => WeakReferenceMessenger.Default.Send(new DataChangedMessage(kind));

    [Fact]
    public async Task APageLoads_WhenItIsFirstShown()
    {
        var page = new CountingPage(_clock);
        Assert.Equal(0, page.Loads);

        await page.ActivateAsync();

        Assert.Equal(1, page.Loads);
    }

    [Fact]
    public async Task ComingBackToAPage_DoesNotLoadIt_WhenNothingChanged()
    {
        var page = new CountingPage(_clock);
        await page.ActivateAsync();
        page.Deactivate();

        await page.ActivateAsync();

        Assert.Equal(1, page.Loads);
    }

    [Fact]
    public async Task AChangeWhileThePageIsAway_LoadsItWhenItIsNextShown_AndNotBefore()
    {
        var page = new CountingPage(_clock);
        await page.ActivateAsync();
        page.Deactivate();

        Announce(DataKind.Entries);
        Assert.Equal(1, page.Loads);

        await page.ActivateAsync();
        Assert.Equal(2, page.Loads);

        // Once, not on every visit after.
        page.Deactivate();
        await page.ActivateAsync();
        Assert.Equal(2, page.Loads);
    }

    [Fact]
    public async Task AChangeWhileThePageIsOnScreen_ReloadsItAtOnce()
    {
        var page = new CountingPage(_clock);
        await page.ActivateAsync();

        Announce(DataKind.Entries);

        Assert.Equal(2, page.Loads);
    }

    [Fact]
    public async Task AChangeThePageDoesNotShow_IsNoReasonToLoad()
    {
        var page = new PageWithoutValuations(_clock);
        await page.ActivateAsync();

        Announce(DataKind.Valuations);
        page.Deactivate();
        Announce(DataKind.Valuations);
        await page.ActivateAsync();

        Assert.Equal(1, page.Loads);
    }

    [Fact]
    public async Task ADayThatHasTurned_LoadsThePageWhenItIsNextShown()
    {
        var page = new CountingPage(_clock);
        await page.ActivateAsync();
        page.Deactivate();

        // "This month" and "today" mean something else now.
        _clock.Today = _clock.Today.AddDays(1);
        await page.ActivateAsync();

        Assert.Equal(2, page.Loads);
    }
}

/// <summary>A page that only counts how often it was asked to load.</summary>
internal sealed class CountingPage(IDateTimeProvider clock) : PageViewModel(clock)
{
    public int Loads { get; private set; }

    public override Task LoadAsync()
    {
        Loads++;
        return Task.CompletedTask;
    }
}

/// <summary>A page that has nothing to do with valuations, as the Emergency fund has not.</summary>
internal sealed class PageWithoutValuations(IDateTimeProvider clock) : PageViewModel(clock)
{
    public int Loads { get; private set; }

    protected override bool Concerns(DataKind kind) => kind != DataKind.Valuations;

    public override Task LoadAsync()
    {
        Loads++;
        return Task.CompletedTask;
    }
}
