namespace PbiQuality.Files;

/// <summary>Two windows may use the same file of this computer: one waits for the other.</summary>
internal static class FileLock
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    /// <param name="name">Without "\".</param>
    /// <param name="action">A mutex belongs to its thread: nothing is awaited while it is held.</param>
    /// <exception cref="BusyModelFileException">Another window held it for too long.</exception>
    public static T Run<T>(string name, Func<T> action)
    {
        using var mutex = new Mutex(false, "PbiQuality." + name);
        bool owned;
        try { owned = mutex.WaitOne(Timeout); }
        catch (AbandonedMutexException) { owned = true; } // the other window died; the file itself is always whole
        if (!owned) throw new BusyModelFileException();
        try { return action(); }
        finally { mutex.ReleaseMutex(); }
    }
}
