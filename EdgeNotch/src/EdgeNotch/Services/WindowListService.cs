using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Windows.Threading;
using EdgeNotch.Interop;

namespace EdgeNotch.Services
{
    public sealed record WindowEntry(IntPtr Hwnd, uint Pid, string Title, string? ProcessPath);

    /// <summary>
    /// Tracks the windows that belong in a taskbar.
    ///
    /// Refresh is hook-driven with a short debounce, plus a slow unconditional backstop:
    /// WINEVENT_OUTOFCONTEXT delivery is best-effort and drops events under load, so a
    /// pure hook design desyncs permanently on one missed event, while pure polling is
    /// both laggy and wasteful.
    /// </summary>
    public sealed class WindowListService : IDisposable
    {
        /// <summary>
        /// Held in a field deliberately: SetWinEventHook stores a raw function pointer, and
        /// if this delegate is collected the process dies with an uncatchable access
        /// violation on the next window event.
        /// </summary>
        private readonly NativeMethods.WinEventProc _winEventProc;

        private readonly List<IntPtr> _hooks = new();
        private readonly DispatcherTimer _debounce;
        private readonly DispatcherTimer _backstop;
        private readonly ConcurrentDictionary<uint, string?> _pathByPid = new();
        private readonly uint _ownPid = (uint)Environment.ProcessId;

        private static readonly HashSet<string> ShellClasses = new(StringComparer.OrdinalIgnoreCase)
        {
            "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd",
            "Windows.UI.Core.CoreWindow", "ApplicationManager_DesktopShellWindow",
            "Shell_InputSwitchTopLevelWindow", "MultitaskingViewFrame",
            "Windows.Internal.Shell.TabProxyWindow", "XamlExplorerHostIslandWindow",
            "ForegroundStaging"
        };

        public IReadOnlyList<WindowEntry> Windows { get; private set; } = Array.Empty<WindowEntry>();
        public IntPtr Foreground { get; private set; }

        public event EventHandler? Changed;

        public WindowListService()
        {
            _winEventProc = OnWinEvent;

            _debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
            _debounce.Tick += (_, _) => { _debounce.Stop(); Refresh(); };

            _backstop = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            _backstop.Tick += (_, _) => Refresh();
        }

        /// <summary>Must be called on the UI thread: hook callbacks arrive via its message pump.</summary>
        public void Start()
        {
            Hook(NativeMethods.EVENT_SYSTEM_FOREGROUND, NativeMethods.EVENT_SYSTEM_FOREGROUND);
            Hook(NativeMethods.EVENT_SYSTEM_MINIMIZESTART, NativeMethods.EVENT_SYSTEM_MINIMIZEEND);
            Hook(NativeMethods.EVENT_OBJECT_CREATE, NativeMethods.EVENT_OBJECT_UNCLOAKED);

            _backstop.Start();
            Refresh();
        }

        private void Hook(uint min, uint max)
        {
            var h = NativeMethods.SetWinEventHook(min, max, IntPtr.Zero, _winEventProc, 0, 0,
                NativeMethods.WINEVENT_OUTOFCONTEXT | NativeMethods.WINEVENT_SKIPOWNPROCESS);
            if (h != IntPtr.Zero) _hooks.Add(h);
        }

        private void OnWinEvent(IntPtr hook, uint ev, IntPtr hwnd, int idObject, int idChild,
            uint thread, uint time)
        {
            // Throws away the overwhelming majority of the traffic: we only care about
            // top-level windows, not every child object in the system.
            if (idObject != NativeMethods.OBJID_WINDOW || idChild != NativeMethods.CHILDID_SELF) return;
            if (!_debounce.IsEnabled) _debounce.Start();
        }

        public void Refresh()
        {
            var found = new List<WindowEntry>();
            NativeMethods.EnumWindows((hwnd, _) =>
            {
                if (IsTaskbarWorthy(hwnd, out var entry) && entry != null) found.Add(entry);
                return true;
            }, IntPtr.Zero);

            var fg = NativeMethods.GetForegroundWindow();

            if (fg == Foreground && SameSet(found, Windows)) return;

            Windows = found;
            Foreground = fg;
            Changed?.Invoke(this, EventArgs.Empty);
        }

        private static bool SameSet(List<WindowEntry> a, IReadOnlyList<WindowEntry> b)
        {
            if (a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++)
                if (a[i].Hwnd != b[i].Hwnd || a[i].Title != b[i].Title) return false;
            return true;
        }

