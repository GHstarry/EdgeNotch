using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using EdgeNotch.Models;
using EdgeNotch.Services;
using Forms = System.Windows.Forms;

namespace EdgeNotch.Settings
{
    public partial class SettingsWindow : Window
    {
        private readonly SettingsService _service;
        private readonly Action _onApply;
        /// <summary>
        /// Starts true, before the constructor body runs. Setting a Slider's Minimum in XAML
        /// coerces its Value and raises ValueChanged mid-parse, when the controls and timers the
        /// handlers reach for don't exist yet -- which throws straight out of InitializeComponent.
        /// </summary>
        private bool _loading = true;

        /// <summary>One row in the "show the dock on" list.</summary>
        private sealed class MonitorChoice
        {
            public int Index { get; init; }
            public string Label { get; init; } = "";
            public bool Selected { get; set; }
        }

        /// <summary>Indexed by AppTheme, so the order has to match the enum.</summary>
        private static readonly string[] ThemeLabels =
            { "Dark (glass)", "OLED black", "Light", "Slate", "Dusk", "Sepia", "Transparent" };

        /// <summary>null while the theme's own accent is in use.</summary>
        private string? _accentHex;

        /// <summary>Indexed by NotchExpandTrigger, so the order has to match the enum.</summary>
        private static readonly string[] TriggerLabels =
            { "Hover over it", "Click it", "Hover, or click to keep it open" };

        private readonly List<MonitorChoice> _dockMonitors = new();
        private readonly List<MonitorChoice> _pinMonitors = new();
        private readonly List<MonitorChoice> _widgetPillMonitors = new();
        private readonly List<MonitorChoice> _trayPillMonitors = new();

        private readonly DispatcherTimer _applyDebounce =
            new() { Interval = TimeSpan.FromMilliseconds(120) };
        private readonly DispatcherTimer _saveDebounce =
            new() { Interval = TimeSpan.FromMilliseconds(700) };

        public SettingsWindow(SettingsService service, Action onApply)
        {
            _service = service;
            _onApply = onApply;
            InitializeComponent();

            _applyDebounce.Tick += (_, _) => ApplyNow();
            _saveDebounce.Tick += (_, _) => SaveNow();

            LoadFromSettings();
        }

        private void LoadFromSettings()
        {
            _loading = true;
            var s = _service.Settings;

            ChkStartup.IsChecked = s.RunAtStartup;
            ChkShowNotch.IsChecked = s.ShowNotch;
            Chk24h.IsChecked = s.Use24HourClock;

            CmbTheme.Items.Clear();
            foreach (var label in ThemeLabels) CmbTheme.Items.Add(label);
            CmbTheme.SelectedIndex = Math.Clamp((int)s.Theme, 0, ThemeLabels.Length - 1);
            _accentHex = s.AccentColor;
            ShowAccent();

            ChkMedia.IsChecked = s.ModuleMedia;
            ChkCollapsedMedia.IsChecked = s.CollapsedMedia;
            TxtCollapsedMediaWidth.Text = ((int)s.NotchCollapsedMediaWidth).ToString();
            ChkClock.IsChecked = s.ModuleClock;
            ChkWidgets.IsChecked = s.ModuleWidgets;
            ChkFileShelf.IsChecked = s.ModuleFileShelf;
            TxtShelfMax.Text = s.FileShelfMax.ToString();

            CmbMonitor.Items.Clear();
            var screens = Forms.Screen.AllScreens;
            for (int i = 0; i < screens.Length; i++)
            {
                var b = screens[i].Bounds;
                var primary = screens[i].Primary ? " (primary)" : "";
                CmbMonitor.Items.Add($"Monitor {i + 1}: {b.Width}x{b.Height}{primary}");
            }
            CmbMonitor.SelectedIndex = Math.Clamp(s.NotchMonitorIndex, 0, Math.Max(0, screens.Length - 1));

            CmbNotchTrigger.Items.Clear();
            foreach (var label in TriggerLabels) CmbNotchTrigger.Items.Add(label);
            CmbNotchTrigger.SelectedIndex = Math.Clamp((int)s.NotchExpandTrigger, 0, TriggerLabels.Length - 1);
            SldCollapsedHeight.Value = Math.Clamp(s.NotchCollapsedHeight, 4, 48);

            // An empty DockMonitors is how older settings are carried forward.
            var selected = s.DockMonitors.Count > 0
                ? new HashSet<int>(s.DockMonitors)
                : new HashSet<int> { s.DockMonitorIndex };

            _dockMonitors.Clear();
            for (int i = 0; i < screens.Length; i++)
            {
                var b = screens[i].Bounds;
                var primary = screens[i].Primary ? " (primary)" : "";
                _dockMonitors.Add(new MonitorChoice
                {
                    Index = i,
                    Label = $"Monitor {i + 1}: {b.Width}x{b.Height}{primary}",
                    Selected = selected.Contains(i)
                });
            }
            LstDockMonitors.ItemsSource = _dockMonitors;
            ChkDockPerMonitorApps.IsChecked = s.DockOnlyThisMonitorApps;

            // null means never configured, so start with every monitor ticked.
            var pinOn = s.DockPinnedAppMonitors;
            _pinMonitors.Clear();
            for (int i = 0; i < screens.Length; i++)
            {
                _pinMonitors.Add(new MonitorChoice
                {
                    Index = i,
                    Label = _dockMonitors[i].Label,
                    Selected = pinOn == null || pinOn.Contains(i)
                });
            }
            LstPinMonitors.ItemsSource = _pinMonitors;

            BuildMonitorChoices(_widgetPillMonitors, s.DockWidgetPillMonitors, screens.Length);
            LstWidgetPillMonitors.ItemsSource = _widgetPillMonitors;

            BuildMonitorChoices(_trayPillMonitors, s.DockTrayPillMonitors, screens.Length);
            LstTrayPillMonitors.ItemsSource = _trayPillMonitors;

            ChkShowDock.IsChecked = s.ShowDock;
            ChkDockAutoHide.IsChecked = s.DockAutoHideRealTaskbar;
            ChkDockHideOnReveal.IsChecked = s.DockHideWhenTaskbarVisible;
            ChkDockPins.IsChecked = s.DockShowPinnedApps;
            ChkDockRunning.IsChecked = s.DockShowRunningWindows;
            ChkDockMonitor.IsChecked = s.DockModuleSystemMonitor;
            ChkDockWeather.IsChecked = s.DockModuleWeather;


            CmbTaskbarMode.Items.Clear();
            foreach (var mode in Enum.GetNames(typeof(TaskbarMode)))
                CmbTaskbarMode.Items.Add(mode);
            CmbTaskbarMode.SelectedIndex = (int)s.TaskbarMode;

            SldA.Value = s.TintA;
            SldR.Value = s.TintR;
            SldG.Value = s.TintG;
            SldB.Value = s.TintB;

            _loading = false;
            UpdatePreview();
        }

