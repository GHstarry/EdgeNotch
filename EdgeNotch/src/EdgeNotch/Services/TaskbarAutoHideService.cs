using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using EdgeNotch.Interop;

namespace EdgeNotch.Services
{
    /// <summary>
    /// Auto-hides the real Explorer taskbar while the dock is up, using the documented
    /// appbar state API. The taskbar stays reachable by pushing the mouse at the screen
    /// edge, so nothing the dock doesn't reimplement becomes unreachable.
    ///
    /// The prior state is written to a sentinel file *before* the change, so an abnormal
    /// exit can be recovered from on the next launch.
    /// </summary>
    public sealed class TaskbarAutoHideService
    {
        private sealed class Sentinel
        {
            public int PriorState { get; set; }
            public string? SetAtUtc { get; set; }
            public int Pid { get; set; }
        }

        private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

        private readonly string _sentinelPath;
        private int _priorState;
        private bool _engaged;

        public TaskbarAutoHideService()
        {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "EdgeNotch");
            Directory.CreateDirectory(dir);
            _sentinelPath = Path.Combine(dir, "taskbar-state.json");
        }

        public bool Engaged => _engaged;

        public void Enable(IntPtr dockHwnd)
        {
            if (_engaged || dockHwnd == IntPtr.Zero) return;
            try
            {
                _priorState = GetState();

                // Write the record first: if we're killed between this and the state change,
                // the sentinel points at a state that's still correct, so recovery is a no-op.
                // The reverse order could strand the taskbar hidden with nothing to restore from.
                File.WriteAllText(_sentinelPath, JsonSerializer.Serialize(new Sentinel
                {
                    PriorState = _priorState,
                    SetAtUtc = DateTime.UtcNow.ToString("o"),
                    Pid = Environment.ProcessId
                }, JsonOpts));

                // Keep always-on-top if it was set; we only add auto-hide.
                SetState(dockHwnd, NativeMethods.ABS_AUTOHIDE | (_priorState & NativeMethods.ABS_ALWAYSONTOP));
                _engaged = true;
            }
            catch { /* best effort */ }
        }

        public void Restore(IntPtr dockHwnd)
        {
            if (!_engaged) return;
            try
            {
                // Write back exactly what was there. 0 is a legitimate state on Windows 11
                // (neither auto-hide nor the legacy always-on-top flag), so it must not be
                // treated as "unknown" and silently replaced.
                SetState(dockHwnd, _priorState);
                _engaged = false;
                TryDeleteSentinel();
            }
            catch { }
        }

        /// <summary>
        /// Called at startup before the dock exists: if a previous run died without restoring,
        /// put the taskbar back the way the user had it.
        /// </summary>
        public void RecoverIfStranded()
        {
            try
            {
                if (!File.Exists(_sentinelPath)) return;

                // Fall back to 0 (visible, not auto-hidden) when the record can't be read --
                // the point of recovery is to get the taskbar back, not to guess at flags.
                int prior = 0;
                try
                {
                    var s = JsonSerializer.Deserialize<Sentinel>(File.ReadAllText(_sentinelPath));
                    if (s != null) prior = s.PriorState;
                }
                catch { }

                SetState(IntPtr.Zero, prior);
                TryDeleteSentinel();
            }
            catch { }
        }

        /// <summary>
        /// Escape hatch for the Settings window: unconditionally un-hides the taskbar,
        /// whatever this process thinks the current state is.
        /// </summary>
        public static void ForceShowTaskbar() => SetState(IntPtr.Zero, 0);

        private static int GetState()
        {
            var data = new NativeMethods.APPBARDATA { cbSize = (uint)Marshal.SizeOf<NativeMethods.APPBARDATA>() };
            return (int)NativeMethods.SHAppBarMessage(NativeMethods.ABM_GETSTATE, ref data);
        }

        private static void SetState(IntPtr hwnd, int state)
        {
            var data = new NativeMethods.APPBARDATA
            {
                cbSize = (uint)Marshal.SizeOf<NativeMethods.APPBARDATA>(),
                hWnd = hwnd,
                lParam = new IntPtr(state)
            };
            NativeMethods.SHAppBarMessage(NativeMethods.ABM_SETSTATE, ref data);
        }

        private void TryDeleteSentinel()
        {
            try { if (File.Exists(_sentinelPath)) File.Delete(_sentinelPath); } catch { }
        }
    }
}
