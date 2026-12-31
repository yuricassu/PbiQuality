using System.ComponentModel;
using System.Runtime.InteropServices;

namespace PbiQuality.Tests;

/// <summary>How much this thread worked, for a test that looks for something slow: the clock on the wall also counts what the others were doing.</summary>
internal static class ThreadTime
{
    /// <param name="work">All of it in this thread: what it leaves to another one is not counted.</param>
    public static TimeSpan Of(Action work)
    {
        var before = Now();
        work();
        return Now() - before;
    }

    private static TimeSpan Now() => GetThreadTimes(GetCurrentThread(), out _, out _, out var kernel, out var user) ? TimeSpan.FromTicks(kernel + user) : throw new Win32Exception();

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentThread();

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetThreadTimes(IntPtr thread, out long creation, out long exit, out long kernel, out long user);
}
