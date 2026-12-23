namespace Saldo.Presentation.Services;

/// <summary>
/// Runs an action once things have been quiet for a moment: a slider that fires a value per pixel
/// recalculates when the drag pauses, an Undo offer goes away six seconds after the last delete.
/// Each <see cref="Run"/> replaces the one before it. The action runs where <see cref="Run"/> was
/// called from (the UI thread), with nothing but tasks underneath — no UI-framework timer, so a
/// view model that uses it is not tied to one.
/// </summary>
public sealed class Debouncer(TimeSpan delay)
{
    private CancellationTokenSource? _pending;

    public async void Run(Func<Task> action)
    {
        _pending?.Cancel();
        var mine = _pending = new CancellationTokenSource();

        try
        {
            await Task.Delay(delay, mine.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (mine.IsCancellationRequested)
        {
            return;
        }

        try
        {
            await action();
        }
        catch (Exception ex)
        {
            // An async void must not let anything out: it would take the app down.
            Errors.Note("A delayed action failed.", ex);
        }
    }

    public void Run(Action action) => Run(() =>
    {
        action();
        return Task.CompletedTask;
    });

    /// <summary>Drops whatever is waiting.</summary>
    public void Cancel() => _pending?.Cancel();
}
