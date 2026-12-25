using System;
using System.Collections.ObjectModel;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using EdgeNotch.Common;
using EdgeNotch.Models;
using EdgeNotch.Services;

namespace EdgeNotch.Notch
{
    /// <summary>Aggregates every notch module into bindable state and commands.</summary>
    public sealed class NotchViewModel : ObservableObject, IDisposable
    {
        private readonly MediaService _media;
        private readonly BatteryService _battery;
        private readonly AudioService _audio;
        private readonly BrightnessService _brightness;
        private readonly ClipboardHistoryService _clipboard;
        private readonly DispatcherTimer _clock;
        private readonly DispatcherTimer _countdown;

        private AppSettings _settings;

        public event EventHandler? TimerElapsed;

        public NotchViewModel(
            AppSettings settings,
            MediaService media,
            BatteryService battery,
            AudioService audio,
            BrightnessService brightness,
            ClipboardHistoryService clipboard)
        {
            _settings = settings;
            _media = media;
            _battery = battery;
            _audio = audio;
            _brightness = brightness;
            _clipboard = clipboard;

            PlayPauseCommand = new RelayCommand(() => _media.TogglePlayPause());
            NextCommand = new RelayCommand(() => _media.Next());
            PreviousCommand = new RelayCommand(() => _media.Previous());
            ToggleMuteCommand = new RelayCommand(() => _audio.ToggleMute());
            CopyClipCommand = new RelayCommand(p => { if (p is string s) _clipboard.CopyBack(s); });
            StartTimerPresetCommand = new RelayCommand(p =>
            {
                if (p is string s && int.TryParse(s, out var mins)) StartTimer(mins);
            });
            ToggleTimerCommand = new RelayCommand(ToggleTimer);
            ResetTimerCommand = new RelayCommand(ResetTimer);

            _media.SnapshotChanged += (_, snap) => ApplyMedia(snap);
            _battery.Updated += (_, _) => ApplyBattery();
            _audio.Updated += (_, _) => ApplyAudio();

            _clock = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _clock.Tick += (_, _) => TickClock();

            _countdown = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _countdown.Tick += (_, _) => TickCountdown();

            ApplySettings(settings);
        }

        public void Start()
        {
            TickClock();
            _clock.Start();
            ApplyMedia(_media.Current);
            ApplyBattery();
            _brightness.Refresh();
            BrightnessSupported = _brightness.Supported;
            if (BrightnessSupported) _brightnessValue = _brightness.Current;
            Raise(nameof(BrightnessSupported));
            Raise(nameof(Brightness));
            ApplyAudio();
        }

        public void ApplySettings(AppSettings settings)
        {
            _settings = settings;
            Raise(nameof(ShowMedia));
            Raise(nameof(ShowClockBattery));
            Raise(nameof(ShowWidgets));
            Raise(nameof(ShowClipboard));
            TickClock();
        }

        // ---- Module visibility ----
        public bool ShowMedia => _settings.ModuleMedia;
        public bool ShowClockBattery => _settings.ModuleClockBattery;
        public bool ShowWidgets => _settings.ModuleWidgets;
        public bool ShowClipboard => _settings.ModuleWidgets && _settings.ClipboardHistoryEnabled;

        // ---- Clock ----
        private string _timeText = "";
        public string TimeText { get => _timeText; private set => Set(ref _timeText, value); }

        private string _dateText = "";
        public string DateText { get => _dateText; private set => Set(ref _dateText, value); }

        private void TickClock()
        {
            var now = DateTime.Now;
            TimeText = now.ToString(_settings.Use24HourClock ? "HH:mm" : "h:mm");
            DateText = now.ToString("ddd, MMM d");
        }

        // ---- Media ----
        private bool _hasMedia;
        public bool HasMedia { get => _hasMedia; private set => Set(ref _hasMedia, value); }

        private string _mediaTitle = "Nothing playing";
        public string MediaTitle { get => _mediaTitle; private set => Set(ref _mediaTitle, value); }

        private string _mediaArtist = "";
        public string MediaArtist { get => _mediaArtist; private set => Set(ref _mediaArtist, value); }

        private bool _isPlaying;
        public bool IsPlaying { get => _isPlaying; private set => Set(ref _isPlaying, value); }

        private ImageSource? _thumbnail;
        public ImageSource? Thumbnail { get => _thumbnail; private set => Set(ref _thumbnail, value); }

        private double _mediaProgress;
        public double MediaProgress { get => _mediaProgress; private set => Set(ref _mediaProgress, value); }

        public string PlayGlyph => IsPlaying ? "\uE769" : "\uE768"; // Segoe MDL2 pause / play

