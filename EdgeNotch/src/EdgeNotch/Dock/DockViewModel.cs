using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Windows.Media;
using System.Windows.Threading;
using EdgeNotch.Common;
using EdgeNotch.Models;
using EdgeNotch.Services;
using Forms = System.Windows.Forms;

namespace EdgeNotch.Dock
{
    /// <summary>Bindable state for the dock's three pills.</summary>
    public sealed class DockViewModel : ObservableObject, IDisposable
    {
        private readonly BatteryService _battery;
        private readonly AudioService _audio;
        private readonly ShellCommandService _shell;
        private readonly PinnedAppsService _pinned;
        private readonly WindowListService _windows;
        private readonly InputLanguageService _language;
        private readonly NetworkStatusService _network;
        private readonly SystemMonitorService _monitor;
        private readonly WeatherService _weather;
        private readonly ClipboardHistoryService _clipboard;
        private readonly IconService _icons;
        private readonly DispatcherTimer _clock;
        /// <summary>FileSystemWatcher events arrive on a pool thread, so rebuilds marshal through this.</summary>
        private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;

        private AppSettings _settings;

        /// <summary>Which monitor this dock is on; drives per-monitor app filtering.</summary>
        public int MonitorIndex { get; }

        public DockViewModel(AppSettings settings, BatteryService battery, AudioService audio,
                             ShellCommandService shell, PinnedAppsService pinned,
                             WindowListService windows, InputLanguageService language,
                             NetworkStatusService network, SystemMonitorService monitor,
                             WeatherService weather, ClipboardHistoryService clipboard,
                             IconService icons, int monitorIndex)
        {
            MonitorIndex = monitorIndex;
            _settings = settings;
            _battery = battery;
            _audio = audio;
            _shell = shell;
            _pinned = pinned;
            _windows = windows;
            _language = language;
            _network = network;
            _monitor = monitor;
            _weather = weather;
            _clipboard = clipboard;
            _icons = icons;

            ToggleMuteCommand = new RelayCommand(() => _audio.ToggleMute());
            ActivateItemCommand = new RelayCommand(p => { if (p is DockItem item) ActivateItem(item); });
            StartCommand = new RelayCommand(() => _shell.OpenStart());
            SearchCommand = new RelayCommand(() => _shell.OpenSearch());
            TaskViewCommand = new RelayCommand(() => _shell.OpenTaskView());
            WidgetsCommand = new RelayCommand(() => _shell.OpenWidgets());
            QuickSettingsCommand = new RelayCommand(() => _shell.OpenQuickSettings());
            NotificationsCommand = new RelayCommand(() => _shell.OpenNotifications());
            ShowDesktopCommand = new RelayCommand(() => _shell.ShowDesktop());
            TrayOverflowCommand = new RelayCommand(() => _shell.OpenTrayOverflow());
            SwitchLanguageCommand = new RelayCommand(() => _shell.SwitchInputLanguage());
            ToggleImeCommand = new RelayCommand(() => _language.ToggleImeMode());
            CopyClipCommand = new RelayCommand(p =>
            {
                if (p is string s) { _clipboard.CopyBack(s); ClipboardOpen = false; }
            });

            _battery.Updated += (_, _) => ApplyBattery();
            _audio.Updated += (_, _) => ApplyAudio();
            _pinned.Changed += (_, _) => _dispatcher.BeginInvoke(RebuildItems);
            _windows.Changed += (_, _) => RebuildItems();
            _language.Updated += (_, _) => ApplyLanguage();
            _network.Updated += (_, _) => ApplyNetwork();
            _monitor.Updated += (_, _) => ApplyMonitor();
            _weather.Updated += (_, _) => ApplyWeather();

            _clock = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _clock.Tick += (_, _) => TickClock();

            ApplySettings(settings);
        }

        public void Start()
        {
            TickClock();
            _clock.Start();
            ApplyBattery();
            ApplyAudio();
            ApplyLanguage();
            ApplyNetwork();
            ApplyMonitor();
            ApplyWeather();
            RebuildItems();
        }

        // ---- Which pills this monitor's dock shows ----
        public bool ShowLeftPill => OnAllowedMonitor(_settings.DockWidgetPillMonitors);
        public bool ShowRightPill => OnAllowedMonitor(_settings.DockTrayPillMonitors);

