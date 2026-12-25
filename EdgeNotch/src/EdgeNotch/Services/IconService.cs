using System;
using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using EdgeNotch.Interop;

namespace EdgeNotch.Services
{
    /// <summary>
    /// Turns a file path into a WPF icon, off the UI thread.
    ///
    /// Extraction runs on one dedicated STA thread because the shell COM objects are
    /// apartment-threaded and a cold icon can hit disk; doing this on the dispatcher
    /// would hitch the dock on first paint. Results are frozen, cached and shared.
    /// </summary>
    public sealed class IconService : IDisposable
    {
        private readonly record struct IconRequest(string Path, int Size, Action<ImageSource> Deliver);

        private readonly BlockingCollection<IconRequest> _queue = new();
        private readonly ConcurrentDictionary<string, ImageSource> _cache = new();
        private readonly ConcurrentDictionary<string, DateTime> _failed = new();
        private readonly Dispatcher _dispatcher;
        private readonly Thread _worker;

        private static readonly TimeSpan RetryFailedAfter = TimeSpan.FromMinutes(5);

        public IconService()
        {
            _dispatcher = Application.Current.Dispatcher;
            _worker = new Thread(Work) { IsBackground = true, Name = "EdgeNotch icons" };
            _worker.SetApartmentState(ApartmentState.STA);
            _worker.Start();
        }

        /// <summary>
        /// Delivers the icon for <paramref name="path"/> on the UI thread. Cache hits are
        /// delivered inline so a list rebuild doesn't re-extract anything.
        /// </summary>
        public void Request(string path, int size, Action<ImageSource> deliver)
        {
            if (string.IsNullOrWhiteSpace(path)) return;

            var key = CacheKey(path, size);
            if (_cache.TryGetValue(key, out var hit)) { deliver(hit); return; }

            // Don't retry a known-bad path on every refresh tick.
            if (_failed.TryGetValue(key, out var when) && DateTime.UtcNow - when < RetryFailedAfter) return;

            try { _queue.Add(new IconRequest(path, size, deliver)); } catch (InvalidOperationException) { /* shutting down */ }
        }

        /// <summary>
        /// Icon for a window whose executable path is unusable. Packaged apps hosted by
        /// ApplicationFrameHost.exe would otherwise resolve to that host's generic shell
        /// icon; the frame window itself proxies the real app icon via WM_GETICON.
        /// </summary>
        public void RequestWindow(IntPtr hwnd, int size, Action<ImageSource> deliver)
        {
            if (hwnd == IntPtr.Zero) return;

            var key = "hwnd:" + hwnd.ToInt64().ToString("X") + "|" + size;
            if (_cache.TryGetValue(key, out var hit)) { deliver(hit); return; }
            if (_failed.TryGetValue(key, out var when) && DateTime.UtcNow - when < RetryFailedAfter) return;

            try
            {
                var image = FromWindow(hwnd);
                if (image == null) { _failed[key] = DateTime.UtcNow; return; }
                _cache[key] = image;
                deliver(image);
            }
            catch { _failed[key] = DateTime.UtcNow; }
        }

        /// <summary>
        /// These HICONs belong to the target window or its class -- never DestroyIcon them,
        /// doing so corrupts the other process.
        /// </summary>
        private static ImageSource? FromWindow(IntPtr hwnd)
        {
            foreach (var type in new[] { NativeMethods.ICON_BIG, NativeMethods.ICON_SMALL2, NativeMethods.ICON_SMALL })
            {
                if (NativeMethods.SendMessageTimeout(hwnd, NativeMethods.WM_GETICON, new IntPtr(type),
                        IntPtr.Zero, NativeMethods.SMTO_ABORTIFHUNG, 120, out var result) != IntPtr.Zero &&
                    result != IntPtr.Zero)
                {
                    var img = FromHIcon(result);
                    if (img != null) return img;
                }
            }

            if (IntPtr.Size == 8)
            {
                foreach (var index in new[] { NativeMethods.GCLP_HICON, NativeMethods.GCLP_HICONSM })
                {
                    var h = NativeMethods.GetClassLongPtr(hwnd, index);
                    if (h == IntPtr.Zero) continue;
                    var img = FromHIcon(h);
                    if (img != null) return img;
                }
            }

            return null;
        }

