using System;
using System.Runtime.InteropServices;

namespace EdgeNotch.Interop
{
    /// <summary>
    /// Shell COM for pulling crisp icons out of files and shortcuts. This is the documented
    /// shobjidl_core.h surface -- Windows resolves a .lnk's icon (including packaged-app
    /// targets and "resource.dll,-123" references) for us, which is why it beats cracking
    /// the shortcut open by hand.
    /// </summary>
    internal static class ShellInterop
    {
        [StructLayout(LayoutKind.Sequential)]
        internal struct SIZE { public int cx, cy; }

        [Flags]
        internal enum SIIGBF
        {
            ResizeToFit = 0x00,
            BiggerSizeOk = 0x01,
            MemoryOnly = 0x02,
            IconOnly = 0x04,
            ThumbnailOnly = 0x08,
            InCacheOnly = 0x10,
            ScaleUp = 0x100
        }

        [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"),
         InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        internal interface IShellItemImageFactory
        {
            /// <summary>Returns an HBITMAP the caller owns and must DeleteObject.</summary>
            void GetImage(SIZE size, SIIGBF flags, out IntPtr phbm);
        }

        internal static readonly Guid IID_IShellItemImageFactory =
            new("bcc18b79-ba16-442f-80c4-8a59c30c463b");

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
        internal static extern void SHCreateItemFromParsingName(
            [MarshalAs(UnmanagedType.LPWStr)] string path, IntPtr pbc, ref Guid riid,
            [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory ppv);

        [StructLayout(LayoutKind.Sequential)]
        internal struct BITMAP
        {
            public int bmType, bmWidth, bmHeight, bmWidthBytes;
            public ushort bmPlanes, bmBitsPixel;
            public IntPtr bmBits;
        }

        // ---- Packaged-app identity ----

        [StructLayout(LayoutKind.Sequential)]
        internal struct PROPERTYKEY { public Guid fmtid; public uint pid; }

        [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"),
         InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        internal interface IPropertyStore
        {
            void GetCount(out uint count);
            void GetAt(uint index, out PROPERTYKEY key);
            void GetValue(ref PROPERTYKEY key, [In, Out] PropVariant value);
            void SetValue(ref PROPERTYKEY key, PropVariant value);
            void Commit();
        }

        [StructLayout(LayoutKind.Sequential)]
        internal sealed class PropVariant : IDisposable
        {
            private ushort _vt;
            private ushort _r1, _r2, _r3;
            private IntPtr _ptr;
            private int _ptr2;

            private const ushort VT_LPWSTR = 31;

            public string? AsString() => _vt == VT_LPWSTR ? Marshal.PtrToStringUni(_ptr) : null;

            public void Dispose()
            {
                PropVariantClear(this);
                GC.SuppressFinalize(this);
            }

            [DllImport("ole32.dll")]
            private static extern int PropVariantClear(PropVariant pv);
        }

        [DllImport("shell32.dll")]
        internal static extern int SHGetPropertyStoreForWindow(IntPtr hwnd, ref Guid iid,
            [MarshalAs(UnmanagedType.Interface)] out IPropertyStore store);

        /// <summary>
        /// A packaged app's AppUserModelID, e.g. "Microsoft.MicrosoftStickyNotes_8wekyb3d8bbwe!App".
        /// This is the only reliable way to identify one from its window: the frame window carries
        /// no icon of its own, and the CoreWindow's class icon is shared by every packaged app.
        /// </summary>
        internal static string? AppUserModelId(IntPtr hwnd)
        {
            try
            {
                var iid = typeof(IPropertyStore).GUID;
                if (SHGetPropertyStoreForWindow(hwnd, ref iid, out var store) != 0 || store == null)
                    return null;

                try
                {
                    var key = new PROPERTYKEY
                    {
                        fmtid = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"),
                        pid = 5
                    };
                    using var value = new PropVariant();
                    store.GetValue(ref key, value);
                    var id = value.AsString();
                    return string.IsNullOrWhiteSpace(id) ? null : id;
                }
                finally { Marshal.ReleaseComObject(store); }
            }
            catch { return null; }
        }

        // ---- Shortcut resolution (merging a pin with its running window) ----

        [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
        internal class ShellLink { }

        [ComImport, Guid("000214F9-0000-0000-C000-000000000046"),
         InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        internal interface IShellLinkW
        {
            // GetPath is vtable slot 0; the rest are never called, so they're not declared.
            void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder file,
                int cch, IntPtr pfd, uint flags);
        }

        [ComImport, Guid("0000010b-0000-0000-C000-000000000046"),
         InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        internal interface IPersistFile
        {
            void GetClassID(out Guid pClassID); // from IPersist; must come first
            [PreserveSig] int IsDirty();
            void Load([MarshalAs(UnmanagedType.LPWStr)] string fileName, uint mode);
            void Save([MarshalAs(UnmanagedType.LPWStr)] string? fileName, bool remember);
            void SaveCompleted([MarshalAs(UnmanagedType.LPWStr)] string? fileName);
            void GetCurFile([MarshalAs(UnmanagedType.LPWStr)] out string fileName);
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct BITMAPINFOHEADER
        {
            public int biSize, biWidth, biHeight;
            public ushort biPlanes, biBitCount;
            public uint biCompression, biSizeImage;
            public int biXPelsPerMeter, biYPelsPerMeter;
            public uint biClrUsed, biClrImportant;
        }

        internal const uint BI_RGB = 0;
        internal const uint DIB_RGB_COLORS = 0;

        [DllImport("gdi32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool DeleteObject(IntPtr hObject);

        [DllImport("gdi32.dll")]
        internal static extern int GetObject(IntPtr hObject, int cb, ref BITMAP obj);

        [DllImport("gdi32.dll")]
        internal static extern int GetDIBits(IntPtr hdc, IntPtr hbm, uint start, uint lines,
            [Out] byte[]? bits, ref BITMAPINFOHEADER bi, uint usage);

        [DllImport("user32.dll")]
        internal static extern IntPtr GetDC(IntPtr hwnd);

        [DllImport("user32.dll")]
        internal static extern int ReleaseDC(IntPtr hwnd, IntPtr hdc);

        // ---- Recycle Bin ----

        /// <summary>
        /// Natural alignment, NOT packed: on x64 the fields sit at 8-byte boundaries, and
        /// forcing Pack = 1 makes the shell read pFrom off the wrong offset and take the
        /// process down with an access violation.
        /// </summary>
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        internal struct SHFILEOPSTRUCT
        {
            public IntPtr hwnd;
            public uint wFunc;
            [MarshalAs(UnmanagedType.LPWStr)] public string pFrom;
            [MarshalAs(UnmanagedType.LPWStr)] public string? pTo;
            public ushort fFlags;
            [MarshalAs(UnmanagedType.Bool)] public bool fAnyOperationsAborted;
            public IntPtr hNameMappings;
            [MarshalAs(UnmanagedType.LPWStr)] public string? lpszProgressTitle;
        }

        internal const uint FO_DELETE = 0x0003;
        internal const ushort FOF_ALLOWUNDO = 0x0040;    // to the Recycle Bin, not straight out
        internal const ushort FOF_NOCONFIRMATION = 0x0010;
        internal const ushort FOF_WANTNUKEWARNING = 0x4000; // still warn if it CAN'T be recycled

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        internal static extern int SHFileOperation(ref SHFILEOPSTRUCT op);
    }
}
