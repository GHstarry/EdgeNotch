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

        /// <summary>A drag is hovering the notch, so nothing may collapse under it.</summary>
        private bool _dragOver;

        /// <summary>A press has landed on bare island; it becomes a click or a move on release.</summary>
        private bool _pressPending;
        private bool _movingWindow;
        private NativeMethods.POINT _grabCursor;
        private int _grabCenterX, _grabTop;

        /// <summary>How close to the top edge the island has to get before it merges into it.</summary>
        private const int DockSnapPx = 28;

        /// <summary>And to the monitor's midline before it lines up with it.</summary>
        private const int CenterSnapPx = 48;

        /// <summary>Below this the collapsed sliver is too short for the clock, so it's hidden.</summary>
        private const double MinContentHeight = 24;

        /// <summary>Chip row plus its top margin, added to the expanded height when the shelf is on.</summary>
        private const double ShelfRowHeight = 52;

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

            // Bubbling, not Preview: buttons, sliders and shelf chips mark the event handled,
            // so pressing Play neither collapses the notch nor starts dragging it around.
            Island.MouseLeftButtonDown += Island_MouseDown;
            Island.MouseMove += Island_MouseMove;
            Island.MouseLeftButtonUp += Island_MouseUp;
            Island.LostMouseCapture += (_, _) => EndPress();
            ApplyTrigger();

            // The closed pill changes width when a track starts or stops, so follow it.
            _vm.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName != nameof(NotchViewModel.ShowCollapsedMedia) || _expanded) return;
                Animate(Island, WidthProperty, CollapsedWidth, 200);
                Animate(Island, HeightProperty, CollapsedHeight, 200);
                UpdateCollapsedContent();
            };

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
            Height = IslandTopInWindow + ExpandedHeight + ShadowPad;

            Island.Margin = new Thickness(0, IslandTopInWindow, 0, 0);

            // Merged into the edge, square off the top corners so the notch looks cut out of
            // the screen; floating, it goes back to being a free-standing pill.
            Island.CornerRadius = _settings.NotchDocked
                ? new CornerRadius(0, 0, 20, 20)
                : new CornerRadius(20);

            if (!_expanded) SetIslandSize(CollapsedWidth, CollapsedHeight);
        }

        /// <summary>
        /// Gap above the island inside the window. Docked there is none -- the shadow just
        /// falls off the top of the screen -- but a floating notch needs room to cast one.
        /// </summary>
        private double IslandTopInWindow => _settings.NotchDocked ? 0 : ShadowPad;

        private double CollapsedHeight => Math.Max(4, _vm.ShowCollapsedMedia
            ? Math.Max(_settings.NotchCollapsedHeight, _settings.NotchCollapsedMediaHeight)
            : _settings.NotchCollapsedHeight);

        /// <summary>Wider while the closed pill is showing a track, since a title needs the room.</summary>
        private double CollapsedWidth => _vm.ShowCollapsedMedia
            ? Math.Max(_settings.NotchCollapsedWidth, _settings.NotchCollapsedMediaWidth)
            : _settings.NotchCollapsedWidth;

        /// <summary>The shelf needs a row of its own; without it the island stays as configured.</summary>
        private double ExpandedHeight =>
            _settings.NotchExpandedHeight + (_settings.ModuleFileShelf ? ShelfRowHeight : 0);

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
            _vm.ShelfDialogOwner = helper.Handle;
        }

        private void OnLoaded(object? sender, RoutedEventArgs e)
        {
            PositionWindow();
            _topmostTimer.Start();
        }

        /// <summary>Puts the notch back where the settings say it belongs.</summary>
        private void PositionWindow()
        {
            try
            {
                var screens = Forms.Screen.AllScreens;
                int idx = Math.Clamp(_settings.NotchMonitorIndex, 0, screens.Length - 1);
                var bounds = screens[idx].Bounds; // device pixels

                int centerX = _settings.NotchCenterX ?? (bounds.Left + bounds.Width / 2);
                int top = _settings.NotchDocked ? bounds.Top : (_settings.NotchTop ?? bounds.Top);

                // A saved position left over from another monitor would drag the notch straight
                // back there and make the Settings monitor box look broken, so start over.
                if (!bounds.Contains(centerX, top))
                {
                    centerX = bounds.Left + bounds.Width / 2;
                    top = bounds.Top;
                }

                // No snapping on a restore: the saved state already says whether it's docked.
                PlaceIsland(centerX, top, snap: false, show: true);
            }
            catch { /* positioning is best-effort */ }
        }

        /// <summary>
        /// Moves the window so the island's centre-top lands on (centerX, top) in screen pixels.
        /// With <paramref name="snap"/> set it first pulls the island onto the top edge, or onto
        /// the horizontal centre, when it comes close -- which is what makes a drag feel like it
        /// clicks into place.
        /// </summary>
        private void PlaceIsland(int centerX, int top, bool snap, bool show)
        {
            var screens = Forms.Screen.AllScreens;
            if (screens.Length == 0) return;

            // Follow the island onto whichever monitor it is over, so dragging across a seam
            // just works and the Settings monitor box keeps up.
            int idx = ScreenIndexAt(centerX, top, screens);
            var bounds = screens[idx].Bounds;
            double scale = ScaleFor(centerX, top);

            bool docked = _settings.NotchDocked;
            if (snap)
            {
                docked = top <= bounds.Top + DockSnapPx;
                if (Math.Abs(centerX - (bounds.Left + bounds.Width / 2)) <= CenterSnapPx)
                    centerX = bounds.Left + bounds.Width / 2;
            }

            if (docked) top = bounds.Top;

            // Re-laying out first matters: docking changes the gap above the island, and the
            // window top is derived from that gap below.
            if (docked != _settings.NotchDocked)
            {
                _settings.NotchDocked = docked;
                ApplySizing();
                UpdateLayout();
            }

            int halfW = (int)Math.Round(ActualWidth * scale / 2.0);
            int islandHalf = (int)Math.Round(_settings.NotchExpandedWidth * scale / 2.0);
            int expandedH = (int)Math.Round(ExpandedHeight * scale);

            // Keep the whole island reachable, including the panel it opens into.
            centerX = Math.Clamp(centerX, bounds.Left + islandHalf, bounds.Right - islandHalf);
            if (!docked)
                top = Math.Clamp(top, bounds.Top, Math.Max(bounds.Top, bounds.Bottom - expandedH));

            int left = centerX - halfW;
            int winTop = top - (int)Math.Round(IslandTopInWindow * scale);

            _settings.NotchMonitorIndex = idx;
            _settings.NotchCenterX = centerX;
            if (!docked) _settings.NotchTop = top;

            uint flags = NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE;
            if (show) flags |= NativeMethods.SWP_SHOWWINDOW;

            var helper = new WindowInteropHelper(this);
            NativeMethods.SetWindowPos(helper.Handle, NativeMethods.HWND_TOPMOST,
                left, winTop, 0, 0, flags);
        }

        private static int ScreenIndexAt(int x, int y, Forms.Screen[] screens)
        {
            for (int i = 0; i < screens.Length; i++)
                if (screens[i].Bounds.Contains(x, y)) return i;

            // Off every monitor mid-drag: fall back to the nearest by centre distance.
            int best = 0;
            long bestDist = long.MaxValue;
            for (int i = 0; i < screens.Length; i++)
            {
                var b = screens[i].Bounds;
                long dx = x - (b.Left + b.Width / 2);
                long dy = y - (b.Top + b.Height / 2);
                long d = dx * dx + dy * dy;
                if (d < bestDist) { bestDist = d; best = i; }
            }
            return best;
        }

        /// <summary>
        /// DPI of the monitor the notch is heading for, not the one the window currently
        /// occupies -- they differ on the first pass of a move to a differently scaled screen.
        /// </summary>
        private static double ScaleFor(int x, int y)
        {
            try
            {
                var hmon = NativeMethods.MonitorFromPoint(new NativeMethods.POINT { X = x, Y = y },
                    NativeMethods.MONITOR_DEFAULTTONEAREST);
                if (hmon != IntPtr.Zero &&
                    NativeMethods.GetDpiForMonitor(hmon, NativeMethods.MONITOR_DPI_TYPE.MDT_EFFECTIVE_DPI,
                        out uint dpiX, out _) == 0)
                {
                    return dpiX / 96.0;
                }
            }
            catch { }
            return 1.0;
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

        // ---- Moving the notch ----

        /// <summary>
        /// Takes the grab, but commits to nothing: whether this turns out to be a click or a
        /// drag isn't known until the mouse either moves or comes back up.
        /// </summary>
        private void Island_MouseDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (!NativeMethods.GetCursorPos(out _grabCursor)) return;

            var helper = new WindowInteropHelper(this);
            if (helper.Handle == IntPtr.Zero ||
                !NativeMethods.GetWindowRect(helper.Handle, out var rc)) return;

            double scale = ScaleFor(_grabCursor.X, _grabCursor.Y);
            _grabCenterX = rc.Left + (rc.Right - rc.Left) / 2;
            _grabTop = rc.Top + (int)Math.Round(IslandTopInWindow * scale);

            _pressPending = true;
            _movingWindow = false;
            Island.CaptureMouse();
        }

        private void Island_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
        {
            if (!_pressPending) return;
            if (e.LeftButton != System.Windows.Input.MouseButtonState.Pressed) { EndPress(); return; }
            if (!NativeMethods.GetCursorPos(out var now)) return;

            int dx = now.X - _grabCursor.X;
            int dy = now.Y - _grabCursor.Y;
            if (!_movingWindow && Math.Abs(dx) < DragThreshold && Math.Abs(dy) < DragThreshold) return;

            // Screen coordinates throughout, read straight from the cursor, so the window
            // moving out from under the pointer can't feed back into the next delta.
            _movingWindow = true;
            PlaceIsland(_grabCenterX + dx, _grabTop + dy, snap: true, show: false);
        }

        private void Island_MouseUp(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            bool moved = _movingWindow;
            bool pressed = _pressPending;
            EndPress();
            if (!pressed) return;

            if (moved) { PositionChanged?.Invoke(this, EventArgs.Empty); _collapseTimer.Start(); }
            else ToggleFromClick();
        }

        private void EndPress()
        {
            if (!_pressPending) return;
            _pressPending = false;
            _movingWindow = false;
            if (Island.IsMouseCaptured) Island.ReleaseMouseCapture();
        }

        /// <summary>Raised once a move settles, so the new position gets written to disk.</summary>
        public event EventHandler? PositionChanged;

        /// <summary>
        /// Click to drop the notch down, click again to put it back. In HoverOrClick the click
        /// pins it instead, so it survives the mouse wandering off.
        /// </summary>
        private void ToggleFromClick()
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
            _vm.RefreshShelf();

            Animate(Island, WidthProperty, _settings.NotchExpandedWidth, 220);
            Animate(Island, HeightProperty, ExpandedHeight, 220);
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

            Animate(Island, WidthProperty, CollapsedWidth, 200);
            Animate(Island, HeightProperty, CollapsedHeight, 200);
            Fade(ExpandedPanel, 0, 120);
            Fade(CollapsedPanel, 1, 180);
        }

        private void EvaluateCollapse()
        {
            bool keepOpen = _pinnedOpen
                            || _movingWindow
                            || _dragOver
                            || Island.IsMouseOver;
            if (keepOpen) return;
            _collapseTimer.Stop();
            Collapse();
        }

        // ---- File shelf ----

        /// <summary>
        /// Dragging files onto the collapsed notch opens it, so the shelf is a real target
        /// rather than a sliver you have to hit exactly.
        /// </summary>
        private void Island_DragEnter(object sender, DragEventArgs e)
        {
            if (!_settings.ModuleFileShelf || !HasFiles(e)) { e.Effects = DragDropEffects.None; return; }

            _dragOver = true;
            _collapseTimer.Stop();
            Expand();
            DropOverlay.Visibility = Visibility.Visible;
            e.Effects = DragDropEffects.Copy;
            e.Handled = true;
        }

        private void Island_DragOver(object sender, DragEventArgs e)
        {
            bool ok = _settings.ModuleFileShelf && HasFiles(e);
            e.Effects = ok ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        }

        private void Island_DragLeave(object sender, DragEventArgs e)
        {
            EndDragOver();
            _collapseTimer.Start();
        }

        private void Island_Drop(object sender, DragEventArgs e)
        {
            EndDragOver();
            e.Handled = true;

            if (!_settings.ModuleFileShelf) return;
            if (e.Data.GetData(DataFormats.FileDrop) is not string[] paths || paths.Length == 0) return;

            _vm.AddToShelf(paths);

            // Hold it open so the user can see where the files landed, rather than having it
            // shut the moment the drag ends and the cursor is no longer "over" anything.
            _pinnedOpen = _settings.NotchExpandTrigger != NotchExpandTrigger.Hover;
            if (!_pinnedOpen) _collapseTimer.Start();
        }

        private void EndDragOver()
        {
            _dragOver = false;
            DropOverlay.Visibility = Visibility.Collapsed;
        }

        private static bool HasFiles(DragEventArgs e) => e.Data.GetDataPresent(DataFormats.FileDrop);

        /// <summary>Click a chip to open the file in whatever owns it.</summary>
        private void Shelf_ItemClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (_suppressChipClick) { _suppressChipClick = false; return; }
            if (IsWithinButton(e.OriginalSource as DependencyObject)) return;
            if (ItemOf(sender) is { } item) _vm.OpenShelfItemCommand.Execute(item);
            e.Handled = true;
        }

        private Point _chipDragStart;
        private ShelfItem? _chipDragItem;
        private bool _suppressChipClick;

        private void Shelf_ItemMouseDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            // The chip's own buttons need this press, and so does its context menu.
            if (IsWithinButton(e.OriginalSource as DependencyObject)) return;

            _chipDragStart = e.GetPosition(this);
            _chipDragItem = ItemOf(sender);

            // Swallowed here so the press doesn't bubble on to Island_Click and shut the notch.
            e.Handled = true;
        }

        /// <summary>
        /// Drags the file back out to Explorer, a mail compose window, anywhere that takes a
        /// file -- which is the other half of a shelf being useful.
        /// </summary>
        private void Shelf_ItemMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
        {
            if (_chipDragItem == null) return;
            if (e.LeftButton != System.Windows.Input.MouseButtonState.Pressed) { _chipDragItem = null; return; }

            var now = e.GetPosition(this);
            if (Math.Abs(now.X - _chipDragStart.X) < DragThreshold &&
                Math.Abs(now.Y - _chipDragStart.Y) < DragThreshold) return;

            var item = _chipDragItem;
            _chipDragItem = null;
            _suppressChipClick = true;

            try
            {
                var data = new DataObject(DataFormats.FileDrop, new[] { item.Path });
                // Modal: nothing else runs on this thread until the drop finishes, so pin the
                // notch open first or it collapses out from under the drag.
                bool wasPinned = _pinnedOpen;
                _pinnedOpen = true;
                try
                {
                    DragDrop.DoDragDrop((DependencyObject)sender, data,
                        DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link);
                }
                finally
                {
                    _pinnedOpen = wasPinned;
                }

                // A Move drop takes the file with it, leaving a chip pointing at nothing.
                _vm.RefreshShelf();
            }
            catch { /* a failed drag should never take the notch down */ }

            if (!_pinnedOpen) _collapseTimer.Start();
        }

        private const double DragThreshold = 5;

        private static ShelfItem? ItemOf(object sender) => (sender as FrameworkElement)?.DataContext as ShelfItem;

        /// <summary>True when the event came from one of the chip's own action buttons.</summary>
        private static bool IsWithinButton(DependencyObject? source)
        {
            while (source != null)
            {
                if (source is System.Windows.Controls.Primitives.ButtonBase) return true;
                source = System.Windows.Media.VisualTreeHelper.GetParent(source)
                         ?? (source as FrameworkElement)?.Parent;
            }
            return false;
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
