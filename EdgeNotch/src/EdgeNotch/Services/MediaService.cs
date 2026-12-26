using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media.Imaging;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace EdgeNotch.Services
{
    /// <summary>
    /// Reads the current system media session (GlobalSystemMediaTransportControls)
    /// to show now-playing info and drive play/pause/skip. Read-only observation plus
    /// the standard transport controls the OS already exposes to any media overlay.
    /// </summary>
    public sealed class MediaService : IDisposable
    {
        private GlobalSystemMediaTransportControlsSessionManager? _manager;
        private GlobalSystemMediaTransportControlsSession? _session;

        public MediaSnapshot Current { get; private set; } = new();

        /// <summary>Raised on the UI thread whenever the snapshot changes.</summary>
        public event EventHandler<MediaSnapshot>? SnapshotChanged;

        public async Task InitializeAsync()
        {
            try
            {
                _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
                _manager.CurrentSessionChanged += (_, _) => HookCurrentSession();
                HookCurrentSession();
            }
            catch
            {
                Publish(new MediaSnapshot { HasSession = false });
            }
        }

        private void HookCurrentSession()
        {
            try
            {
                if (_session != null)
                {
                    _session.MediaPropertiesChanged -= OnChanged;
                    _session.PlaybackInfoChanged -= OnChanged;
                    _session.TimelinePropertiesChanged -= OnChanged;
                }

                _session = _manager?.GetCurrentSession();

                if (_session != null)
                {
                    _session.MediaPropertiesChanged += OnChanged;
                    _session.PlaybackInfoChanged += OnChanged;
                    _session.TimelinePropertiesChanged += OnChanged;
                }

                _ = RefreshAsync();
            }
            catch { /* session churn: ignore */ }
        }

        private void OnChanged(GlobalSystemMediaTransportControlsSession sender, object args) => _ = RefreshAsync();

        /// <summary>
        /// Reads just the timeline, cheaply and synchronously. Players raise
        /// TimelinePropertiesChanged only when they feel like it, so anything that needs the
        /// position or the end time to be current has to come and ask rather than wait to be
        /// told. Doing it through RefreshAsync instead would re-decode the artwork every time.
        /// </summary>
        public bool TryGetTimeline(out TimeSpan position, out TimeSpan duration)
        {
            position = TimeSpan.Zero;
            duration = TimeSpan.Zero;
            try
            {
                var t = _session?.GetTimelineProperties();
                if (t == null) return false;
                position = t.Position;
                duration = t.EndTime;
                return true;
            }
            catch { return false; }
        }

        public async Task RefreshAsync()
        {
            if (_session == null)
            {
                Publish(new MediaSnapshot { HasSession = false });
                return;
            }

            try
            {
                var props = await _session.TryGetMediaPropertiesAsync();
                var playback = _session.GetPlaybackInfo();
                var timeline = _session.GetTimelineProperties();

                var thumb = await LoadThumbnailAsync(props?.Thumbnail);

                var snap = new MediaSnapshot
                {
                    HasSession = true,
                    Title = props?.Title ?? "",
                    Artist = props?.Artist ?? "",
                    IsPlaying = playback?.PlaybackStatus
                                == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing,
                    Thumbnail = thumb,
                    Position = timeline?.Position ?? TimeSpan.Zero,
                    Duration = timeline?.EndTime ?? TimeSpan.Zero
                };
                Publish(snap);
            }
            catch
            {
                Publish(new MediaSnapshot { HasSession = false });
            }
        }

        private static async Task<BitmapImage?> LoadThumbnailAsync(IRandomAccessStreamReference? thumbRef)
        {
            if (thumbRef == null) return null;
            try
            {
                using var stream = await thumbRef.OpenReadAsync();
                uint size = (uint)stream.Size;
                if (size == 0) return null;

                var reader = new DataReader(stream);
                await reader.LoadAsync(size);
                var bytes = new byte[size];
                reader.ReadBytes(bytes);

                // BitmapImage must be created and frozen so it can cross to the UI thread.
                var bmp = new BitmapImage();
                using var ms = new MemoryStream(bytes);
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.StreamSource = ms;
                bmp.EndInit();
                bmp.Freeze();
                return bmp;
            }
            catch { return null; }
        }

        private void Publish(MediaSnapshot snap)
        {
            Current = snap;
            var app = Application.Current;
            if (app == null) return;
            app.Dispatcher.BeginInvoke(() => SnapshotChanged?.Invoke(this, snap));
        }

        public void TogglePlayPause()
        {
            try { _ = _session?.TryTogglePlayPauseAsync(); } catch { }
        }

        public void Next()
        {
            try { _ = _session?.TrySkipNextAsync(); } catch { }
        }

        public void Previous()
        {
            try { _ = _session?.TrySkipPreviousAsync(); } catch { }
        }

        public void Dispose() { /* events detach with the session manager */ }
    }
}
