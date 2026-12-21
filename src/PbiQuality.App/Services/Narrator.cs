using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace PbiQuality.App.Services;

/// <summary>The screen reader of Windows. Behind an interface so the view model stays testable.</summary>
public interface INarrator
{
    bool IsRunning { get; }

    /// <summary>Asks Windows to start it. False when Windows refused.</summary>
    bool Start();

    /// <summary>Asks Windows to close it. False when Windows refused.</summary>
    bool Stop();
}

/// <summary>
/// Narrator has no public API to close it, and Windows protects its process. Its own shortcut (Ctrl+Win+Enter)
/// is what closes it cleanly, so Stop presses those keys.
/// </summary>
public sealed class Narrator : INarrator
{
    public bool IsRunning
    {
        get
        {
            using var own = Process.GetCurrentProcess();
            var found = false;
            foreach (var process in Process.GetProcessesByName("Narrator"))
                using (process)
                    found |= process.SessionId == own.SessionId;
            return found;
        }
    }

    public bool Start()
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "Narrator.exe")) { UseShellExecute = true });
            return true;
        }
        catch (Exception ex) when (ex is Win32Exception or FileNotFoundException)
        {
            return false;
        }
    }

    public bool Stop()
    {
        const ushort control = 0x11, windows = 0x5B, enter = 0x0D;
        Input[] release = [Key(enter, up: true), Key(windows, up: true), Key(control, up: true)];
        // Enter goes up first: the button may have been pressed with it, and a key still down would count as a repeat.
        if (Send([Key(enter, up: true), Key(control), Key(windows), Key(enter), .. release])) return true;

        Send(release); // never leave Ctrl or Win stuck
        return false;
    }

    private static bool Send(Input[] keys) => SendInput((uint)keys.Length, keys, Marshal.SizeOf<Input>()) == keys.Length;

    private static Input Key(ushort key, bool up = false)
    {
        const uint keyboard = 1, extended = 1, keyUp = 2;
        return new Input { Type = keyboard, Key = key, Flags = (key == 0x5B ? extended : 0) | (up ? keyUp : 0) };
    }

    /// <summary>INPUT of user32 with its keyboard part, in the 64-bit layout (the app is x64 only).</summary>
    [StructLayout(LayoutKind.Explicit, Size = 40)]
    private struct Input
    {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(8)] public ushort Key;
        [FieldOffset(12)] public uint Flags;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint count, Input[] inputs, int size);
}
