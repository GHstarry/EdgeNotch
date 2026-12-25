using System;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using EdgeNotch.Interop;
using EdgeNotch.Models;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace EdgeNotch.Notch
{
    public partial class NotchWindow : Window
    {
        private readonly NotchViewModel _vm;
        private AppSettings _settings;
        private readonly DispatcherTimer _collapseTimer;
        private readonly DispatcherTimer _topmostTimer;
        private bool _expanded;

        /// <summary>Opened by a click, so it stays down until clicked again.</summary>
        private bool _pinnedOpen;
        private bool _hoverHooked;

        /// <summary>Below this the collapsed sliver is too short for the clock, so it's hidden.</summary>
        private const double MinContentHeight = 24;

        /// <summary>
        /// Slack around the island for its drop shadow. Only applied at the sides and below:
        /// padding the top would push the notch down off the screen edge.
        /// </summary>
        private const double ShadowPad = 30;

        public NotchWindow(NotchViewModel vm, AppSettings settings)
        {
            _vm = vm;
            _settings = settings;
            DataContext = vm;
            InitializeComponent();

            ApplySizing();

            _collapseTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) };
            _collapseTimer.Tick += (_, _) => EvaluateCollapse();

            _topmostTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            _topmostTimer.Tick += (_, _) => ReassertTopmost();

            // Bubbling, not Preview: buttons and sliders inside the expanded panel mark the
            // event handled, so clicking Play can't also collapse the notch.
            Island.MouseLeftButtonDown += Island_Click;
            ApplyTrigger();

            Loaded += OnLoaded;
            SourceInitialized += OnSourceInitialized;
            SystemEvents.DisplaySettingsChanged += (_, _) => Dispatcher.BeginInvoke(PositionWindow);
        }

        public void ApplySettings(AppSettings settings)
        {
            _settings = settings;
            _vm.ApplySettings(settings);
            ApplyTrigger();
            ApplySizing();
            PositionWindow();
        }

        /// <summary>Hover handlers exist only while the trigger includes hovering.</summary>
        private void ApplyTrigger()
        {
            if (_settings.NotchExpandTrigger == NotchExpandTrigger.Hover && _pinnedOpen)
            {
                // Switching to pure hover with the notch pinned down would strand it open.
                _pinnedOpen = false;
                if (_expanded) _collapseTimer.Start();
            }

            bool wantHover = _settings.NotchExpandTrigger != NotchExpandTrigger.Click;
            if (wantHover == _hoverHooked) return;

            if (wantHover)
            {
                Island.MouseEnter += Island_MouseEnter;
                Island.MouseLeave += Island_MouseLeave;
            }
            else
            {
                Island.MouseEnter -= Island_MouseEnter;
                Island.MouseLeave -= Island_MouseLeave;
            }
            _hoverHooked = wantHover;
        }

        private void ApplySizing()
        {
            Width = _settings.NotchExpandedWidth + ShadowPad * 2;
            // No top padding: the island is anchored at y = NotchTopOffset so that an offset of
            // 0 puts it hard against the screen edge. The shadow above just falls off-screen.
            Height = _settings.NotchExpandedHeight + _settings.NotchTopOffset + ShadowPad;

            Island.Margin = new Thickness(0, _settings.NotchTopOffset, 0, 0);

            // Flush against the edge, square off the top corners so the notch looks cut out of
            // the screen; lift it away and it becomes a free-floating pill again.
            Island.CornerRadius = _settings.NotchTopOffset > 0
                ? new CornerRadius(20)
                : new CornerRadius(0, 0, 20, 20);

            if (!_expanded) SetIslandSize(_settings.NotchCollapsedWidth, CollapsedHeight);
        }

        private double CollapsedHeight => Math.Max(4, _settings.NotchCollapsedHeight);

        /// <summary>
        /// Width/Height stay under animation control once Expand has run, which silently ignores
        /// plain assignment -- so clear the animation first.
        /// </summary>
        private void SetIslandSize(double width, double height)
        {
            Island.BeginAnimation(WidthProperty, null);
            Island.BeginAnimation(HeightProperty, null);
            Island.Width = width;
            Island.Height = height;
            UpdateCollapsedContent();
        }

        /// <summary>A sliver only a few pixels tall can't show a clock, so don't clip one into it.</summary>
        private void UpdateCollapsedContent() =>
            CollapsedPanel.Visibility = !_expanded && CollapsedHeight < MinContentHeight
                ? Visibility.Collapsed
                : Visibility.Visible;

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
        }

        private void PositionWindow()
        {
            try
            {
                var screens = Forms.Screen.AllScreens;
                int idx = Math.Clamp(_settings.NotchMonitorIndex, 0, screens.Length - 1);
                var bounds = screens[idx].Bounds; // device pixels

                var dpi = VisualTreeHelper.GetDpi(this);
                double deviceW = ActualWidth * dpi.DpiScaleX;

                int left = bounds.Left + (int)Math.Round((bounds.Width - deviceW) / 2.0);
                int top = bounds.Top;

                var helper = new WindowInteropHelper(this);
                NativeMethods.SetWindowPos(helper.Handle, NativeMethods.HWND_TOPMOST,
                    left, top, 0, 0,
                    NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW);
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

        // ---- Expand / collapse ----

        private void Island_MouseEnter(object sender, System.Windows.Input.MouseEventArgs e) => Expand();

        private void Island_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e) => _collapseTimer.Start();

        /// <summary>
        /// Click to drop the notch down, click again to put it back. In HoverOrClick the click
        /// pins it instead, so it survives the mouse wandering off.
        /// </summary>
        private void Island_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (_settings.NotchExpandTrigger == NotchExpandTrigger.Hover) return;

            if (_expanded && (_pinnedOpen || _settings.NotchExpandTrigger == NotchExpandTrigger.Click))
            {
                _pinnedOpen = false;
                _collapseTimer.Stop();
                Collapse();
            }
            else
            {
                _pinnedOpen = true;
                Expand();
            }
        }

        private void Expand()
        {
            _collapseTimer.Stop();
            if (_expanded) return;
            _expanded = true;

            ExpandedPanel.IsHitTestVisible = true;
            CollapsedPanel.IsHitTestVisible = false;
            UpdateCollapsedContent();

            Animate(Island, WidthProperty, _settings.NotchExpandedWidth, 220);
            Animate(Island, HeightProperty, _settings.NotchExpandedHeight, 220);
            Fade(ExpandedPanel, 1, 180);
            Fade(CollapsedPanel, 0, 120);

            // Pinned open, nothing can collapse it but another click, so don't tick for nothing.
            if (!_pinnedOpen) _collapseTimer.Start();
        }

        private void Collapse()
        {
            if (!_expanded) return;
            _expanded = false;

            ExpandedPanel.IsHitTestVisible = false;
            CollapsedPanel.IsHitTestVisible = true;
            UpdateCollapsedContent();

            Animate(Island, WidthProperty, _settings.NotchCollapsedWidth, 200);
            Animate(Island, HeightProperty, CollapsedHeight, 200);
            Fade(ExpandedPanel, 0, 120);
            Fade(CollapsedPanel, 1, 180);
        }

        private void EvaluateCollapse()
        {
            bool keepOpen = _pinnedOpen
                            || Island.IsMouseOver
                            || _vm.ClipboardOpen
                            || (ClipPopup.Child?.IsMouseOver ?? false);
            if (keepOpen) return;
            _collapseTimer.Stop();
            Collapse();
        }

        private static void Animate(UIElement target, DependencyProperty prop, double to, int ms)
        {
            var anim = new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            (target as System.Windows.Media.Animation.IAnimatable)?.BeginAnimation(prop, anim);
        }

        private static void Fade(UIElement target, double to, int ms)
        {
            var anim = new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms));
            target.BeginAnimation(OpacityProperty, anim);
        }
    }
}
