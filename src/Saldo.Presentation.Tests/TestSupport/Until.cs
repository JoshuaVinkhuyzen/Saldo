using System.ComponentModel;

namespace Saldo.Presentation.Tests.TestSupport;

/// <summary>
/// Waits for something a view model does a moment later: a figure recalculated once a slider has
/// been still for 120 ms, a chart redrawn after the last keystroke. It listens for the view
/// model's own change notifications rather than sleeping for a guessed time.
/// </summary>
public static class Until
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    public static async Task TrueAsync(INotifyPropertyChanged viewModel, Func<bool> condition, string what)
    {
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Check(object? sender, PropertyChangedEventArgs e)
        {
            if (condition())
            {
                reached.TrySetResult();
            }
        }

        viewModel.PropertyChanged += Check;
        try
        {
            Check(null, new PropertyChangedEventArgs(null));
            await Task.WhenAny(reached.Task, Task.Delay(Patience));
        }
        finally
        {
            viewModel.PropertyChanged -= Check;
        }

        Assert.True(condition(), $"Waited {Patience.TotalSeconds:0} seconds, and still not: {what}");
    }

    /// <summary>
    /// Waits until the view model has said nothing for <paramref name="quiet"/>: whatever it was
    /// busy setting, one property after another, on a thread of its own, is finished. For when the
    /// state to wait for is the same as the state before (a line that is cleared and set again),
    /// so no condition can tell "not started" from "done".
    /// </summary>
    public static async Task QuietAsync(INotifyPropertyChanged viewModel, TimeSpan quiet)
    {
        var last = Environment.TickCount64;
        void Note(object? sender, PropertyChangedEventArgs e) => Interlocked.Exchange(ref last, Environment.TickCount64);

        viewModel.PropertyChanged += Note;
        try
        {
            var giveUp = Environment.TickCount64 + (long)Patience.TotalMilliseconds;
            while (Environment.TickCount64 - Interlocked.Read(ref last) < quiet.TotalMilliseconds)
            {
                Assert.True(Environment.TickCount64 < giveUp, "The view model never went quiet.");
                await Task.Delay(10);
            }
        }
        finally
        {
            viewModel.PropertyChanged -= Note;
        }
    }
}
