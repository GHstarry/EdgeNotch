using System;
using System.Windows.Threading;
using EdgeNotch.Interop;

namespace EdgeNotch.Services
{
    /// <summary>Thin wrapper over CoreAudio with light polling so the slider reflects external changes.</summary>
    public sealed class AudioService : IDisposable
    {
        private readonly DispatcherTimer _timer;
        private bool _applyingInternally;

        public bool Supported { get; private set; }
        public float Volume { get; private set; } // 0-1
        public bool Muted { get; private set; }

        public event EventHandler? Updated;

        public AudioService()
        {
            _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(800) };
            _timer.Tick += (_, _) => Refresh();
        }

        public void Start()
        {
            Refresh();
            Supported = Volume >= 0f;
            _timer.Start();
        }

        public void Refresh()
        {
            if (_applyingInternally) return;
            var v = CoreAudio.GetVolume();
            if (v < 0f) { Supported = false; return; }
            Supported = true;
            Volume = v;
            Muted = CoreAudio.GetMute();
            Updated?.Invoke(this, EventArgs.Empty);
        }

        public void SetVolume(float scalar)
        {
            _applyingInternally = true;
            try
            {
                CoreAudio.SetVolume(scalar);
                Volume = Math.Clamp(scalar, 0f, 1f);
            }
            finally { _applyingInternally = false; }
        }

        public void ToggleMute()
        {
            Muted = !Muted;
            CoreAudio.SetMute(Muted);
            Updated?.Invoke(this, EventArgs.Empty);
        }

        public void Dispose() => _timer.Stop();
    }
}
