using Saldo.Presentation.Messages;
using Saldo.Core.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;

namespace Saldo.Presentation.ViewModels;

/// <summary>
/// A page of the main window. It loads when it is shown and something has changed since it last
/// loaded — data, formats, language, or the date — and not otherwise: going back to a page whose
/// data is the same shows it as it was. While it is on screen it reloads as changes happen.
/// </summary>
public abstract class PageViewModel : ObservableObject, IRecipient<DataChangedMessage>
{
    private readonly IDateTimeProvider _clock;
    private bool _stale = true;
    private bool _active;
    private DateOnly _loadedOn;
    private bool _reformat;
    private Task _loading = Task.CompletedTask;

    protected PageViewModel(IDateTimeProvider clock)
    {
        _clock = clock;
        WeakReferenceMessenger.Default.Register(this);
    }

    /// <summary>"Today", from the app's clock rather than the system's, so it can be set in a test.</summary>
    protected DateOnly Today => _clock.Today;

    /// <summary>True for a page that must start afresh on every visit (Settings drops an unsaved draft).</summary>
    protected virtual bool AlwaysReload => false;

    /// <summary>Whether a change of this kind shows on this page.</summary>
    protected virtual bool Concerns(DataKind kind) => true;

    /// <summary>Called for every change that concerns the page, before it reloads or is marked out of date: the place to drop what was cached.</summary>
    protected virtual void OnDataChanged(DataKind kind)
    {
    }

    /// <summary>Loads everything the page shows. Called by <see cref="ActivateAsync"/> and on changes; safe to call again while one is running.</summary>
    public abstract Task LoadAsync();

    /// <summary>
    /// Whether the page has anything its guide could point at. A page with nothing on it yet (an
    /// empty ledger) keeps its guide for later: it shows the first time there is something to
    /// explain, not over a blank page. Asked once <see cref="Settled"/> is done.
    /// </summary>
    public virtual bool HasGuideSubject => true;

    /// <summary>
    /// Ctrl+Z: takes back what the page's Undo bar offers, as its Undo button does. False when
    /// nothing is on offer (the bar has gone, or the page has none), and nothing happens then.
    /// </summary>
    public virtual Task<bool> UndoFromShortcutAsync() => Task.FromResult(false);

    /// <summary>Completes when the latest load of the page has finished (or at once, if it has not loaded).</summary>
    public Task Settled => _loading;

    /// <summary>The page has come on screen.</summary>
    public Task ActivateAsync()
    {
        var wasActive = _active;
        _active = true;

        // A day that has turned makes "this month" and "today" mean something else.
        if (_stale || _loadedOn != _clock.Today || (AlwaysReload && !wasActive))
        {
            return ReloadAsync();
        }

        return Task.CompletedTask;
    }

    /// <summary>The page has left the screen.</summary>
    public void Deactivate() => _active = false;

    /// <summary>Marks the page out of date without a message, for a change only it knows about.</summary>
    protected void MarkStale() => _stale = true;

    public void Receive(DataChangedMessage message)
    {
        if (!Concerns(message.Kind))
        {
            return;
        }

        OnDataChanged(message.Kind);
        if (message.Kind == DataKind.Formats)
        {
            _reformat = true;
        }

        if (_active)
        {
            _ = ReloadAsync();
        }
        else
        {
            _stale = true;
        }
    }

    private Task ReloadAsync() => _loading = ReloadCoreAsync();

    private async Task ReloadCoreAsync()
    {
        _stale = false;
        _loadedOn = _clock.Today;
        var reformat = _reformat;
        _reformat = false;
        await LoadAsync();

        // A value the view writes through a converter (an amount, a date) is only written again
        // when it changes. One that stayed the same, as an Income of 0 does when the setup picks
        // euro, would keep the old currency (A-L1, 0.4.0): so after new formats, every binding
        // reads its value afresh.
        if (reformat)
        {
            OnPropertyChanged(string.Empty);
        }
    }
}
