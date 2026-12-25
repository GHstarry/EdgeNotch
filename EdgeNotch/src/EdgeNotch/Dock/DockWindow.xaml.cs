using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using EdgeNotch.Interop;
using EdgeNotch.Models;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace EdgeNotch.Dock
{
    /// <summary>
    /// The floating dock: one full-width overlay at the bottom of a monitor holding three
    /// rounded pills. The root grid has a null background so the gaps between the pills are
    /// click-through, which is what lets the app underneath show between them.
    /// </summary>
    public partial class DockWindow : Window
    {
        private AppSettings _settings;
        private readonly DispatcherTimer _topmostTimer;
        private readonly DispatcherTimer _revealWatch;
        private bool _hiddenForTaskbar;

        /// <summary>Room above the pills for the drop shadow to render into.</summary>
        private const double ShadowPad = 24;

        public DockWindow(DockViewModel vm, AppSettings settings, int monitorIndex)
        {
            _settings = settings;
            MonitorIndex = monitorIndex;
            DataContext = vm;
            InitializeComponent();

            ApplySizing();

            _topmostTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            _topmostTimer.Tick += (_, _) => ReassertTopmost();

            // The revealed taskbar is topmost too, so rather than fight it for z-order we
            // just get out of its way while it's on screen.
            _revealWatch = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            _revealWatch.Tick += (_, _) => CheckTaskbarReveal();

            Loaded += OnLoaded;
            SourceInitialized += OnSourceInitialized;
            SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        }

        /// <summary>The monitor this dock is pinned to.</summary>
        public int MonitorIndex { get; }

        /// <summary>This window's HWND, needed as the appbar handle for the auto-hide call.</summary>
        public IntPtr Handle => new WindowInteropHelper(this).Handle;

        public void ApplySettings(AppSettings settings)
        {
            _settings = settings;
            ApplySizing();
            PositionWindow();
        }

        private void ApplySizing()
        {
            double h = _settings.DockPillHeight;
            var radius = new CornerRadius(h / 2.0); // stadium ends
            int bottom = _settings.DockBottomMargin;
            int side = _settings.DockSideMargin;

            LeftPill.Height = CenterPill.Height = RightPill.Height = h;
            LeftPill.CornerRadius = CenterPill.CornerRadius = RightPill.CornerRadius = radius;

            LeftPill.Margin = new Thickness(side, 0, 0, bottom);
            CenterPill.Margin = new Thickness(0, 0, 0, bottom);
            RightPill.Margin = new Thickness(0, 0, side, bottom);

            Height = ShadowPad + h + bottom;
        }

        private void OnSourceInitialized(object? sender, EventArgs e)
        {
            var helper = new WindowInteropHelper(this);
            int ex = NativeMethods.GetWindowLong(helper.Handle, NativeMethods.GWL_EXSTYLE);
            ex |= NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE;
            NativeMethods.SetWindowLong(helper.Handle, NativeMethods.GWL_EXSTYLE, ex);
        }

        private void OnLoaded(object? sender, RoutedEventArgs e)
        {
            PositionWindow();
            _topmostTimer.Start();
            _revealWatch.Start();
        }

        /// <summary>Fades out while the auto-hidden taskbar has slid into view over us.</summary>
        private void CheckTaskbarReveal()
        {
            try
            {
                if (!_settings.DockHideWhenTaskbarVisible) { SetHiddenForTaskbar(false); return; }

                var tray = NativeMethods.FindWindow("Shell_TrayWnd", null);
                if (tray == IntPtr.Zero || !NativeMethods.GetWindowRect(tray, out var r))
                {
                    SetHiddenForTaskbar(false);
                    return;
                }

                var screens = Forms.Screen.AllScreens;
                int idx = Math.Clamp(MonitorIndex, 0, screens.Length - 1);
                var bounds = screens[idx].Bounds;

                bool sameMonitor = r.Left < bounds.Right && r.Right > bounds.Left;
                // Retracted, the taskbar sits all but a sliver below the screen edge.
                bool revealed = sameMonitor && (bounds.Bottom - r.Top) > 20;
                SetHiddenForTaskbar(revealed);
            }
            catch { }
        }

        private void SetHiddenForTaskbar(bool hidden)
        {
            if (hidden == _hiddenForTaskbar) return;
            _hiddenForTaskbar = hidden;
            Opacity = hidden ? 0 : 1;
            IsHitTestVisible = !hidden;
        }

        private void OnDisplaySettingsChanged(object? sender, EventArgs e)
            => Dispatcher.BeginInvoke(PositionWindow);

        protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
        {
            base.OnDpiChanged(oldDpi, newDpi);
            Dispatcher.BeginInvoke(PositionWindow);
        }

        /// <summary>
        /// Spans the target monitor's full width, flush with its bottom edge. The DPI comes from
        /// the target monitor rather than the one we currently occupy, so a dock aimed at a
        /// different-scaled monitor gets the right width on the first pass.
        /// </summary>
        private void PositionWindow()
        {
            try
            {
                var screens = Forms.Screen.AllScreens;
                int idx = Math.Clamp(MonitorIndex, 0, screens.Length - 1);
                var bounds = screens[idx].Bounds; // device pixels

                var center = new NativeMethods.POINT
                {
                    X = bounds.Left + bounds.Width / 2,
                    Y = bounds.Top + bounds.Height / 2
                };

                double scaleX = 1.0, scaleY = 1.0;
                var hmon = NativeMethods.MonitorFromPoint(center, NativeMethods.MONITOR_DEFAULTTONEAREST);
                if (hmon != IntPtr.Zero &&
                    NativeMethods.GetDpiForMonitor(hmon, NativeMethods.MONITOR_DPI_TYPE.MDT_EFFECTIVE_DPI,
                        out uint dpiX, out uint dpiY) == 0 && dpiX > 0 && dpiY > 0)
                {
                    scaleX = dpiX / 96.0;
                    scaleY = dpiY / 96.0;
                }

                Width = bounds.Width / scaleX; // DIPs; Height is already set by ApplySizing
                int deviceH = (int)Math.Round(Height * scaleY);

                // SWP_SHOWWINDOW only when the dock is meant to be on screen: repositioning a
                // hidden dock (display change, settings apply) must not bring it back.
                uint flags = NativeMethods.SWP_NOACTIVATE;
                if (IsVisible) flags |= NativeMethods.SWP_SHOWWINDOW;

                var helper = new WindowInteropHelper(this);
                NativeMethods.SetWindowPos(helper.Handle, NativeMethods.HWND_TOPMOST,
                    bounds.Left, bounds.Bottom - deviceH, bounds.Width, deviceH, flags);
            }
            catch { /* positioning is best-effort */ }
        }

        private void ReassertTopmost()
        {
            try
            {
                var helper = new WindowInteropHelper(this);
                if (helper.Handle == IntPtr.Zero) return;
                NativeMethods.SetWindowPos(helper.Handle, NativeMethods.HWND_TOPMOST,
                    0, 0, 0, 0,
                    NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOACTIVATE);
            }
            catch { }
        }

        // ---- Drag to reorder the centre pill ----
        //
        // Done by hand rather than with WPF's DragDrop: that goes through OLE, which wants a
        // registered drop target and behaves badly on a layered WS_EX_NOACTIVATE overlay.
        // Tracking the mouse ourselves also gives the live shuffle a real dock has.

        private const double DragThreshold = 5;

        private Point _pressPoint;
        private DockItem? _pressItem;
        private bool _dragging;
        private FrameworkElement? _dragContainer;

        private void Apps_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            _pressPoint = e.GetPosition(AppsItems);
            _pressItem = ItemAt(_pressPoint);
            _dragging = false;
        }

        private void Apps_PreviewMouseMove(object sender, MouseEventArgs e)
        {
            if (e.LeftButton != MouseButtonState.Pressed || _pressItem == null) return;

            var pos = e.GetPosition(AppsItems);

            if (!_dragging)
            {
                if (Math.Abs(pos.X - _pressPoint.X) < DragThreshold &&
                    Math.Abs(pos.Y - _pressPoint.Y) < DragThreshold) return;

                // Taking capture off the Button cancels its press, so no Click fires afterwards.
                _dragging = true;
                AppsItems.CaptureMouse();
                _dragContainer = ContainerFor(_pressItem);
                if (_dragContainer != null) _dragContainer.Opacity = 0.45;
            }

            if (DataContext is not DockViewModel vm) return;

            int from = vm.CenterItems.IndexOf(_pressItem);
            int to = IndexAt(pos);
            if (from >= 0 && to >= 0 && from != to)
            {
                vm.MoveItem(from, to);
                _dragContainer = ContainerFor(_pressItem);
                if (_dragContainer != null) _dragContainer.Opacity = 0.45;
            }
        }

        private void Apps_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (!_dragging)
            {
                _pressItem = null;
                return;
            }

            AppsItems.ReleaseMouseCapture();
            if (_dragContainer != null) _dragContainer.Opacity = 1;
            _dragContainer = null;
            _dragging = false;
            _pressItem = null;

            (DataContext as DockViewModel)?.CommitOrder();
            e.Handled = true; // swallow the click that would otherwise activate the app
        }

        private FrameworkElement? ContainerFor(DockItem item)
            => AppsItems.ItemContainerGenerator.ContainerFromItem(item) as FrameworkElement;

        private DockItem? ItemAt(Point p)
        {
            int i = IndexAt(p);
            return i >= 0 && i < AppsItems.Items.Count ? AppsItems.Items[i] as DockItem : null;
        }

        /// <summary>Index whose horizontal midpoint the pointer has passed.</summary>
        private int IndexAt(Point p)
        {
            int count = AppsItems.Items.Count;
            for (int i = 0; i < count; i++)
            {
                if (AppsItems.ItemContainerGenerator.ContainerFromIndex(i) is not FrameworkElement fe) continue;
                if (fe.ActualWidth <= 0) continue;

                var left = fe.TransformToAncestor(AppsItems).Transform(new Point(0, 0)).X;
                if (p.X < left + fe.ActualWidth / 2) return i;
            }
            return count - 1;
        }

        public void Shutdown()
        {
            _topmostTimer.Stop();
            _revealWatch.Stop();
            SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        }
    }
}