        private bool OnAllowedMonitor(List<int>? monitors) => monitors == null || monitors.Contains(MonitorIndex);

        // ---- System monitor widget ----
        public bool ShowMonitor => _settings.DockModuleSystemMonitor;

        private string _cpuText = "0%";
        public string CpuText { get => _cpuText; private set => Set(ref _cpuText, value); }

        private string _memText = "0%";
        public string MemText { get => _memText; private set => Set(ref _memText, value); }

        private double _cpuPercent;
        public double CpuPercent { get => _cpuPercent; private set => Set(ref _cpuPercent, value); }

        private double _memPercent;
        public double MemPercent { get => _memPercent; private set => Set(ref _memPercent, value); }

        private string _memDetail = "";
        public string MemDetail { get => _memDetail; private set => Set(ref _memDetail, value); }

        private string _netDetail = "";
        public string NetDetail { get => _netDetail; private set => Set(ref _netDetail, value); }

        private string _diskDetail = "";
        public string DiskDetail { get => _diskDetail; private set => Set(ref _diskDetail, value); }

        private bool _monitorOpen;
        public bool MonitorOpen { get => _monitorOpen; set => Set(ref _monitorOpen, value); }

        private void ApplyMonitor()
        {
            CpuPercent = _monitor.CpuPercent;
            MemPercent = _monitor.MemoryPercent;
            CpuText = $"{_monitor.CpuPercent:0}%";
            MemText = $"{_monitor.MemoryPercent:0}%";
            MemDetail = $"{SystemMonitorService.FormatBytes(_monitor.MemoryUsedBytes)} / " +
                        $"{SystemMonitorService.FormatBytes(_monitor.MemoryTotalBytes)}";
            NetDetail = $"↓ {SystemMonitorService.FormatBytes(_monitor.NetworkDownBps)}/s   " +
                        $"↑ {SystemMonitorService.FormatBytes(_monitor.NetworkUpBps)}/s";
            DiskDetail = _monitor.DiskTotalBytes == 0
                ? ""
                : $"{SystemMonitorService.FormatBytes(_monitor.DiskFreeBytes)} free of " +
                  $"{SystemMonitorService.FormatBytes(_monitor.DiskTotalBytes)}";
        }

        // ---- Weather widget ----
        public bool ShowWeather => _settings.DockModuleWeather;

        private bool _hasWeather;
        public bool HasWeather { get => _hasWeather; private set => Set(ref _hasWeather, value); }

        private string _weatherTemp = "";
        public string WeatherTemp { get => _weatherTemp; private set => Set(ref _weatherTemp, value); }

        private string _weatherDetail = "";
        public string WeatherDetail { get => _weatherDetail; private set => Set(ref _weatherDetail, value); }

        private Geometry _weatherIcon = WeatherIcons.For(WeatherKind.Cloudy);
        public Geometry WeatherIcon { get => _weatherIcon; private set => Set(ref _weatherIcon, value); }

        private void ApplyWeather()
        {
            HasWeather = _weather.HasData;
            WeatherIcon = WeatherIcons.For(_weather.Kind);
            WeatherTemp = _weather.HasData ? $"{_weather.TemperatureC}°" : "--";
            WeatherDetail = _weather.HasData
                ? $"{_weather.Description} · {_weather.Location}"
                : "Weather unavailable";
        }

        // ---- Clipboard widget ----
        public bool ShowClipboard => _settings.DockModuleClipboard && _settings.ClipboardHistoryEnabled;
        public ObservableCollection<string> ClipboardHistory => _clipboard.History;

        private bool _clipboardOpen;
        public bool ClipboardOpen { get => _clipboardOpen; set => Set(ref _clipboardOpen, value); }

        // ---- Input language ----
        private string _languageText = "";
        public string LanguageText { get => _languageText; private set => Set(ref _languageText, value); }

        private bool _showLanguage;
        public bool ShowLanguage { get => _showLanguage; private set => Set(ref _showLanguage, value); }

        private string _languageTooltip = "";
        public string LanguageTooltip { get => _languageTooltip; private set => Set(ref _languageTooltip, value); }

