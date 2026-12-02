using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace NFADesk.Core;

public sealed partial class Platform
{
    public static IntPtr FindBrowserWindow()
    {
        if (!OperatingSystem.IsWindows()) return IntPtr.Zero;
        foreach (var name in new[] { "chromium", "chrome" })
        {
            var processes = Process.GetProcessesByName(name);
            try
            {
                foreach (var process in processes)
                {
                    try
                    {
                        var handle = process.MainWindowHandle;
                        if (handle != IntPtr.Zero) return handle;
                    }
                    catch (InvalidOperationException) { }
                    catch (Win32Exception) { }
                }
            }
            finally
            {
                foreach (var process in processes) process.Dispose();
            }
        }
        return IntPtr.Zero;
    }

    public static void BringBrowserForward()
    {
        var handle = FindBrowserWindow();
        if (handle == IntPtr.Zero) return;
        const int restore = 9;
        if (IsIconic(handle)) ShowWindowAsync(handle, restore);
        SetForegroundWindow(handle);
    }

    public static void RequestRunAttention(IntPtr window)
    {
        if (!OperatingSystem.IsWindows() || window == IntPtr.Zero) return;
        MessageBeep(0);
        if (GetForegroundWindow() != window) FlashWindow(window, true);
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(IntPtr window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindowAsync(IntPtr window, int command);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr window);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool MessageBeep(uint type);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool FlashWindow(IntPtr window, [MarshalAs(UnmanagedType.Bool)] bool invert);
}