        private void ApplyMedia(MediaSnapshot snap)
        {
            HasMedia = snap.HasSession && (!string.IsNullOrWhiteSpace(snap.Title) || snap.Thumbnail != null);
            MediaTitle = HasMedia ? (string.IsNullOrWhiteSpace(snap.Title) ? "Unknown title" : snap.Title) : "Nothing playing";
            MediaArtist = snap.Artist;
            IsPlaying = snap.IsPlaying;
            Thumbnail = snap.Thumbnail;
            MediaProgress = snap.Duration.TotalSeconds > 0
                ? Math.Clamp(snap.Position.TotalSeconds / snap.Duration.TotalSeconds, 0, 1) * 100.0
                : 0;
            Raise(nameof(PlayGlyph));
        }

        // ---- Battery ----
        private string _batteryText = "";
        public string BatteryText { get => _batteryText; private set => Set(ref _batteryText, value); }

        private int _batteryPercent;
        public int BatteryPercent { get => _batteryPercent; private set => Set(ref _batteryPercent, value); }

        private bool _hasBattery;
        public bool HasBattery { get => _hasBattery; private set => Set(ref _hasBattery, value); }

        private bool _charging;
        public bool Charging { get => _charging; private set => Set(ref _charging, value); }

        private void ApplyBattery()
        {
            HasBattery = _battery.HasBattery;
            BatteryPercent = _battery.Percent;
            Charging = _battery.Charging;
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
        public string MuteGlyph => Muted ? "\uE74F" : "\uE767"; // mute / volume

        private void ApplyAudio()
        {
            if (!_audio.Supported) { Raise(nameof(VolumeSupported)); return; }
            // Update the backing field directly so we don't call back into the service.
            _volume = Math.Round(_audio.Volume * 100.0);
            Muted = _audio.Muted;
            Raise(nameof(Volume));
            Raise(nameof(VolumeSupported));
            Raise(nameof(MuteGlyph));
        }

        // ---- Brightness ----
        public bool BrightnessSupported { get; private set; }

        private double _brightnessValue;
        public double Brightness
        {
            get => _brightnessValue;
            set
            {
                if (Set(ref _brightnessValue, value) && BrightnessSupported)
                    _brightness.SetBrightness((int)Math.Round(value));
            }
        }

        // ---- Clipboard ----
        public ObservableCollection<string> ClipboardHistory => _clipboard.History;

        private bool _clipboardOpen;
        public bool ClipboardOpen { get => _clipboardOpen; set => Set(ref _clipboardOpen, value); }

        // ---- Countdown timer widget ----
        private TimeSpan _remaining;
        private bool _timerRunning;
        public bool TimerRunning { get => _timerRunning; private set { if (Set(ref _timerRunning, value)) Raise(nameof(TimerGlyph)); } }
        public string TimerGlyph => TimerRunning ? "\uE769" : "\uE768";

        private string _timerDisplay = "00:00";
        public string TimerDisplay { get => _timerDisplay; private set => Set(ref _timerDisplay, value); }

        private void StartTimer(int minutes)
        {
            _remaining = TimeSpan.FromMinutes(minutes);
            UpdateTimerDisplay();
            _countdown.Start();
            TimerRunning = true;
        }

        private void ToggleTimer()
        {
            if (_remaining <= TimeSpan.Zero) return;
            if (TimerRunning) { _countdown.Stop(); TimerRunning = false; }
            else { _countdown.Start(); TimerRunning = true; }
        }

        private void ResetTimer()
        {
            _countdown.Stop();
            TimerRunning = false;
            _remaining = TimeSpan.Zero;
            UpdateTimerDisplay();
        }

        private void TickCountdown()
        {
            _remaining -= TimeSpan.FromSeconds(1);
            if (_remaining <= TimeSpan.Zero)
            {
                _remaining = TimeSpan.Zero;
                _countdown.Stop();
                TimerRunning = false;
                UpdateTimerDisplay();
                TimerElapsed?.Invoke(this, EventArgs.Empty);
                return;
            }
            UpdateTimerDisplay();
        }

        private void UpdateTimerDisplay()
            => TimerDisplay = $"{(int)_remaining.TotalMinutes:00}:{_remaining.Seconds:00}";

        // ---- Commands ----
        public RelayCommand PlayPauseCommand { get; }
        public RelayCommand NextCommand { get; }
        public RelayCommand PreviousCommand { get; }
        public RelayCommand ToggleMuteCommand { get; }
        public RelayCommand CopyClipCommand { get; }
        public RelayCommand StartTimerPresetCommand { get; }
        public RelayCommand ToggleTimerCommand { get; }
        public RelayCommand ResetTimerCommand { get; }

        public void Dispose()
        {
            _clock.Stop();
            _countdown.Stop();
        }
    }
}