        private string _imeText = "";
        public string ImeText { get => _imeText; private set => Set(ref _imeText, value); }

        private bool _showIme;
        public bool ShowIme { get => _showIme; private set => Set(ref _showIme, value); }

        private string _imeTooltip = "";
        public string ImeTooltip { get => _imeTooltip; private set => Set(ref _imeTooltip, value); }

        private void ApplyLanguage()
        {
            LanguageText = _language.Abbreviation;
            ShowLanguage = _language.HasMultipleLayouts && !string.IsNullOrEmpty(_language.Abbreviation);
            LanguageTooltip = string.IsNullOrEmpty(_language.LanguageName)
                ? "Switch input language"
                : $"{_language.LanguageName} — click to switch";

            ImeText = _language.ImeMode;
            ShowIme = !string.IsNullOrEmpty(_language.ImeMode);
            ImeTooltip = _language.ImeNative
                ? "Native input — click for English"
                : "English mode — click for native input";
        }

        // ---- Network ----
        private string _networkGlyph = "";
        public string NetworkGlyph { get => _networkGlyph; private set => Set(ref _networkGlyph, value); }

        private string _networkTooltip = "";
        public string NetworkTooltip { get => _networkTooltip; private set => Set(ref _networkTooltip, value); }

        private void ApplyNetwork()
        {
            NetworkGlyph = _network.State switch
            {
                NetworkState.Wireless => "", // wifi
                NetworkState.Wired => "",    // ethernet
                _ => ""                       // disconnected
            };
            NetworkTooltip = _network.State == NetworkState.Disconnected
                ? "Not connected"
                : _network.Description;
        }

        // ---- Centre pill items ----
        public ObservableCollection<DockItem> CenterItems { get; } = new();

        /// <summary>
        /// Rebuilds pins followed by any running window that isn't already represented by a pin.
        /// Items are matched by key and updated in place, because clearing and refilling the
        /// collection makes every icon re-render on each refresh tick.
        /// </summary>
        private void RebuildItems()
        {
            var desired = new List<DockItem>();
            var runningPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            IReadOnlyList<WindowEntry> windows = _settings.DockShowRunningWindows
                ? _windows.Windows
                : Array.Empty<WindowEntry>();

            if (_settings.DockOnlyThisMonitorApps)
                windows = windows.Where(OnThisMonitor).ToList();

            foreach (var w in windows)
                if (!string.IsNullOrEmpty(w.ProcessPath)) runningPaths.Add(w.ProcessPath!);

            var claimed = new HashSet<IntPtr>();

            if (ShowPinsOnThisMonitor())
            {
                foreach (var lnk in _pinned.GetPinnedShortcuts())
                {
                    var target = _pinned.ResolveTarget(lnk);
                    var item = Existing("p:" + lnk.ToLowerInvariant()) ?? new DockItem
                    {
                        Kind = DockItemKind.Pin,
                        Key = "p:" + lnk.ToLowerInvariant(),
                        LaunchPath = lnk,
                        Title = Path.GetFileNameWithoutExtension(lnk)
                    };

                    // Fold this pin's windows into it rather than showing them twice.
                    IntPtr firstWindow = IntPtr.Zero;
                    if (target != null)
                    {
                        foreach (var w in windows)
                        {
                            if (string.Equals(w.ProcessPath, target, StringComparison.OrdinalIgnoreCase))
                            {
                                if (firstWindow == IntPtr.Zero) firstWindow = w.Hwnd;
                                claimed.Add(w.Hwnd);
                            }
                        }
                    }

                    item.Hwnd = firstWindow;
                    item.IsRunning = firstWindow != IntPtr.Zero;
                    item.IsActive = firstWindow != IntPtr.Zero && firstWindow == _windows.Foreground;
                    desired.Add(item);
                    if (item.Icon == null) _icons.Request(lnk, 64, img => item.Icon = img);
                }
            }

            foreach (var w in windows)
            {
                if (claimed.Contains(w.Hwnd)) continue;
                var key = "w:" + w.Hwnd.ToInt64().ToString("X");
                var item = Existing(key) ?? new DockItem { Kind = DockItemKind.Window, Key = key };
                item.Hwnd = w.Hwnd;
                item.Title = w.Title;
                item.IsRunning = true;
                item.IsActive = w.Hwnd == _windows.Foreground;
                desired.Add(item);
                if (item.Icon == null)
                {
                    if (!string.IsNullOrEmpty(w.ProcessPath))
                        _icons.Request(w.ProcessPath!, 64, img => item.Icon = img);
                    else
                        _icons.RequestWindow(w.Hwnd, 64, img => item.Icon = img);
                }
            }

            // EnumWindows hands back windows in z-order, so without a stable key of our own an
            // item would jump to the front every time its app was focused. Remember the order
            // things were first seen in and sort by that instead.
            foreach (var d in desired)
                if (!_firstSeen.ContainsKey(d.Key)) _firstSeen[d.Key] = _seenCounter++;

            // Forget anything that's gone, so a window that's closed and reopened comes back
            // at the end rather than reclaiming its old slot.
            var live = new HashSet<string>(desired.Select(d => d.Key), StringComparer.Ordinal);
            foreach (var stale in _firstSeen.Keys.Where(k => !live.Contains(k)).ToList())
                _firstSeen.Remove(stale);

            // Honour any order the user dragged into place; everything else falls back to
            // first-seen order. OrderBy is stable, so new items land at the end.
            desired = desired
                .OrderBy(d => { int i = _order.IndexOf(d.Key); return i < 0 ? int.MaxValue : i; })
                .ThenBy(d => _firstSeen[d.Key])
                .ToList();

            SyncCollection(desired);
        }

