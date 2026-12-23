using System.Security.Cryptography;
using System.Text;
using Saldo.Core.Data;

namespace Saldo.Presentation.Startup;

/// <summary>
/// One Saldo per data folder: two copies on one database each keep their own idea of what is in
/// it. A named mutex on the folder's path; on a phone the system runs one copy anyway.
/// </summary>
public sealed class InstanceLock : IDisposable
{
    private Mutex? _mutex;

    private InstanceLock(Mutex mutex) => _mutex = mutex;

    /// <summary>The lock on this folder, or null when another copy of Saldo holds it.</summary>
    public static InstanceLock? TryTake(AppPathsOptions paths)
    {
        var folder = Path.GetFullPath(paths.DataDirectory).TrimEnd(Path.DirectorySeparatorChar).ToUpperInvariant();
        var name = "Local\\Saldo-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(folder)))[..24];

        var mutex = new Mutex(initiallyOwned: false, name);
        try
        {
            // A moment's patience covers a restart, where the old copy is still on its way out.
            if (mutex.WaitOne(TimeSpan.FromSeconds(4)))
            {
                return new InstanceLock(mutex);
            }
        }
        catch (AbandonedMutexException)
        {
            // The previous copy ended without letting go (a crash): the lock is ours now.
            return new InstanceLock(mutex);
        }

        mutex.Dispose();
        return null;
    }

    /// <summary>Lets go, so a restarted copy is not turned away as a second instance. Safe to call twice.</summary>
    public void Dispose()
    {
        if (_mutex is null)
        {
            return;
        }

        try
        {
            _mutex.ReleaseMutex();
        }
        catch (ApplicationException)
        {
            // Not held by this thread: nothing to release.
        }

        _mutex.Dispose();
        _mutex = null;
    }
}
