using System;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using EdgeNotch.Interop;
using EdgeNotch.Models;

namespace EdgeNotch.Services
{
    /// <summary>
    /// Applies a composition effect to the real Explorer taskbar(s) via
    /// SetWindowCompositionAttribute. Re-applies on a timer because Explorer
    /// resets the effect on state changes and restarts. Restores Normal on dispose.
    /// </summary>
    public sealed class TaskbarStyler : IDisposable
    {
        private readonly DispatcherTimer _reapply;
        private AppSettings _settings;

        public TaskbarStyler(AppSettings settings)
        {
            _settings = settings;
            _reapply = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            _reapply.Tick += (_, _) => Apply();
        }

        public void Start()
        {
            Apply();
            _reapply.Start();
        }

        public void UpdateSettings(AppSettings settings)
        {
            _settings = settings;
            Apply();
        }

        private void Apply()
        {
            var mode = _settings.TaskbarMode;
            var accent = mode switch
            {
                TaskbarMode.Clear       => NativeMethods.AccentState.ACCENT_ENABLE_TRANSPARENTGRADIENT,
                TaskbarMode.Transparent => NativeMethods.AccentState.ACCENT_ENABLE_TRANSPARENTGRADIENT,
                TaskbarMode.Blur        => NativeMethods.AccentState.ACCENT_ENABLE_BLURBEHIND,
                TaskbarMode.Acrylic     => NativeMethods.AccentState.ACCENT_ENABLE_ACRYLICBLURBEHIND,
                _                       => NativeMethods.AccentState.ACCENT_DISABLED
            };

            // Clear = transparent with alpha 0 (see-through); others use the tint.
            byte a = mode == TaskbarMode.Clear ? (byte)0 : _settings.TintA;
            uint gradient = (uint)(a << 24 | _settings.TintB << 16 | _settings.TintG << 8 | _settings.TintR);

            foreach (var hwnd in TaskbarWindows.All())
                SetAccent(hwnd, accent, gradient);
        }

        private static void SetAccent(IntPtr hwnd, NativeMethods.AccentState state, uint gradientColor)
        {
            var policy = new NativeMethods.AccentPolicy
            {
                AccentState = state,
                AccentFlags = 2, // draw on all edges
                GradientColor = gradientColor,
                AnimationId = 0
            };

            int size = Marshal.SizeOf(policy);
            IntPtr ptr = Marshal.AllocHGlobal(size);
            try
            {
                Marshal.StructureToPtr(policy, ptr, false);
                var data = new NativeMethods.WindowCompositionAttributeData
                {
                    Attribute = NativeMethods.WCA_ACCENT_POLICY,
                    Data = ptr,
                    SizeOfData = size
                };
                NativeMethods.SetWindowCompositionAttribute(hwnd, ref data);
            }
            finally
            {
                Marshal.FreeHGlobal(ptr);
            }
        }

        public void RestoreNormal()
        {
            foreach (var hwnd in TaskbarWindows.All())
                SetAccent(hwnd, NativeMethods.AccentState.ACCENT_DISABLED, 0);
        }

        public void Dispose()
        {
            _reapply.Stop();
            RestoreNormal();
        }
    }
}
