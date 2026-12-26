using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using EdgeNotch.Dock;
using EdgeNotch.Models;
using EdgeNotch.Notch;
using EdgeNotch.Services;
using EdgeNotch.Settings;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace EdgeNotch
{
    public partial class App : Application
    {
        private SingleInstance? _single;
        private SettingsService _settingsService = null!;

        private MediaService _media = null!;
        private AudioService _audio = null!;
        private BrightnessService _brightness = null!;
        private FileShelfService _shelf = null!;
        private TaskbarStyler _taskbar = null!;
        private TaskbarAutoHideService _autoHide = null!;
        private ShellCommandService _shell = null!;
        private PinnedAppsService _pinned = null!;
        private WindowListService _windows = null!;
        private InputLanguageService _language = null!;
        private NetworkStatusService _network = null!;
        private SystemMonitorService _monitor = null!;
        private WeatherService _weather = null!;
        private IconService _icons = null!;
        private TrayIconService _tray = null!;

        private NotchViewModel _notchVm = null!;
        private NotchWindow? _notch;

        /// <summary>One dock (and view model) per selected monitor.</summary>
        private readonly List<DockWindow> _docks = new();
        private readonly List<DockViewModel> _dockVms = new();
        private SettingsWindow? _settingsWindow;

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            _single = new SingleInstance("EdgeNotch.SingleInstance.v1");
            if (!_single.IsFirstInstance)
            {
                Shutdown();
                return;
            }

            DispatcherUnhandledException += (_, args) =>
            {
                // Keep the tray app alive on a non-fatal UI glitch rather than crashing out.
                args.Handled = true;
            };

            _settingsService = new SettingsService();
            _settingsService.Load();
            _settingsService.ApplyAutostart();
            var s = _settingsService.Settings;

            // Before any window exists, so nothing is ever painted in the wrong palette.
            ApplyTheme(s);

            // If a previous run died with the taskbar auto-hidden, put it back before anything else.
            _autoHide = new TaskbarAutoHideService();
            _autoHide.RecoverIfStranded();
            SystemEvents.SessionEnding += (_, _) => _autoHide.Restore(_docks.Count > 0 ? _docks[0].Handle : IntPtr.Zero);

            _media = new MediaService();
            _audio = new AudioService();
            _brightness = new BrightnessService();
            _shelf = new FileShelfService();
            _taskbar = new TaskbarStyler(s);
            _shell = new ShellCommandService();
            _pinned = new PinnedAppsService();
            _windows = new WindowListService();
            _language = new InputLanguageService();
            _network = new NetworkStatusService();
            _monitor = new SystemMonitorService();
            _weather = new WeatherService();
            _icons = new IconService();
            _tray = new TrayIconService();

            _notchVm = new NotchViewModel(s, _media, _audio, _brightness, _shelf, _icons);
            _notchVm.TimerElapsed += (_, _) => _tray.ShowBalloon("EdgeNotch", "Timer finished.");

            _tray.OpenSettings += (_, _) => ShowSettings();
            _tray.ToggleNotch += (_, _) => ToggleNotch();
            _tray.ToggleDock += (_, _) => ToggleDock();
            _tray.ExitRequested += (_, _) => Shutdown();

            // Start backends.
            _audio.Start();
            _taskbar.Start();
            _pinned.Start();
            _windows.Start();
            _language.Start();
            _network.Start();
            _monitor.Start();
            _weather.SetEnabled(s.DockModuleWeather);
            _ = _media.InitializeAsync();
            _notchVm.Start();

            if (s.ShowNotch) ShowNotch();
            if (s.ShowDock) ShowDock();
        }

        private void ShowNotch()
        {
            if (_notch == null)
            {
                _notch = new NotchWindow(_notchVm, _settingsService.Settings);
                // Dragging the notch writes straight into the live settings object; this is
                // what gets the new position onto disk once the drag settles.
                _notch.PositionChanged += (_, _) => _settingsService.Save();
            }
            _notch.Show();
        }

        private void HideNotch() => _notch?.Hide();

        private void ToggleNotch()
        {
            var s = _settingsService.Settings;
            s.ShowNotch = !(_notch?.IsVisible ?? false);
            if (s.ShowNotch) ShowNotch(); else HideNotch();
            _settingsService.Save();
        }

        /// <summary>Monitor indices that should have a dock, filtered to ones that exist.</summary>
        private List<int> TargetMonitors()
        {
            var s = _settingsService.Settings;
            int count = Forms.Screen.AllScreens.Length;

            // An empty list is how pre-multi-monitor settings are carried forward.
            var wanted = s.DockMonitors.Count > 0 ? s.DockMonitors : new List<int> { s.DockMonitorIndex };
            return wanted.Where(i => i >= 0 && i < count).Distinct().OrderBy(i => i).ToList();
        }

        private void ShowDock()
        {
            var s = _settingsService.Settings;
            var wanted = TargetMonitors();

            // Rebuild only when the monitor set actually changed; otherwise a settings Apply
            // would tear down docks mid-use and lose their drag state.
            if (_docks.Count != wanted.Count || !_docks.Select(d => d.MonitorIndex).SequenceEqual(wanted))
            {
                DestroyDocks();
                foreach (int index in wanted)
                {
                    var vm = new DockViewModel(s, _audio, _shell, _pinned, _windows,
                                               _language, _network, _monitor, _weather,
                                               _icons, index);
                    vm.OrderChanged += (_, _) => _settingsService.Save();
                    vm.Start();

                    var dock = new DockWindow(vm, s, index);
                    _dockVms.Add(vm);
                    _docks.Add(dock);
                }
            }

            foreach (var dock in _docks) dock.Show();

            // The appbar state is global, so any one dock's handle will do.
            var handle = _docks.Count > 0 ? _docks[0].Handle : IntPtr.Zero;
            if (s.DockAutoHideRealTaskbar) _autoHide.Enable(handle);
            else _autoHide.Restore(handle);
        }

        private void HideDock()
        {
            _autoHide.Restore(_docks.Count > 0 ? _docks[0].Handle : IntPtr.Zero);
            foreach (var dock in _docks) dock.Hide();
        }

        private void DestroyDocks()
        {
            foreach (var dock in _docks)
            {
                try { dock.Shutdown(); dock.Close(); } catch { }
            }
            foreach (var vm in _dockVms)
            {
                try { vm.Dispose(); } catch { }
            }
            _docks.Clear();
            _dockVms.Clear();
        }

        private void ToggleDock()
        {
            var s = _settingsService.Settings;
            s.ShowDock = !_docks.Any(d => d.IsVisible);
            if (s.ShowDock) ShowDock(); else HideDock();
            _settingsService.Save();
        }

        private void ShowSettings()
        {
            if (_settingsWindow is { IsLoaded: true })
            {
                _settingsWindow.Activate();
                return;
            }

            _settingsWindow = new SettingsWindow(_settingsService, ApplySettings);
            _settingsWindow.Closed += (_, _) => _settingsWindow = null;
            _settingsWindow.Show();
            _settingsWindow.Activate();
        }

        /// <summary>
        /// Swaps the palette the whole app draws with. Every themed value is reached through
        /// DynamicResource, so replacing the dictionary repaints the open windows in place --
        /// no rebuilding, and the notch doesn't blink or lose its position.
        /// </summary>
        private void ApplyTheme(AppSettings s)
        {
            var uri = new Uri($"Themes/{s.Theme}.xaml", UriKind.Relative);
            var dicts = Resources.MergedDictionaries;
            try
            {
                var loaded = (ResourceDictionary)LoadComponent(uri);
                if (dicts.Count > 0) dicts[0] = loaded; else dicts.Add(loaded);
            }
            catch { /* a missing theme file shouldn't take the app down; keep the current one */ }

            ApplyAccent(s.AccentColor);
        }

        /// <summary>
        /// Paints the user's accent over the theme's own. Safe to do in place because the theme
        /// dictionary is reloaded from disk on every ApplyTheme, so this never compounds.
        /// </summary>
        private void ApplyAccent(string? hex)
        {
            if (string.IsNullOrWhiteSpace(hex)) return;      // the theme's accent stands
            if (Resources.MergedDictionaries.Count == 0) return;

            try
            {
                var c = (Color)ColorConverter.ConvertFromString(hex);
                var dict = Resources.MergedDictionaries[0];

                dict["Accent"] = Frozen(c);
                dict["DropBorder"] = Frozen(c);
                dict["DropFill"] = Frozen(Color.FromArgb(0x3D, c.R, c.G, c.B));
            }
            catch { /* a bad hex just leaves the theme's accent in place */ }
        }

        private static SolidColorBrush Frozen(Color c)
        {
            var b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }

        /// <summary>Called by the settings window after the user applies changes.</summary>
        private void ApplySettings()
        {
            var s = _settingsService.Settings;
            _settingsService.ApplyAutostart();
            ApplyTheme(s);
            _taskbar.UpdateSettings(s);

            if (s.ShowNotch) ShowNotch(); else HideNotch();
            _notch?.ApplySettings(s);

            foreach (var vm in _dockVms) vm.ApplySettings(s);
            foreach (var dock in _docks) dock.ApplySettings(s);
            // Visibility last: showing/hiding has to be the final word.
            if (s.ShowDock) ShowDock(); else HideDock();
        }

        protected override void OnExit(ExitEventArgs e)
        {
            try { _autoHide?.Restore(_docks.Count > 0 ? _docks[0].Handle : IntPtr.Zero); } catch { } // un-hide the real taskbar first
            try { _taskbar?.Dispose(); } catch { }   // restores the taskbar to Normal
            try { _tray?.Dispose(); } catch { }
            try { _media?.Dispose(); } catch { }
            try { _audio?.Dispose(); } catch { }
            try { DestroyDocks(); } catch { }
            try { _pinned?.Dispose(); } catch { }
            try { _windows?.Dispose(); } catch { }  // UnhookWinEvent
            try { _language?.Dispose(); } catch { }
            try { _network?.Dispose(); } catch { }
            try { _monitor?.Dispose(); } catch { }
            try { _weather?.Dispose(); } catch { }
            try { _icons?.Dispose(); } catch { }
            try { _notchVm?.Dispose(); } catch { }
            try { _single?.Dispose(); } catch { }
            base.OnExit(e);
        }
    }
}
