using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace PbiQuality.App.Views;

/// <summary>
/// Brings the window to the front, for who is looking at another program. Windows often refuses it while another one is in use: then the button in the
/// taskbar flashes until the window is opened.
/// </summary>
internal static class WindowAttention
{
    private const uint FlashTray = 0x2, FlashUntilForeground = 0xC;

    public static void Call(Window? window)
    {
        if (window is not { IsLoaded: true } || new WindowInteropHelper(window).Handle is var handle && handle == IntPtr.Zero) return;
        if (window.WindowState == WindowState.Minimized) SystemCommands.RestoreWindow(window); // as it was: also maximized
        // A question may be open over the window: the keyboard belongs to it.
        var target = GetLastActivePopup(handle);
        if (target == handle) window.Activate();
        else SetForegroundWindow(target);
        if (GetForegroundWindow() == target) return;
        var flash = new FlashInfo { Size = (uint)Marshal.SizeOf<FlashInfo>(), Window = handle, Flags = FlashTray | FlashUntilForeground };
        FlashWindowEx(ref flash);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FlashInfo
    {
        public uint Size;
        public IntPtr Window;
        public uint Flags;
        public uint Count;
        public uint Timeout;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern IntPtr GetLastActivePopup(IntPtr window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool FlashWindowEx(ref FlashInfo info);
}