        private static ImageSource? FromHIcon(IntPtr hIcon)
        {
            try
            {
                var src = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(
                    hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                src.Freeze();
                return src;
            }
            catch { return null; }
        }

        private void Work()
        {
            foreach (var req in _queue.GetConsumingEnumerable())
            {
                var key = CacheKey(req.Path, req.Size);
                try
                {
                    var image = Extract(req.Path, req.Size);
                    if (image == null) { _failed[key] = DateTime.UtcNow; continue; }

                    _cache[key] = image;
                    _dispatcher.BeginInvoke(() => req.Deliver(image));
                }
                catch
                {
                    _failed[key] = DateTime.UtcNow;
                }
            }
        }

        private static ImageSource? Extract(string path, int size)
        {
            var iid = ShellInterop.IID_IShellItemImageFactory;
            ShellInterop.SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out var factory);
            if (factory == null) return null;

            IntPtr hbitmap = IntPtr.Zero;
            try
            {
                factory.GetImage(new ShellInterop.SIZE { cx = size, cy = size },
                    ShellInterop.SIIGBF.IconOnly | ShellInterop.SIIGBF.BiggerSizeOk, out hbitmap);
                return hbitmap == IntPtr.Zero ? null : ToImageSource(hbitmap);
            }
            finally
            {
                // The HBITMAP is ours; leaking one per refresh exhausts the GDI quota and
                // the symptom is WPF silently rendering nothing, not an exception.
                if (hbitmap != IntPtr.Zero) ShellInterop.DeleteObject(hbitmap);
                Marshal.ReleaseComObject(factory);
            }
        }

        /// <summary>
        /// Reads the bitmap out via GetDIBits with a negative biHeight, which demands
        /// top-down rows regardless of how the source DIB is oriented -- reading the
        /// DIB section's bits directly yields upside-down icons. CreateBitmapSourceFromHBitmap
        /// is the other obvious option but drops to Bgr32 on some inputs, which shows up as
        /// black corners on rounded icons.
        /// </summary>
        private static ImageSource? ToImageSource(IntPtr hbitmap)
        {
            var bm = new ShellInterop.BITMAP();
            if (ShellInterop.GetObject(hbitmap, Marshal.SizeOf<ShellInterop.BITMAP>(), ref bm) == 0) return null;
            if (bm.bmWidth <= 0 || bm.bmHeight <= 0) return null;

            var hdc = ShellInterop.GetDC(IntPtr.Zero);
            if (hdc == IntPtr.Zero) return null;
            try
            {
                var bi = new ShellInterop.BITMAPINFOHEADER
                {
                    biSize = Marshal.SizeOf<ShellInterop.BITMAPINFOHEADER>(),
                    biWidth = bm.bmWidth,
                    biHeight = -bm.bmHeight, // negative: top-down
                    biPlanes = 1,
                    biBitCount = 32,
                    biCompression = ShellInterop.BI_RGB
                };

                int stride = bm.bmWidth * 4;
                var buffer = new byte[stride * bm.bmHeight];
                if (ShellInterop.GetDIBits(hdc, hbitmap, 0, (uint)bm.bmHeight, buffer, ref bi,
                        ShellInterop.DIB_RGB_COLORS) == 0)
                    return null;

                // The shell hands back premultiplied alpha and GetDIBits copies it verbatim.
                var src = BitmapSource.Create(bm.bmWidth, bm.bmHeight, 96, 96,
                    PixelFormats.Pbgra32, null, buffer, stride);
                src.Freeze();
                return src;
            }
            finally
            {
                ShellInterop.ReleaseDC(IntPtr.Zero, hdc);
            }
        }

        private static string CacheKey(string path, int size) => $"{path.ToLowerInvariant()}|{size}";

        public void Dispose()
        {
            try { _queue.CompleteAdding(); } catch { }
        }
    }
}
