using System.Runtime.InteropServices;

namespace IosDevSetup.Services;

/// <summary>Win32 bits the window needs: saved placement, taskbar progress and flashing, and whether
/// the user is looking at the window.</summary>
public static unsafe partial class WindowChrome
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Point { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowPlacement
    {
        public int Length, Flags, ShowCmd;
        public Point MinPosition, MaxPosition;
        public Rect NormalPosition;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FlashInfo
    {
        public uint Size;
        public nint Hwnd;
        public uint Flags, Count, Timeout;
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetWindowPlacement(nint hwnd, WindowPlacement* placement);

    [LibraryImport("user32.dll")]
    private static partial nint GetForegroundWindow();

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetForegroundWindow(nint hwnd);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool FlashWindowEx(FlashInfo* info);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ShowWindow(nint hwnd, int cmd);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsIconic(nint hwnd);

    [LibraryImport("user32.dll")]
    public static partial uint GetDpiForWindow(nint hwnd);

    /// <summary>The window's normal (not maximized) bounds in screen pixels, and whether it is maximized.</summary>
    public static (int X, int Y, int Width, int Height, bool Maximized)? GetPlacement(nint hwnd)
    {
        var placement = new WindowPlacement { Length = sizeof(WindowPlacement) };
        if (!GetWindowPlacement(hwnd, &placement)) return null;
        var r = placement.NormalPosition;
        return (r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top, placement.ShowCmd == 3 /* SW_SHOWMAXIMIZED */);
    }

    /// <summary>The user is looking at another window (or this one is minimized).</summary>
    public static bool IsInBackground(nint hwnd) => hwnd != 0 && (GetForegroundWindow() != hwnd || IsIconic(hwnd));

    /// <summary>Brings the window to the front (from a notification click).</summary>
    public static void BringToFront(nint hwnd)
    {
        if (IsIconic(hwnd)) ShowWindow(hwnd, 9 /* SW_RESTORE */);
        SetForegroundWindow(hwnd);
    }

    /// <summary>Flashes the taskbar button until the window comes to the front.</summary>
    public static void Flash(nint hwnd)
    {
        var info = new FlashInfo
        {
            Size = (uint)sizeof(FlashInfo),
            Hwnd = hwnd,
            Flags = 0x2 /* FLASHW_TRAY */ | 0xC /* FLASHW_TIMERNOFG */,
            Count = 3,
        };
        FlashWindowEx(&info);
    }

    // ------------------------------------------------------------------ taskbar progress (ITaskbarList3)
    public enum Progress { None = 0, Indeterminate = 1, Normal = 2, Error = 4, Paused = 8 }

    private static nint _taskbar;

    [LibraryImport("ole32.dll")]
    private static partial int CoCreateInstance(Guid* clsid, nint outer, uint context, Guid* iid, nint* result);

    private static nint Taskbar()
    {
        if (_taskbar != 0) return _taskbar;
        var clsid = new Guid("56FDF344-FD6D-11d0-958A-006097C9A090");  // TaskbarList
        var iid = new Guid("EA1AFB91-9E28-4B86-90E9-9E9F8A5EEFAF");    // ITaskbarList3
        nint instance;
        if (CoCreateInstance(&clsid, 0, 1 /* CLSCTX_INPROC_SERVER */, &iid, &instance) != 0 || instance == 0) return 0;
        var vtable = *(nint**)instance;
        ((delegate* unmanaged[Stdcall]<nint, int>)vtable[3])(instance);  // HrInit
        _taskbar = instance;
        return _taskbar;
    }

    /// <summary>Shows progress on the taskbar button. Call on the UI thread.</summary>
    public static void SetProgress(nint hwnd, Progress state, double value = 0)
    {
        try
        {
            var taskbar = Taskbar();
            if (taskbar == 0 || hwnd == 0) return;
            var vtable = *(nint**)taskbar;
            // IUnknown (3), HrInit, AddTab, DeleteTab, ActivateTab, SetActiveAlt, MarkFullscreenWindow,
            // then SetProgressValue (9) and SetProgressState (10).
            ((delegate* unmanaged[Stdcall]<nint, nint, int, int>)vtable[10])(taskbar, hwnd, (int)state);
            if (state is Progress.Normal or Progress.Error or Progress.Paused)
                ((delegate* unmanaged[Stdcall]<nint, nint, ulong, ulong, int>)vtable[9])(
                    taskbar, hwnd, (ulong)(Math.Clamp(value, 0, 1) * 1000), 1000);
        }
        catch { }
    }
}
