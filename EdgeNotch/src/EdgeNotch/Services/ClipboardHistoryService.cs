using System;
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Interop;

namespace EdgeNotch.Services
{
    /// <summary>
    /// Keeps a short in-memory history of copied text using the clipboard-format
    /// listener. Nothing is written to disk; history clears when the app exits.
    /// Must be constructed on the UI (STA) thread.
    /// </summary>
    public sealed class ClipboardHistoryService : IDisposable
    {
        private const int WM_CLIPBOARDUPDATE = 0x031D;

        [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
        private static extern bool AddClipboardFormatListener(IntPtr hwnd);

        [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
        private static extern bool RemoveClipboardFormatListener(IntPtr hwnd);

        private HwndSource? _source;
        private int _max;
        private bool _enabled;
        private bool _suppressNext; // ignore the echo from our own SetText

        public ObservableCollection<string> History { get; } = new();

        public void Start(bool enabled, int max)
        {
            _enabled = enabled;
            _max = Math.Max(1, max);
            if (!enabled) return;

            var parameters = new HwndSourceParameters("EdgeNotchClipboard")
            {
                Width = 0,
                Height = 0,
                WindowStyle = 0,
                ParentWindow = new IntPtr(-3) // HWND_MESSAGE: message-only window
            };
            _source = new HwndSource(parameters);
            _source.AddHook(WndProc);
            AddClipboardFormatListener(_source.Handle);
            Capture();
        }

        public void UpdateConfig(bool enabled, int max)
        {
            _max = Math.Max(1, max);
            if (enabled && !_enabled) Start(true, max);
            else if (!enabled && _enabled) Disable();
            _enabled = enabled;
        }

        private void Disable()
        {
            if (_source != null)
            {
                RemoveClipboardFormatListener(_source.Handle);
                _source.RemoveHook(WndProc);
                _source.Dispose();
                _source = null;
            }
            History.Clear();
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WM_CLIPBOARDUPDATE) Capture();
            return IntPtr.Zero;
        }

        private void Capture()
        {
            if (_suppressNext) { _suppressNext = false; return; }
            try
            {
                if (!Clipboard.ContainsText()) return;
                var text = Clipboard.GetText();
                if (string.IsNullOrWhiteSpace(text)) return;

                // De-dupe: move an existing identical entry to the top.
                int existing = History.IndexOf(text);
                if (existing >= 0) History.RemoveAt(existing);

                History.Insert(0, text);
                while (History.Count > _max) History.RemoveAt(History.Count - 1);
            }
            catch { /* clipboard busy: ignore */ }
        }

        public void CopyBack(string text)
        {
            try
            {
                _suppressNext = true;
                Clipboard.SetText(text);
            }
            catch { _suppressNext = false; }
        }

        public void Dispose() => Disable();
    }
}