        /// <summary>null means never configured, so every monitor starts ticked.</summary>
        private void BuildMonitorChoices(List<MonitorChoice> target, List<int>? selected, int count)
        {
            target.Clear();
            for (int i = 0; i < count; i++)
            {
                target.Add(new MonitorChoice
                {
                    Index = i,
                    Label = _dockMonitors[i].Label,
                    Selected = selected == null || selected.Contains(i)
                });
            }
        }

        private void Tint_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            UpdatePreview();
            QueueChange();
        }

        /// <summary>Every control routes here; the work is debounced rather than run per keystroke.</summary>
        private void Setting_Changed(object sender, RoutedEventArgs e) => QueueChange();

        private void QueueChange()
        {
            if (_loading) return;

            // Applying is cheap but not free -- dragging a slider would otherwise rebuild the
            // dock on every frame -- and the settings file shouldn't be rewritten that often.
            _applyDebounce.Stop();
            _applyDebounce.Start();
            _saveDebounce.Stop();
            _saveDebounce.Start();
        }

        private void ApplyNow()
        {
            _applyDebounce.Stop();
            WriteToSettings();
            _onApply();
        }

        private void SaveNow()
        {
            _saveDebounce.Stop();
            WriteToSettings();
            _service.Save();
        }

        private void UpdatePreview()
        {
            if (_loading) return;
            PreviewBrush.Color = Color.FromArgb(
                (byte)SldA.Value, (byte)SldR.Value, (byte)SldG.Value, (byte)SldB.Value);
        }

        private void WriteToSettings()
        {
            var s = _service.Settings;
            s.RunAtStartup = ChkStartup.IsChecked == true;
            s.ShowNotch = ChkShowNotch.IsChecked == true;
            s.Use24HourClock = Chk24h.IsChecked == true;
            s.Theme = (AppTheme)Math.Max(0, CmbTheme.SelectedIndex);
            s.AccentColor = _accentHex;

            s.ModuleMedia = ChkMedia.IsChecked == true;
            s.CollapsedMedia = ChkCollapsedMedia.IsChecked == true;
            if (int.TryParse(TxtCollapsedMediaWidth.Text, out var cmw))
                s.NotchCollapsedMediaWidth = Math.Clamp(cmw, 120, 600);
            s.ModuleClock = ChkClock.IsChecked == true;
            s.ModuleWidgets = ChkWidgets.IsChecked == true;
            s.ModuleFileShelf = ChkFileShelf.IsChecked == true;
            if (int.TryParse(TxtShelfMax.Text, out var shelfMax)) s.FileShelfMax = Math.Clamp(shelfMax, 1, 100);

            s.NotchMonitorIndex = Math.Max(0, CmbMonitor.SelectedIndex);
            s.NotchExpandTrigger = (NotchExpandTrigger)Math.Max(0, CmbNotchTrigger.SelectedIndex);
            s.NotchCollapsedHeight = SldCollapsedHeight.Value;

            s.ShowDock = ChkShowDock.IsChecked == true;
            s.DockAutoHideRealTaskbar = ChkDockAutoHide.IsChecked == true;
            s.DockHideWhenTaskbarVisible = ChkDockHideOnReveal.IsChecked == true;
            s.DockShowPinnedApps = ChkDockPins.IsChecked == true;
            s.DockShowRunningWindows = ChkDockRunning.IsChecked == true;
            s.DockModuleSystemMonitor = ChkDockMonitor.IsChecked == true;
            s.DockModuleWeather = ChkDockWeather.IsChecked == true;
            s.DockMonitors = _dockMonitors.Where(m => m.Selected).Select(m => m.Index).ToList();
            // Keep at least one dock rather than silently leaving the user with none.
            if (s.DockMonitors.Count == 0) s.DockMonitors.Add(Math.Clamp(s.DockMonitorIndex, 0, int.MaxValue));
            s.DockMonitorIndex = s.DockMonitors[0];
            s.DockOnlyThisMonitorApps = ChkDockPerMonitorApps.IsChecked == true;
            // Always write an explicit list once the user has seen this control, so
            // "none ticked" stays distinct from "never configured".
            s.DockPinnedAppMonitors = _pinMonitors.Where(m => m.Selected).Select(m => m.Index).ToList();
            s.DockWidgetPillMonitors = _widgetPillMonitors.Where(m => m.Selected).Select(m => m.Index).ToList();
            s.DockTrayPillMonitors = _trayPillMonitors.Where(m => m.Selected).Select(m => m.Index).ToList();

            s.TaskbarMode = (TaskbarMode)Math.Max(0, CmbTaskbarMode.SelectedIndex);
            s.TintA = (byte)SldA.Value;
            s.TintR = (byte)SldR.Value;
            s.TintG = (byte)SldG.Value;
            s.TintB = (byte)SldB.Value;
        }

