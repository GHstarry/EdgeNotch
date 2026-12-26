using System;
using System.Runtime.InteropServices;

namespace EdgeNotch.Interop
{
    /// <summary>
    /// P/Invoke surface for taskbar compositing and for making the notch window
    /// a non-activating tool window. All of this is documented Win32; nothing here
    /// touches another process's memory or patches anything.
    /// </summary>
    internal static class NativeMethods
    {
        // ---- Window composition (taskbar transparency / blur / acrylic) ----

        internal enum AccentState
        {
            ACCENT_DISABLED = 0,
            ACCENT_ENABLE_GRADIENT = 1,
            ACCENT_ENABLE_TRANSPARENTGRADIENT = 2,
            ACCENT_ENABLE_BLURBEHIND = 3,
            ACCENT_ENABLE_ACRYLICBLURBEHIND = 4,
            ACCENT_INVALID_STATE = 5
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct AccentPolicy
        {
            public AccentState AccentState;
            public uint AccentFlags;
            public uint GradientColor; // 0xAABBGGRR
            public uint AnimationId;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct WindowCompositionAttributeData
        {
            public int Attribute; // WCA_ACCENT_POLICY = 19
            public IntPtr Data;
            public int SizeOfData;
        }

        internal const int WCA_ACCENT_POLICY = 19;

        [DllImport("user32.dll", SetLastError = true)]
        internal static extern int SetWindowCompositionAttribute(IntPtr hwnd, ref WindowCompositionAttributeData data);

        // ---- Finding the taskbar windows ----

        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        internal static extern IntPtr FindWindow(string? lpClassName, string? lpWindowName);

        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        internal static extern IntPtr FindWindowEx(IntPtr parent, IntPtr childAfter, string? className, string? windowName);

        // ---- Extended window styles for the notch overlay ----

        internal const int GWL_EXSTYLE = -20;
        internal const int WS_EX_TOOLWINDOW = 0x00000080; // keep out of Alt-Tab
        internal const int WS_EX_NOACTIVATE = 0x08000000; // never steal focus

        [DllImport("user32.dll", SetLastError = true)]
        internal static extern int GetWindowLong(IntPtr hwnd, int index);

        [DllImport("user32.dll", SetLastError = true)]
        internal static extern int SetWindowLong(IntPtr hwnd, int index, int newStyle);

        // ---- Positioning / topmost ----

        internal static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);

        internal const uint SWP_NOSIZE = 0x0001;
        internal const uint SWP_NOMOVE = 0x0002;
        internal const uint SWP_NOACTIVATE = 0x0010;
        internal const uint SWP_SHOWWINDOW = 0x0040;

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool SetWindowPos(IntPtr hwnd, IntPtr hwndInsertAfter,
            int x, int y, int cx, int cy, uint flags);

        // ---- Window enumeration & activation (dock task list) ----

        internal delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool EnumWindows(EnumWindowsProc cb, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool EnumChildWindows(IntPtr parent, EnumWindowsProc cb, IntPtr lParam);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool IsWindowVisible(IntPtr hwnd);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool IsIconic(IntPtr hwnd);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        internal static extern int GetWindowTextW(IntPtr hwnd, [Out] char[] buf, int max);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        internal static extern int GetWindowTextLengthW(IntPtr hwnd);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        internal static extern int GetClassNameW(IntPtr hwnd, [Out] char[] buf, int max);

        internal const uint GA_ROOTOWNER = 3;

        [DllImport("user32.dll", SetLastError = true)]
        internal static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);

        [DllImport("user32.dll", SetLastError = true)]
        internal static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);

        [DllImport("user32.dll")]
        internal static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool GetWindowRect(IntPtr hwnd, out RECT rc);

        internal const int WS_EX_APPWINDOW = 0x00040000;

        // DWM cloaking: the filter that removes suspended UWP "ghost" windows.
        internal const int DWMWA_CLOAKED = 14;

        [DllImport("dwmapi.dll", PreserveSig = true)]
        internal static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out int value, int size);

