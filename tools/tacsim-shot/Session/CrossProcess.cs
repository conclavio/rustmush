using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace TacSimShot.Session;

/// <summary>
/// A lock on a path that also holds against other tacsim-shot processes.
/// Take and release it on the same thread.
/// </summary>
public sealed class PathLock : IDisposable
{
    private readonly Mutex _mutex;

    private PathLock(Mutex mutex) => _mutex = mutex;

    public static PathLock Take(string path, TimeSpan timeout)
    {
        var mutex = new Mutex(false, NameFor("lock", path));
        try
        {
            if (mutex.WaitOne(timeout))
                return new PathLock(mutex);
        }
        catch (AbandonedMutexException)
        {
            // The other process ended while it held the lock; the lock is ours now
            return new PathLock(mutex);
        }
        mutex.Dispose();
        throw new IOException($"Another tacsim-shot is still writing in '{path}'.");
    }

    internal static string NameFor(string kind, string path)
    {
        string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)).ToUpperInvariant();
        return $@"Local\tacsim-shot-{kind}-{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(full)))}";
    }

    public void Dispose()
    {
        _mutex.ReleaseMutex();
        _mutex.Dispose();
    }
}

/// <summary>
/// Allows one studio or daemon for each root folder. A second start gets null, and the first
/// one hears of it and can bring its window forward.
/// </summary>
public sealed class RootInstance : IDisposable
{
    private readonly EventWaitHandle _secondStart;
    private RegisteredWaitHandle? _wait;

    private RootInstance(EventWaitHandle secondStart) => _secondStart = secondStart;

    public static RootInstance? TryTake(string rootDirectory)
    {
        EventWaitHandle handle;
        bool first;
        try
        {
            handle = new EventWaitHandle(false, EventResetMode.AutoReset, PathLock.NameFor("root", rootDirectory), out first);
        }
        catch (UnauthorizedAccessException)
        {
            return null; // Taken by a process with other rights
        }
        if (first)
            return new RootInstance(handle);

        AllowSetForegroundWindow(ASFW_ANY);
        handle.Set();
        handle.Dispose();
        return null;
    }

    /// <summary>The action runs on a thread of the pool.</summary>
    public void OnSecondStart(Action action)
    {
        _wait?.Unregister(null);
        _wait = ThreadPool.RegisterWaitForSingleObject(_secondStart, (_, _) => action(), null, Timeout.Infinite, executeOnlyOnce: false);
    }

    public void Dispose()
    {
        _wait?.Unregister(null);
        _secondStart.Dispose();
    }

    private const int ASFW_ANY = -1;

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int processId);
}
