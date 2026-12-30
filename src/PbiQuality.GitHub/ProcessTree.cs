using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace PbiQuality.GitHub;

/// <summary>
/// Ends git and the programs of git that it started. Not everything below it: to sign in, git opens the browser, and when that is the first window of
/// the browser it is a child of git too. Ending it would close the pages of the user.
/// </summary>
internal static class ProcessTree
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(3);

    /// <summary>Waits until they are gone. Does nothing about the ones that ended by themselves.</summary>
    public static void Kill(Process root)
    {
        DateTime started;
        try { started = root.StartTime; }
        catch (Exception ex) when (IsGone(ex)) { return; }

        // The handles stay open until the end: meanwhile Windows does not give the same id to another program.
        var family = new Dictionary<int, Process> { [root.Id] = root };
        try
        {
            End(root);
            while (Children(family, started) is { Count: > 0 } children)
            {
                foreach (var child in children)
                {
                    family.Add(child.Id, child);
                    End(child);
                }
            }
        }
        finally
        {
            foreach (var process in family.Values.Where(p => p != root)) process.Dispose();
        }
    }

    private static List<Process> Children(Dictionary<int, Process> family, DateTime started)
    {
        var children = new List<Process>();
        foreach (var (id, parent, name) in Running())
        {
            if (!family.ContainsKey(parent) || family.ContainsKey(id) || !IsOfGit(name)) continue;
            Process? child = null;
            try
            {
                child = Process.GetProcessById(id);
                // An older one is of another program, long gone, that had the same id.
                if (child.StartTime >= started)
                {
                    children.Add(child);
                    child = null;
                }
            }
            catch (Exception ex) when (IsGone(ex)) { /* ended meanwhile */ }
            finally { child?.Dispose(); }
        }
        return children;
    }

    /// <summary>git-remote-https, git-credential-manager…, and the shell that runs a hook or a helper.</summary>
    private static bool IsOfGit(string name) =>
        name.StartsWith("git", StringComparison.OrdinalIgnoreCase)
        || name.Equals("sh.exe", StringComparison.OrdinalIgnoreCase) || name.Equals("bash.exe", StringComparison.OrdinalIgnoreCase);

    private static void End(Process process)
    {
        try
        {
            process.Kill();
            process.WaitForExit(Patience);
        }
        catch (Exception ex) when (IsGone(ex)) { /* ended meanwhile */ }
    }

    private static bool IsGone(Exception ex) => ex is InvalidOperationException or ArgumentException or Win32Exception;

    private static List<(int Id, int Parent, string Name)> Running()
    {
        var found = new List<(int, int, string)>();
        var snapshot = CreateToolhelp32Snapshot(SnapProcess, 0);
        if (snapshot == InvalidHandle) return found;
        try
        {
            var entry = new ProcessEntry { Size = Marshal.SizeOf<ProcessEntry>() };
            for (var more = Process32First(snapshot, ref entry); more; more = Process32Next(snapshot, ref entry)) found.Add((entry.Id, entry.Parent, entry.Name));
        }
        finally { CloseHandle(snapshot); }
        return found;
    }

    private const uint SnapProcess = 2;
    private static readonly nint InvalidHandle = -1;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ProcessEntry
    {
        public int Size;
        public int Usage;
        public int Id;
        public nint Heap;
        public int Module;
        public int Threads;
        public int Parent;
        public int Priority;
        public int Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Name;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern nint CreateToolhelp32Snapshot(uint flags, uint process);

    [DllImport("kernel32.dll", EntryPoint = "Process32FirstW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Process32First(nint snapshot, ref ProcessEntry entry);

    [DllImport("kernel32.dll", EntryPoint = "Process32NextW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Process32Next(nint snapshot, ref ProcessEntry entry);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(nint handle);
}