        // ---- Drag-to-reorder ----

        /// <summary>Raised when the user finishes a drag, so the new order gets saved.</summary>
        public event EventHandler? OrderChanged;

        private readonly List<string> _order = new();

        /// <summary>Keeps icons put when focus changes; see the sort in RebuildItems.</summary>
        private readonly Dictionary<string, long> _firstSeen = new(StringComparer.Ordinal);
        private long _seenCounter;

        /// <summary>
        /// Moves an icon within the centre pill. Called live while dragging, so it only
        /// touches the collection -- persistence waits for CommitOrder on mouse up.
        /// </summary>
        public void MoveItem(int from, int to)
        {
            if (from == to) return;
            if (from < 0 || from >= CenterItems.Count) return;
            if (to < 0 || to >= CenterItems.Count) return;

            CenterItems.Move(from, to);
            _order.Clear();
            _order.AddRange(CenterItems.Select(i => i.Key));
        }

        /// <summary>Persists the order the user dragged into place.</summary>
        public void CommitOrder()
        {
            // Window keys are HWNDs, so only pins are worth writing to disk.
            _settings.DockItemOrder = _order.Where(k => k.StartsWith("p:", StringComparison.Ordinal)).ToList();
            OrderChanged?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>
        /// Pins can be limited to particular monitors -- handy when a second screen should
        /// only ever list what's actually open on it.
        /// </summary>
        private bool ShowPinsOnThisMonitor()
        {
            if (!_settings.DockShowPinnedApps) return false;
            var allowed = _settings.DockPinnedAppMonitors;
            return allowed == null || allowed.Contains(MonitorIndex);
        }

        /// <summary>
        /// Whether a window currently sits on this dock's monitor. Resolved per rebuild rather
        /// than cached, because dragging a window between monitors has to move its button.
        /// </summary>
        private bool OnThisMonitor(WindowEntry w)
        {
            try
            {
                var screens = Forms.Screen.AllScreens;
                int idx = Math.Clamp(MonitorIndex, 0, screens.Length - 1);
                return Forms.Screen.FromHandle(w.Hwnd).DeviceName == screens[idx].DeviceName;
            }
            catch { return true; }
        }

        private DockItem? Existing(string key)
        {
            foreach (var i in CenterItems) if (i.Key == key) return i;
            return null;
        }

        private void SyncCollection(List<DockItem> desired)
        {
            for (int i = CenterItems.Count - 1; i >= 0; i--)
                if (!desired.Contains(CenterItems[i])) CenterItems.RemoveAt(i);

            for (int i = 0; i < desired.Count; i++)
            {
                int at = CenterItems.IndexOf(desired[i]);
                if (at < 0) CenterItems.Insert(i, desired[i]);
                else if (at != i) CenterItems.Move(at, i);
            }
        }

        private void ActivateItem(DockItem item)
        {
            if (item.Hwnd != IntPtr.Zero)
            {
                _shell.ActivateOrMinimize(item.Hwnd);
                return;
            }
            if (item.Kind == DockItemKind.Pin && item.LaunchPath != null)
                PinnedAppsService.Launch(item.LaunchPath);
        }

        public void ApplySettings(AppSettings settings)
        {
            _settings = settings;

            // Seed the saved order once at startup; after that the live list is authoritative,
            // so a settings Apply doesn't discard ordering done this session.
            if (_order.Count == 0 && settings.DockItemOrder.Count > 0)
                _order.AddRange(settings.DockItemOrder);

            Raise(nameof(ShowLeftPill));
            Raise(nameof(ShowRightPill));
            Raise(nameof(ShowMonitor));
            Raise(nameof(ShowWeather));
            Raise(nameof(ShowClipboard));
            _weather.SetEnabled(settings.DockModuleWeather);
            TickClock();
            RebuildItems();
        }

        public void Dispose() => _clock.Stop();

        // ---- Clock ----
        private string _timeText = "";
        public string TimeText { get => _timeText; private set => Set(ref _timeText, value); }

        private string _dateText = "";
        public string DateText { get => _dateText; private set => Set(ref _dateText, value); }

        private void TickClock()
        {
            var now = DateTime.Now;
            TimeText = now.ToString(_settings.Use24HourClock ? "HH:mm" : "h:mm tt");
            DateText = now.ToString("ddd, MMM d");
        }

        // ---- Battery ----
        private string _batteryText = "";
        public string BatteryText { get => _batteryText; private set => Set(ref _batteryText, value); }

        private bool _hasBattery;
        public bool HasBattery { get => _hasBattery; private set => Set(ref _hasBattery, value); }

        private void ApplyBattery()
        {
            HasBattery = _battery.HasBattery;
            BatteryText = !HasBattery
                ? "AC"
                : (_battery.Charging ? $"{_battery.Percent}% ⚡" : $"{_battery.Percent}%");
        }

        // ---- Audio ----
        public bool VolumeSupported => _audio.Supported;

        private double _volume;
        public double Volume
        {
            get => _volume;
            set { if (Set(ref _volume, value)) _audio.SetVolume((float)(value / 100.0)); }
        }

        private bool _muted;
        public bool Muted { get => _muted; private set => Set(ref _muted, value); }

        /// <summary>Speaker glyph that tracks the level, like the real tray icon does.</summary>
        public string VolumeGlyph => Muted ? ""
            : _volume >= 66 ? ""
            : _volume >= 33 ? ""
            : _volume > 0 ? ""
            : "";

        private void ApplyAudio()
        {
            if (!_audio.Supported) { Raise(nameof(VolumeSupported)); return; }
            // Update the backing field directly so we don't call back into the service.
            _volume = Math.Round(_audio.Volume * 100.0);
            Muted = _audio.Muted;
            Raise(nameof(Volume));
            Raise(nameof(VolumeSupported));
            Raise(nameof(VolumeGlyph));
        }

        // ---- Shell surfaces ----
        /// <summary>Hidden when Windows isn't showing a Widgets button, since Win+W would no-op.</summary>
        public bool ShowWidgetsButton { get; } = ShellCommandService.WidgetsAvailable();

        // ---- Commands ----
        public RelayCommand ToggleMuteCommand { get; }
        public RelayCommand ActivateItemCommand { get; }
        public RelayCommand StartCommand { get; }
        public RelayCommand SearchCommand { get; }
        public RelayCommand TaskViewCommand { get; }
        public RelayCommand WidgetsCommand { get; }
        public RelayCommand QuickSettingsCommand { get; }
        public RelayCommand NotificationsCommand { get; }
        public RelayCommand ShowDesktopCommand { get; }
        public RelayCommand TrayOverflowCommand { get; }
        public RelayCommand SwitchLanguageCommand { get; }
        public RelayCommand ToggleImeCommand { get; }
        public RelayCommand CopyClipCommand { get; }
    }
}