        /// <summary>Puts a notch that's been dragged somewhere awkward back on the top edge.</summary>
        private void ResetNotchPosition_Click(object sender, RoutedEventArgs e)
        {
            var s = _service.Settings;
            s.NotchDocked = true;
            s.NotchCenterX = null;
            s.NotchTop = null;
            SaveNow();
            ApplyNow();
        }

        // ---- Pages ----

        private void Nav_Checked(object sender, RoutedEventArgs e)
        {
            // The pages share a cell and are swapped by visibility, so switching costs nothing
            // and each one keeps its scroll position and control state.
            if (PageGeneral == null) return;   // fires once during parse, before the pages exist
            var which = (sender as FrameworkElement)?.Tag as string;

            PageGeneral.Visibility = Vis(which == "General");
            PageNotch.Visibility = Vis(which == "Notch");
            PageDock.Visibility = Vis(which == "Dock");
            PageAppearance.Visibility = Vis(which == "Appearance");
        }

        private static Visibility Vis(bool on) => on ? Visibility.Visible : Visibility.Collapsed;

        // ---- Accent ----

        private void AccentSwatch_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.Tag is not string hex) return;
            _accentHex = hex;
            ShowAccent();
            QueueChange();
        }

        private void AccentReset_Click(object sender, RoutedEventArgs e)
        {
            _accentHex = null;
            ShowAccent();
            QueueChange();
        }

        private void Accent_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_loading || _syncingAccent) return;
            _accentHex = $"#FF{(byte)SldAccentR.Value:X2}{(byte)SldAccentG.Value:X2}{(byte)SldAccentB.Value:X2}";
            ShowAccent(moveSliders: false);
            QueueChange();
        }

        private bool _syncingAccent;

        /// <summary>
        /// Mirrors the current accent into the swatch, the hex label and the three sliders.
        /// Skips the sliders when the change came from them, so dragging one doesn't fight
        /// the value being written back underneath it.
        /// </summary>
        private void ShowAccent(bool moveSliders = true)
        {
            var hex = _accentHex;
            Color c;

            if (string.IsNullOrWhiteSpace(hex))
            {
                // Showing the live theme accent, whatever the current theme makes it.
                c = (TryFindResource("Accent") as SolidColorBrush)?.Color ?? Colors.DodgerBlue;
                TxtAccentHex.Text = "theme default";
            }
            else
            {
                try { c = (Color)ColorConverter.ConvertFromString(hex); }
                catch { return; }
                TxtAccentHex.Text = hex;
            }

            AccentPreview.Color = c;

            if (!moveSliders) return;
            _syncingAccent = true;
            SldAccentR.Value = c.R;
            SldAccentG.Value = c.G;
            SldAccentB.Value = c.B;
            _syncingAccent = false;
        }

        private void Close_Click(object sender, RoutedEventArgs e) => Close();

        /// <summary>Flush anything still sitting in the debounce so closing can't lose a change.</summary>
        protected override void OnClosed(EventArgs e)
        {
            if (_applyDebounce.IsEnabled) ApplyNow();
            if (_saveDebounce.IsEnabled) SaveNow();
            _applyDebounce.Stop();
            _saveDebounce.Stop();
            base.OnClosed(e);
        }

        /// <summary>Un-hides the Windows taskbar and turns the auto-hide option off, so it stays back.</summary>
        private void RestoreTaskbar_Click(object sender, RoutedEventArgs e)
        {
            TaskbarAutoHideService.ForceShowTaskbar();
            ChkDockAutoHide.IsChecked = false; // this alone now applies via Setting_Changed
            SaveNow();
            ApplyNow();
        }
    }
}
