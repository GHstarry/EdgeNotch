using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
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
        private readonly AudioService _audio;
        private readonly BrightnessService _brightness;
        private readonly FileShelfService _shelf;
        private readonly IconService _icons;
        private readonly DispatcherTimer _clock;

        /// <summary>
        /// Drives the progress bar. The one-second clock moves it in visible one-second steps;
        /// this runs ten times faster so it creeps instead of jumping, and only while something
        /// is actually playing.
        /// </summary>
        private readonly DispatcherTimer _mediaTick;
        private readonly DispatcherTimer _countdown;

        private AppSettings _settings;

        public event EventHandler? TimerElapsed;

        public NotchViewModel(
            AppSettings settings,
            MediaService media,
            AudioService audio,
            BrightnessService brightness,
            FileShelfService shelf,
            IconService icons)
        {
            _settings = settings;
            _media = media;
            _audio = audio;
            _brightness = brightness;
            _shelf = shelf;
            _icons = icons;

            PlayPauseCommand = new RelayCommand(() => _media.TogglePlayPause());
            NextCommand = new RelayCommand(() => _media.Next());
            PreviousCommand = new RelayCommand(() => _media.Previous());
            ToggleMuteCommand = new RelayCommand(() => _audio.ToggleMute());
            StartTimerPresetCommand = new RelayCommand(p =>
            {
                if (p is string s && int.TryParse(s, out var mins)) StartTimer(mins);
            });
            ToggleTimerCommand = new RelayCommand(ToggleTimer);
            ResetTimerCommand = new RelayCommand(ResetTimer);
            OpenShelfItemCommand = new RelayCommand(p => { if (p is ShelfItem i) _shelf.Open(i.Path); });
            RevealShelfItemCommand = new RelayCommand(p => { if (p is ShelfItem i) _shelf.RevealInExplorer(i.Path); });
            RemoveShelfItemCommand = new RelayCommand(p => { if (p is ShelfItem i) _shelf.Remove(i.Path); });
            DeleteShelfItemCommand = new RelayCommand(p =>
            {
                if (p is ShelfItem i) _shelf.Delete(i.Path, ShelfDialogOwner);
            });
            ClearShelfCommand = new RelayCommand(() =>
            {
                foreach (var i in ShelfItems.ToList()) _shelf.Remove(i.Path);
            });

            _media.SnapshotChanged += (_, snap) => ApplyMedia(snap);
            _audio.Updated += (_, _) => ApplyAudio();
            _shelf.Changed += (_, _) => RebuildShelf();

            _clock = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _clock.Tick += (_, _) => TickClock();

            _mediaTick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
            _mediaTick.Tick += (_, _) => UpdateMediaTime();

            _countdown = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _countdown.Tick += (_, _) => TickCountdown();

            ApplySettings(settings);
        }

        public void Start()
        {
            TickClock();
            _clock.Start();
            ApplyMedia(_media.Current);
            _brightness.Refresh();
            BrightnessSupported = _brightness.Supported;
            if (BrightnessSupported) _brightnessValue = _brightness.Current;
            Raise(nameof(BrightnessSupported));
            Raise(nameof(Brightness));
            ApplyAudio();
            _shelf.SetMax(_settings.FileShelfMax);
            _shelf.Load();
            RebuildShelf();
        }

        public void ApplySettings(AppSettings settings)
        {
            _settings = settings;
            Raise(nameof(ShowMedia));
            Raise(nameof(ShowClock));
            RaiseCollapsedMedia();
            Raise(nameof(ShowWidgets));
            Raise(nameof(ShowFileShelf));
            _shelf.SetMax(settings.FileShelfMax);
            TickClock();
        }

        // ---- Module visibility ----
        public bool ShowMedia => _settings.ModuleMedia;
        public bool ShowClock => _settings.ModuleClock;

        /// <summary>What the closed notch shows: the track if there is one, otherwise the clock.</summary>
        public bool ShowCollapsedMedia => _settings.CollapsedMedia && HasMedia;
        public bool ShowCollapsedClock => ShowClock && !ShowCollapsedMedia;
        public bool ShowWidgets => _settings.ModuleWidgets;
        public bool ShowFileShelf => _settings.ModuleFileShelf;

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
            SyncTimeline();
            UpdateMediaTime();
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

        private string _mediaTimeText = "";
        public string MediaTimeText { get => _mediaTimeText; private set => Set(ref _mediaTimeText, value); }

        private bool _mediaIsLive;
        public bool MediaIsLive
        {
            get => _mediaIsLive;
            private set { if (Set(ref _mediaIsLive, value)) Raise(nameof(ShowMediaProgress)); }
        }

        /// <summary>A live stream has no end to run towards, so there's no bar to draw.</summary>
        public bool ShowMediaProgress => HasMedia && !MediaIsLive;

        // A fixed track reports the same end time every time it's asked. A live stream's
        // reported end keeps sliding forward with the DVR window, which is what gives it away
        // -- and is why it reads as an hour of "duration" that nothing ever plays through.
        private string _trackTitle = "";
        private string _trackArtist = "";
        private TimeSpan _firstDuration;

        // Players raise TimelinePropertiesChanged when they feel like it -- often only on a
        // seek -- so a counter driven purely off snapshots sits frozen. Remember when the last
        // reported position arrived and run the clock forward from it locally instead.
        private TimeSpan _reportedPosition;
        private TimeSpan _duration;
        private DateTime _reportedAt = DateTime.UtcNow;

        private TimeSpan LivePosition
        {
            get
            {
                var pos = _reportedPosition;
                if (IsPlaying) pos += DateTime.UtcNow - _reportedAt;
                if (pos < TimeSpan.Zero) pos = TimeSpan.Zero;
                if (_duration > TimeSpan.Zero && pos > _duration) pos = _duration;
                return pos;
            }
        }

        private void UpdateMediaTime()
        {
            if (!HasMedia) { MediaTimeText = ""; MediaProgress = 0; return; }

            if (MediaIsLive) { MediaTimeText = "LIVE"; MediaProgress = 0; return; }

            var pos = LivePosition;
            MediaTimeText = _duration > TimeSpan.Zero
                ? $"{Clock(pos)} / {Clock(_duration)}"
                : Clock(pos);
            MediaProgress = _duration.TotalSeconds > 0
                ? Math.Clamp(pos.TotalSeconds / _duration.TotalSeconds, 0, 1) * 100.0
                : 0;
        }

        /// <summary>m:ss, or h:mm:ss once a track is long enough to need it.</summary>
        private static string Clock(TimeSpan t) => t.TotalHours >= 1
            ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}"
            : $"{(int)t.TotalMinutes}:{t.Seconds:00}";

        /// <summary>
        /// Live if the reported end time has crept forward since this track started, or if it
        /// was never plausible to begin with. Growth is the reliable signal: a file's duration
        /// is fixed, a stream's is whatever the buffer currently reaches.
        /// </summary>
        private bool ClassifyLive(TimeSpan duration)
        {
            if (MediaIsLive) return true;   // sticky until the track changes
            if (duration > TimeSpan.FromHours(12)) return true;

            // Playing past the end the player claims: whatever that number is, it isn't a length.
            if (duration > TimeSpan.Zero && _reportedPosition > duration + TimeSpan.FromSeconds(5))
                return true;

            return _firstDuration > TimeSpan.Zero
                   && duration > _firstDuration + TimeSpan.FromSeconds(10);
        }

        /// <summary>
        /// Re-reads the real timeline once a second. The duration is always taken, because a
        /// growing one is what identifies a live stream; the position is only re-anchored once
        /// it has drifted far enough to matter, so the bar isn't nudged backwards every second.
        /// </summary>
        private void SyncTimeline()
        {
            if (!HasMedia) return;
            if (!_media.TryGetTimeline(out var pos, out var dur)) return;

            _duration = dur;
            MediaIsLive = ClassifyLive(dur);

            if (Math.Abs((LivePosition - pos).TotalSeconds) > 1.5)
            {
                _reportedPosition = pos;
                _reportedAt = DateTime.UtcNow;
            }
        }

        private void RaiseCollapsedMedia()
        {
            Raise(nameof(ShowCollapsedMedia));
            Raise(nameof(ShowCollapsedClock));
            // Also derived from HasMedia, which changes without MediaIsLive changing with it.
            Raise(nameof(ShowMediaProgress));
        }

        public string PlayGlyph => IsPlaying ? "\uE769" : "\uE768"; // Segoe MDL2 pause / play

        private void ApplyMedia(MediaSnapshot snap)
        {
            HasMedia = snap.HasSession && (!string.IsNullOrWhiteSpace(snap.Title) || snap.Thumbnail != null);
            MediaTitle = HasMedia ? (string.IsNullOrWhiteSpace(snap.Title) ? "Unknown title" : snap.Title) : "Nothing playing";
            MediaArtist = snap.Artist;
            IsPlaying = snap.IsPlaying;
            Thumbnail = snap.Thumbnail;

            if (snap.Title != _trackTitle || snap.Artist != _trackArtist)
            {
                // A new track starts clean: its first reported end time becomes the baseline
                // that any later growth is measured against.
                _trackTitle = snap.Title;
                _trackArtist = snap.Artist;
                _firstDuration = snap.Duration;
                MediaIsLive = false;
            }

            _reportedPosition = snap.Position;
            _duration = snap.Duration;
            _reportedAt = DateTime.UtcNow;
            MediaIsLive = ClassifyLive(snap.Duration);
            UpdateMediaTime();

            // Nothing to animate while it's paused or stopped; the position is standing still.
            if (HasMedia && IsPlaying) _mediaTick.Start(); else _mediaTick.Stop();

            Raise(nameof(PlayGlyph));
            RaiseCollapsedMedia();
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

        // ---- File shelf ----

        public ObservableCollection<ShelfItem> ShelfItems { get; } = new();

        /// <summary>
        /// The notch window's HWND, so the shell's Recycle Bin prompts parent to it instead of
        /// opening behind everything. Set by the window once it has a handle.
        /// </summary>
        public IntPtr ShelfDialogOwner { get; set; }

        private bool _shelfEmpty = true;
        public bool ShelfEmpty { get => _shelfEmpty; private set => Set(ref _shelfEmpty, value); }

        /// <summary>Adds dropped paths; returns false when nothing new landed.</summary>
        public bool AddToShelf(IEnumerable<string> paths) => _shelf.Add(paths) > 0;

        /// <summary>
        /// Clears out chips whose file has been moved or deleted elsewhere since. Called when
        /// the notch opens rather than on a timer -- nobody can see a stale chip while it's shut.
        /// </summary>
        public void RefreshShelf() => _shelf.PruneMissing();

        /// <summary>
        /// Rebuilds in place and reuses the existing ShelfItem for a path that's still there,
        /// so an already-resolved icon isn't thrown away and re-extracted on every change.
        /// </summary>
        private void RebuildShelf()
        {
            var byPath = ShelfItems.ToDictionary(i => i.Path, StringComparer.OrdinalIgnoreCase);

            ShelfItems.Clear();
            foreach (var entry in _shelf.Items)
            {
                if (byPath.TryGetValue(entry.Path, out var existing)) { ShelfItems.Add(existing); continue; }

                var item = new ShelfItem(entry.Path);
                ShelfItems.Add(item);
                // Shell thumbnails, so images and documents show a preview rather than a
                // generic type icon.
                _icons.Request(entry.Path, 32, img => item.Icon = img);
            }

            ShelfEmpty = ShelfItems.Count == 0;
        }

        // ---- Commands ----
        public RelayCommand PlayPauseCommand { get; }
        public RelayCommand NextCommand { get; }
        public RelayCommand PreviousCommand { get; }
        public RelayCommand ToggleMuteCommand { get; }
        public RelayCommand StartTimerPresetCommand { get; }
        public RelayCommand ToggleTimerCommand { get; }
        public RelayCommand ResetTimerCommand { get; }
        public RelayCommand OpenShelfItemCommand { get; }
        public RelayCommand RevealShelfItemCommand { get; }
        public RelayCommand RemoveShelfItemCommand { get; }
        public RelayCommand DeleteShelfItemCommand { get; }
        public RelayCommand ClearShelfCommand { get; }

        public void Dispose()
        {
            _clock.Stop();
            _mediaTick.Stop();
            _countdown.Stop();
        }
    }
}
