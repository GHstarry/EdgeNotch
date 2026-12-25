using System;
using System.Collections.Generic;
using EdgeNotch.Interop;

namespace EdgeNotch.Services
{
    /// <summary>Finds the real Explorer taskbar window(s): the main one plus one per extra monitor.</summary>
    internal static class TaskbarWindows
    {
        public static IEnumerable<IntPtr> All()
        {
            var main = NativeMethods.FindWindow("Shell_TrayWnd", null);
            if (main != IntPtr.Zero) yield return main;

            IntPtr child = IntPtr.Zero;
            while (true)
            {
                child = NativeMethods.FindWindowEx(IntPtr.Zero, child, "Shell_SecondaryTrayWnd", null);
                if (child == IntPtr.Zero) yield break;
                yield return child;
            }
        }
    }
}