        /// <summary>Cheapest checks first; the DWM call is a cross-process hop so it goes last.</summary>
        private bool IsTaskbarWorthy(IntPtr hwnd, out WindowEntry? entry)
        {
            entry = null;

            if (!NativeMethods.IsWindowVisible(hwnd)) return false;
            if (NativeMethods.GetAncestor(hwnd, NativeMethods.GA_ROOTOWNER) != hwnd) return false;

            NativeMethods.GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == 0 || pid == _ownPid) return false; // never list our own Settings window

            int ex = NativeMethods.GetWindowLong(hwnd, NativeMethods.GWL_EXSTYLE);
            if ((ex & NativeMethods.WS_EX_TOOLWINDOW) != 0 && (ex & NativeMethods.WS_EX_APPWINDOW) == 0)
                return false;

            int len = NativeMethods.GetWindowTextLengthW(hwnd);
            if (len <= 0) return false;

            if (!NativeMethods.GetWindowRect(hwnd, out var rc)) return false;
            if (rc.Right - rc.Left <= 1 || rc.Bottom - rc.Top <= 1) return false;

            var cls = GetClass(hwnd);
            if (ShellClasses.Contains(cls)) return false;

            if (NativeMethods.DwmGetWindowAttribute(hwnd, NativeMethods.DWMWA_CLOAKED,
                    out int cloaked, sizeof(int)) == 0 && cloaked != 0)
                return false;

            // A packaged app's frame reports ApplicationFrameHost.exe, so without this every
            // Store app would collapse into one entry sharing one icon.
            uint realPid = cls.Equals("ApplicationFrameWindow", StringComparison.OrdinalIgnoreCase)
                ? CoreWindowPid(hwnd, pid)
                : pid;

            var path = PathForPid(realPid);

            // A packaged app reports the host's path, which resolves to a generic shell icon.
            // Its AppUserModelID can be handed to the shell as an AppsFolder item instead,
            // which yields the real app icon.
            if (path != null && path.EndsWith("ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase))
            {
                var aumid = ShellInterop.AppUserModelId(hwnd);
                path = aumid != null ? @"shell:AppsFolder\" + aumid : null;
            }

            entry = new WindowEntry(hwnd, realPid, GetTitle(hwnd, len), path);
            return true;
        }

        private static uint CoreWindowPid(IntPtr frame, uint fallback)
        {
            uint found = 0;
            NativeMethods.EnumChildWindows(frame, (child, _) =>
            {
                if (GetClass(child).Equals("Windows.UI.Core.CoreWindow", StringComparison.OrdinalIgnoreCase))
                {
                    NativeMethods.GetWindowThreadProcessId(child, out uint cpid);
                    if (cpid != 0) { found = cpid; return false; }
                }
                return true;
            }, IntPtr.Zero);
            return found != 0 ? found : fallback;
        }

        private static string GetClass(IntPtr hwnd)
        {
            var buf = new char[256];
            int n = NativeMethods.GetClassNameW(hwnd, buf, buf.Length);
            return n > 0 ? new string(buf, 0, n) : "";
        }

        private static string GetTitle(IntPtr hwnd, int len)
        {
            var buf = new char[len + 1];
            int n = NativeMethods.GetWindowTextW(hwnd, buf, buf.Length);
            return n > 0 ? new string(buf, 0, n) : "";
        }

        private string? PathForPid(uint pid)
        {
            if (_pathByPid.TryGetValue(pid, out var cached)) return cached;

            string? path = null;
            var h = NativeMethods.OpenProcess(NativeMethods.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (h != IntPtr.Zero)
            {
                try
                {
                    var buf = new char[1024];
                    uint size = (uint)buf.Length;
                    if (NativeMethods.QueryFullProcessImageNameW(h, 0, buf, ref size) && size > 0)
                        path = new string(buf, 0, (int)size);
                }
                finally { NativeMethods.CloseHandle(h); }
            }

            _pathByPid[pid] = path;
            return path;
        }

        public void Dispose()
        {
            _debounce.Stop();
            _backstop.Stop();
            foreach (var h in _hooks)
            {
                try { NativeMethods.UnhookWinEvent(h); } catch { }
            }
            _hooks.Clear();
        }
    }
}
