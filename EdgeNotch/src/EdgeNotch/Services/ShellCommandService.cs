using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using EdgeNotch.Interop;
using Microsoft.Win32;

namespace EdgeNotch.Services
{
    /// <summary>
    /// Opens the real Windows shell surfaces (Start, Search, Task View, Quick Settings,
    /// Notifications) by synthesising their keyboard shortcuts. This is how the dock gets
    /// working system UI without reimplementing any of it.
    /// </summary>
    public sealed class ShellCommandService
    {
        public void OpenStart() => Send(NativeMethods.VK_CONTROL, NativeMethods.VK_ESCAPE);
        public void OpenSearch() => SendWin('S');
        public void OpenTaskView() => Send(NativeMethods.VK_LWIN, NativeMethods.VK_TAB);
        public void OpenWidgets() => SendWin('W');
        public void OpenQuickSettings() => SendWin('A');
        public void OpenNotifications() => SendWin('N');
        public void ShowDesktop() => SendWin('D');

        /// <summary>
        /// Opens Windows' own hidden-icons flyout. The tray can't be mirrored onto the dock --
        /// its XAML tree only exists while the flyout is on screen -- so this is a shortcut to
        /// the real thing instead, saving a trip to the screen corner.
        ///
        /// Win+B focuses the "Show Hidden Icons" button (revealing the taskbar if it's
        /// auto-hidden); Enter then opens it.
        /// </summary>
        public async void OpenTrayOverflow()
        {
            try
            {
                Send(NativeMethods.VK_LWIN, NativeMethods.VK_B);
                // The shell needs a moment to move focus before Enter means anything.
                await Task.Delay(250).ConfigureAwait(true);
                SendKey(NativeMethods.VK_RETURN);
            }
            catch { }
        }

        /// <summary>Cycles to the next input language, the same as the Win+Space shortcut.</summary>
        public void SwitchInputLanguage() => Send(NativeMethods.VK_LWIN, NativeMethods.VK_SPACE);

        /// <summary>
        /// Whether Windows is currently showing a Widgets button. When the user has turned
        /// Widgets off (or policy removed it) Win+W does nothing, so the dock hides its button
        /// rather than shipping one that silently fails.
        /// </summary>
        public static bool WidgetsAvailable()
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced");
                return key?.GetValue("TaskbarDa") is int v && v != 0;
            }
            catch { return false; }
        }

        /// <summary>
        /// Focuses a window, or minimises it when it's already in front -- the same
        /// behaviour as clicking a real taskbar button.
        /// </summary>
        public void ActivateOrMinimize(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return;
            try
            {
                if (NativeMethods.GetForegroundWindow() == hwnd)
                {
                    NativeMethods.ShowWindow(hwnd, NativeMethods.SW_MINIMIZE);
                    return;
                }

                if (NativeMethods.IsIconic(hwnd)) NativeMethods.ShowWindow(hwnd, NativeMethods.SW_RESTORE);

                // The usual case: the user just clicked us, so our process owns the last input
                // event and the foreground lock lets this through.
                if (NativeMethods.SetForegroundWindow(hwnd)) return;

                // Fallback: borrow the target's input queue so the foreground lock sees us as
                // the same input context.
                uint targetTid = NativeMethods.GetWindowThreadProcessId(hwnd, out _);
                uint ownTid = NativeMethods.GetCurrentThreadId();
                if (targetTid != 0 && targetTid != ownTid)
                {
                    bool attached = NativeMethods.AttachThreadInput(ownTid, targetTid, true);
                    try
                    {
                        NativeMethods.BringWindowToTop(hwnd);
                        if (NativeMethods.SetForegroundWindow(hwnd)) return;
                    }
                    finally
                    {
                        if (attached) NativeMethods.AttachThreadInput(ownTid, targetTid, false);
                    }
                }

                // Last resort; unreliable against elevated windows, and not worth retrying.
                NativeMethods.SwitchToThisWindow(hwnd, true);
            }
            catch { }
        }

        private static void SendWin(char letter) => Send(NativeMethods.VK_LWIN, (ushort)letter);

        /// <summary>A single key with no modifier.</summary>
        private static void SendKey(ushort vk)
        {
            try
            {
                var inputs = new[] { Key(vk, up: false), Key(vk, up: true) };
                NativeMethods.SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<NativeMethods.INPUT>());
            }
            catch { }
        }

        /// <summary>
        /// Presses modifier+key as one SendInput batch so nothing interleaves between the
        /// down and up events.
        /// </summary>
        private static void Send(ushort modifier, ushort key)
        {
            try
            {
                var inputs = new List<NativeMethods.INPUT>(5);

                // A Windows key left stuck down by an earlier chord turns the next one into a
                // no-op, so release it defensively first.
                if ((NativeMethods.GetAsyncKeyState(NativeMethods.VK_LWIN) & 0x8000) != 0 &&
                    modifier != NativeMethods.VK_LWIN)
                {
                    inputs.Add(Key(NativeMethods.VK_LWIN, up: true));
                }

                inputs.Add(Key(modifier, up: false));
                inputs.Add(Key(key, up: false));
                inputs.Add(Key(key, up: true));
                inputs.Add(Key(modifier, up: true));

                var arr = inputs.ToArray();
                NativeMethods.SendInput((uint)arr.Length, arr, Marshal.SizeOf<NativeMethods.INPUT>());
            }
            catch { /* best effort: a failed chord should never take the dock down */ }
        }

        private static NativeMethods.INPUT Key(ushort vk, bool up) => new()
        {
            type = NativeMethods.INPUT_KEYBOARD,
            u = new NativeMethods.INPUTUNION
            {
                ki = new NativeMethods.KEYBDINPUT
                {
                    wVk = vk,
                    dwFlags = up ? NativeMethods.KEYEVENTF_KEYUP : 0
                }
            }
        };
    }
}
