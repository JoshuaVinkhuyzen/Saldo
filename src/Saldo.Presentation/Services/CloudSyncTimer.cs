using CommunityToolkit.Mvvm.Messaging;
using Saldo.Core.Cloud.Sync;
using Saldo.Core.Diagnostics;
using Saldo.Core.Formatting;
using Saldo.Core.Services;
using Saldo.Presentation.Localization;
using Saldo.Presentation.Messages;
using Saldo.Presentation.Startup;

namespace Saldo.Presentation.Services;

/// <summary>
/// When sync runs (0.5.0), in the background, never in the user's way:
/// <list type="bullet">
/// <item>soon after Saldo starts (<see cref="AfterStart"/>);</item>
/// <item>about a minute after a change here (<see cref="AfterChange"/>), once the typing has stopped;</item>
/// <item>every quarter of an hour while Saldo is open, to pick up the other devices' changes;</item>
/// <item>on a phone, when Saldo comes back to the front (Android has no background service for it);</item>
/// <item>and on Sync now, in Settings.</item>
/// </list>
/// A sync that can't reach the cloud waits for the next of these, quietly. What a sync brings in
/// reloads the pages, and a look, language or format chosen on another device is applied here.
/// </summary>
public sealed class CloudSyncTimer(
    SyncService sync,
    ISettingsService settings,
    IFormatSettingsService formats,
    IValueFormatter formatter,
    IThemeService themes,
    ILog log) : IDisposable
{
    public static readonly TimeSpan AfterStart = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan AfterChange = TimeSpan.FromMinutes(1);
    public static readonly TimeSpan AfterResume = TimeSpan.FromSeconds(2);
    public static readonly TimeSpan Every = TimeSpan.FromMinutes(15);

    private readonly CancellationTokenSource _stop = new();
    private readonly SemaphoreSlim _wake = new(0);
    private readonly object _gate = new();
    private SynchronizationContext? _ui;
    private DateTime _dueUtc = DateTime.MaxValue;
    private bool _bringingIn;
    private Task? _running;

    /// <summary>Starts the timer; once. Call on the UI thread, once the first page shows.</summary>
    public void Start()
    {
        if (_running is not null)
        {
            return;
        }

        _ui = SynchronizationContext.Current;
        sync.Applied += OnApplied;
        WeakReferenceMessenger.Default.Register<CloudSyncTimer, DataChangedMessage>(this, (timer, _) => timer.OnLocalChange());
        SyncIn(AfterStart);
        _running = Task.Run(() => RunAsync(_stop.Token));
    }

    /// <summary>Saldo came back to the front (a phone): sync shortly.</summary>
    public void OnResumed() => SyncIn(AfterResume);

    private void OnLocalChange()
    {
        // The pages reloading after a sync are not a change of the user's.
        if (!_bringingIn)
        {
            SyncIn(AfterChange);
        }
    }

    /// <summary>Asks for a sync after <paramref name="delay"/>, or sooner if one is already due sooner.</summary>
    public void SyncIn(TimeSpan delay)
    {
        lock (_gate)
        {
            var due = DateTime.UtcNow + delay;
            if (due < _dueUtc)
            {
                _dueUtc = due;
            }
        }

        _wake.Release();
    }

    private async Task RunAsync(CancellationToken ct)
    {
        var nextRound = DateTime.UtcNow + Every;
        try
        {
            while (!ct.IsCancellationRequested)
            {
                DateTime due;
                lock (_gate)
                {
                    due = _dueUtc < nextRound ? _dueUtc : nextRound;
                }

                var wait = due - DateTime.UtcNow;
                if (wait > TimeSpan.Zero)
                {
                    // Woken early when a sync is asked for; then the times are looked at again.
                    await _wake.WaitAsync(wait < Every ? wait : Every, ct);
                    continue;
                }

                lock (_gate)
                {
                    _dueUtc = DateTime.MaxValue;
                }

                nextRound = DateTime.UtcNow + Every;
                if (sync.IsReady)
                {
                    // Never throws but for cancellation: a failure is logged and kept for Settings.
                    await sync.SyncAsync(ct: ct);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Saldo is closing.
        }
        catch (Exception ex)
        {
            log.Error("The sync timer stopped.", ex);
        }
    }

    /// <summary>What a sync (or putting a conflict back) changed here: the pages reload, and chosen settings apply.</summary>
    private void OnApplied(object? sender, SyncChanges changes) => OnUi(async () =>
    {
        _bringingIn = true;
        try
        {
            if (changes.Settings)
            {
                await ApplySettingsAsync();
            }

            if (changes.Categories)
            {
                WeakReferenceMessenger.Default.Send(new DataChangedMessage(DataKind.Categories));
            }

            if (changes.Entries)
            {
                WeakReferenceMessenger.Default.Send(new DataChangedMessage(DataKind.Entries));
            }

            if (changes.Valuations)
            {
                WeakReferenceMessenger.Default.Send(new DataChangedMessage(DataKind.Valuations));
            }
        }
        catch (Exception ex)
        {
            log.Error("What sync brought in could not be shown.", ex);
        }
        finally
        {
            _bringingIn = false;
        }
    });

    private async Task ApplySettingsAsync()
    {
        var stored = await settings.GetAllAsync(string.Empty);
        var theme = SaldoStartup.ParseTheme(stored.GetValueOrDefault(SettingKeys.Theme));
        if (theme != themes.Current)
        {
            themes.Apply(theme);
        }

        // Month names first, then the text: Loc's change reloads every page.
        if (stored.TryGetValue(SettingKeys.Language, out var tag) && Loc.Find(tag) is { } language && language.Tag != Loc.Current.Tag)
        {
            formatter.SetLanguage(language.Tag);
            Loc.SetLanguage(language.Tag);
        }

        if (await formats.LoadStoredAsync() is { } chosen)
        {
            formatter.Update(chosen);
        }

        WeakReferenceMessenger.Default.Send(new DataChangedMessage(DataKind.Formats));
    }

    private void OnUi(Func<Task> action)
    {
        if (_ui is null)
        {
            _ = action();
        }
        else
        {
            _ui.Post(_ => _ = action(), null);
        }
    }

    public void Dispose()
    {
        sync.Applied -= OnApplied;
        WeakReferenceMessenger.Default.UnregisterAll(this);
        _stop.Cancel();
        _stop.Dispose();
    }
}
