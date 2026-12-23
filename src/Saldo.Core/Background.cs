using System.Runtime.CompilerServices;

namespace Saldo.Core;

/// <summary>
/// Moves the rest of an async method off the caller's thread.
/// </summary>
/// <remarks>
/// Microsoft.Data.Sqlite has no real asynchronous I/O: its "async" calls finish before they
/// return. Awaited on a UI thread they therefore freeze the window for as long as the database
/// takes — a stutter on a PC, an "app not responding" dialog on a phone. Every public service
/// method starts with <c>await Background.Hop();</c>, so the work runs on the thread pool and the
/// caller's own <c>await</c> brings the result back to its thread. When there is no
/// synchronization context (a pool thread, a console tool) it does nothing.
/// </remarks>
public static class Background
{
    public static HopAwaitable Hop() => default;

    public readonly struct HopAwaitable : ICriticalNotifyCompletion
    {
        public HopAwaitable GetAwaiter() => this;

        /// <summary>Already off a UI thread: carry on where we are.</summary>
        public bool IsCompleted => SynchronizationContext.Current is null;

        public void OnCompleted(Action continuation) =>
            ThreadPool.QueueUserWorkItem(static state => ((Action)state!)(), continuation);

        public void UnsafeOnCompleted(Action continuation) =>
            ThreadPool.UnsafeQueueUserWorkItem(static state => ((Action)state!)(), continuation);

        public void GetResult()
        {
        }
    }
}