        internal const int SW_RESTORE = 9;
        internal const int SW_MINIMIZE = 6;

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool ShowWindow(IntPtr hwnd, int cmd);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool SetForegroundWindow(IntPtr hwnd);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool BringWindowToTop(IntPtr hwnd);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);

        [DllImport("kernel32.dll")]
        internal static extern uint GetCurrentThreadId();

        /// <summary>
        /// Undocumented, but exported from user32 since XP and what Alt-Tab itself uses.
        /// Only called as a last resort when SetForegroundWindow has already failed.
        /// </summary>
        [DllImport("user32.dll", SetLastError = true)]
        internal static extern void SwitchToThisWindow(IntPtr hwnd, bool altTab);

        internal const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

        [DllImport("kernel32.dll", SetLastError = true)]
        internal static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool CloseHandle(IntPtr handle);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool QueryFullProcessImageNameW(IntPtr proc, uint flags, [Out] char[] buf, ref uint size);

        // ---- Window-provided icons (packaged apps whose exe path is useless) ----

        internal const uint WM_GETICON = 0x007F;
        internal const int ICON_SMALL = 0;
        internal const int ICON_BIG = 1;
        internal const int ICON_SMALL2 = 2;

        internal const int GCLP_HICON = -14;
        internal const int GCLP_HICONSM = -34;

        /// <summary>x64 only; callers fall back to WM_GETICON elsewhere.</summary>
        [DllImport("user32.dll", EntryPoint = "GetClassLongPtrW", SetLastError = true)]
        internal static extern IntPtr GetClassLongPtr(IntPtr hwnd, int index);

        // ---- WinEvent hooks (live task list) ----

        internal const uint EVENT_SYSTEM_FOREGROUND = 0x0003;
        internal const uint EVENT_SYSTEM_MINIMIZESTART = 0x0016;
        internal const uint EVENT_SYSTEM_MINIMIZEEND = 0x0017;
        internal const uint EVENT_OBJECT_CREATE = 0x8000;
        internal const uint EVENT_OBJECT_UNCLOAKED = 0x8018;

        internal const uint WINEVENT_OUTOFCONTEXT = 0x0000;
        internal const uint WINEVENT_SKIPOWNPROCESS = 0x0002;
        internal const int OBJID_WINDOW = 0;
        internal const int CHILDID_SELF = 0;

        internal delegate void WinEventProc(IntPtr hook, uint ev, IntPtr hwnd,
            int idObject, int idChild, uint thread, uint time);

        [DllImport("user32.dll", SetLastError = true)]
        internal static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr hmod,
            WinEventProc cb, uint pid, uint thread, uint flags);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool UnhookWinEvent(IntPtr hook);

        // ---- Appbar state (auto-hiding the real taskbar while the dock is up) ----

        [StructLayout(LayoutKind.Sequential)]
        internal struct RECT { public int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        internal struct APPBARDATA
        {
            public uint cbSize;
            public IntPtr hWnd;
            public uint uCallbackMessage;
            public uint uEdge;
            public RECT rc;
            public IntPtr lParam; // ABS_* for ABM_SETSTATE; LPARAM-sized, not int
        }

        internal const uint ABM_GETSTATE = 0x00000004;
        internal const uint ABM_SETSTATE = 0x0000000A;
        internal const int ABS_AUTOHIDE = 0x01;
        internal const int ABS_ALWAYSONTOP = 0x02;

        [DllImport("shell32.dll", SetLastError = true)]
        internal static extern IntPtr SHAppBarMessage(uint msg, ref APPBARDATA data);

        // ---- Synthetic keystrokes (dock shell buttons) ----

        internal const uint INPUT_KEYBOARD = 1;
        internal const uint KEYEVENTF_KEYUP = 0x0002;

        internal const ushort VK_LWIN = 0x5B;
        internal const ushort VK_CONTROL = 0x11;
        internal const ushort VK_ESCAPE = 0x1B;
        internal const ushort VK_TAB = 0x09;
        internal const ushort VK_SPACE = 0x20;
        internal const ushort VK_RETURN = 0x0D;
        internal const ushort VK_B = 0x42;

        // ---- Input language (the ENG/JPN indicator) ----

        /// <summary>HKL for a thread; the low word is the LANGID.</summary>
        [DllImport("user32.dll")]
        internal static extern IntPtr GetKeyboardLayout(uint threadId);

        [DllImport("user32.dll")]
        internal static extern uint GetKeyboardLayoutList(int count, [Out] IntPtr[] list);

        // ---- IME conversion mode (the あ / 中 / 英 indicator next to the language code) ----

        internal const uint WM_IME_CONTROL = 0x0283;
        internal const int IMC_GETCONVERSIONMODE = 0x0001;
        internal const int IMC_SETCONVERSIONMODE = 0x0002;
        internal const int IMC_GETOPENSTATUS = 0x0005;
        internal const int IMC_SETOPENSTATUS = 0x0006;

        internal const int IME_CMODE_ALPHANUMERIC = 0x0000;
        internal const int IME_CMODE_NATIVE = 0x0001;
        internal const int IME_CMODE_KATAKANA = 0x0002;
        internal const int IME_CMODE_FULLSHAPE = 0x0008;

        internal const uint SMTO_ABORTIFHUNG = 0x0002;

        [DllImport("imm32.dll")]
        internal static extern IntPtr ImmGetDefaultIMEWnd(IntPtr hwnd);

        /// <summary>Timeout form so a hung app can't wedge the dock's poll.</summary>
        [DllImport("user32.dll", SetLastError = true)]
        internal static extern IntPtr SendMessageTimeout(IntPtr hwnd, uint msg, IntPtr wParam,
            IntPtr lParam, uint flags, uint timeoutMs, out IntPtr result);

        [StructLayout(LayoutKind.Sequential)]
        internal struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }

        [StructLayout(LayoutKind.Sequential)]
        internal struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr dwExtraInfo; }

        [StructLayout(LayoutKind.Sequential)]
        internal struct HARDWAREINPUT { public uint uMsg; public ushort wParamL, wParamH; }

        /// <summary>MOUSEINPUT must stay in the union: it is the largest member, and without it
        /// INPUT is undersized and SendInput silently returns 0.</summary>
        [StructLayout(LayoutKind.Explicit)]
        internal struct INPUTUNION
        {
            [FieldOffset(0)] public MOUSEINPUT mi;
            [FieldOffset(0)] public KEYBDINPUT ki;
            [FieldOffset(0)] public HARDWAREINPUT hi;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct INPUT { public uint type; public INPUTUNION u; }

        [DllImport("user32.dll", SetLastError = true)]
        internal static extern uint SendInput(uint count, INPUT[] inputs, int cbSize);

        [DllImport("user32.dll")]
        internal static extern short GetAsyncKeyState(int vKey);

        // ---- System monitor widget ----

        /// <summary>Kernel time includes idle time, which is what makes the CPU maths work.</summary>
        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool GetSystemTimes(out long idle, out long kernel, out long user);

        [StructLayout(LayoutKind.Sequential)]
        internal struct MEMORYSTATUSEX
        {
            public uint dwLength;
            public uint dwMemoryLoad;
            public ulong ullTotalPhys, ullAvailPhys;
            public ulong ullTotalPageFile, ullAvailPageFile;
            public ulong ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX buffer);

        // ---- Per-monitor DPI (dock positioning) ----

        internal enum MONITOR_DPI_TYPE { MDT_EFFECTIVE_DPI = 0, MDT_ANGULAR_DPI = 1, MDT_RAW_DPI = 2 }

        internal const uint MONITOR_DEFAULTTONEAREST = 2;

        [StructLayout(LayoutKind.Sequential)]
        internal struct POINT { public int X, Y; }

        [DllImport("user32.dll")]
        internal static extern IntPtr MonitorFromPoint(POINT pt, uint flags);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool GetCursorPos(out POINT pt);

        [DllImport("shcore.dll")]
        internal static extern int GetDpiForMonitor(IntPtr hmon, MONITOR_DPI_TYPE type, out uint dpiX, out uint dpiY);
    }
}
