using System;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace EdgeNotch.Services
{
    public enum WeatherKind { Clear, Cloudy, Rain, Snow, Storm, Fog }

    /// <summary>
    /// Current conditions from wttr.in. This is the only part of EdgeNotch that talks to the
    /// network, so it stays off unless the user turns it on: wttr.in locates you by IP address,
    /// which is a meaningfully different privacy posture to the rest of the app.
    /// </summary>
    public sealed class WeatherService : IDisposable
    {
        private static readonly TimeSpan RefreshInterval = TimeSpan.FromMinutes(15);
        private static readonly TimeSpan RetryInterval = TimeSpan.FromMinutes(2);

        private readonly DispatcherTimer _timer;
        private HttpClient? _http;
        private bool _enabled;

        public bool HasData { get; private set; }
        public int TemperatureC { get; private set; }
        public string Description { get; private set; } = "";
        public string Location { get; private set; } = "";

        /// <summary>Segoe Fluent has no rain/snow/storm icons, so the dock draws these as vectors.</summary>
        public WeatherKind Kind { get; private set; } = WeatherKind.Cloudy;

        public event EventHandler? Updated;

        public WeatherService()
        {
            _timer = new DispatcherTimer { Interval = RefreshInterval };
            _timer.Tick += (_, _) => _ = RefreshAsync();
        }

        public void SetEnabled(bool enabled)
        {
            if (enabled == _enabled) return;
            _enabled = enabled;

            if (!enabled)
            {
                _timer.Stop();
                HasData = false;
                Updated?.Invoke(this, EventArgs.Empty);
                return;
            }

            _timer.Interval = RefreshInterval;
            _timer.Start();
            _ = RefreshAsync();
        }

        private async Task RefreshAsync()
        {
            if (!_enabled) return;
            try
            {
                // wttr.in serves a plain-text page to unknown agents; it needs a curl-ish UA for JSON.
                _http ??= new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
                _http.DefaultRequestHeaders.UserAgent.ParseAdd("curl/8.0");

                var json = await _http.GetStringAsync("https://wttr.in/?format=j1").ConfigureAwait(true);
                using var doc = JsonDocument.Parse(json);

                var current = doc.RootElement.GetProperty("current_condition")[0];
                TemperatureC = int.Parse(current.GetProperty("temp_C").GetString() ?? "0");
                Description = current.GetProperty("weatherDesc")[0].GetProperty("value").GetString() ?? "";
                Kind = KindFor(current.GetProperty("weatherCode").GetString());

                if (doc.RootElement.TryGetProperty("nearest_area", out var areas) && areas.GetArrayLength() > 0)
                    Location = areas[0].GetProperty("areaName")[0].GetProperty("value").GetString() ?? "";

                HasData = true;
                _timer.Interval = RefreshInterval;
            }
            catch
            {
                // Offline or rate-limited: keep whatever we had and come back sooner.
                _timer.Interval = RetryInterval;
            }

            Updated?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>Maps a World Weather Online condition code onto one of our drawn icons.</summary>
        private static WeatherKind KindFor(string? code)
        {
            if (!int.TryParse(code, out int c)) return WeatherKind.Cloudy;
            return c switch
            {
                113 => WeatherKind.Clear,
                116 or 119 or 122 => WeatherKind.Cloudy,
                143 or 248 or 260 => WeatherKind.Fog,
                200 or 386 or 389 or 392 or 395 => WeatherKind.Storm,
                227 or 230 or 320 or 323 or 326 or 329 or 332
                    or 335 or 338 or 350 or 368 or 371 or 374
                    or 377 => WeatherKind.Snow,
                _ => WeatherKind.Rain
            };
        }

        public void Dispose()
        {
            _timer.Stop();
            _http?.Dispose();
        }
    }
}
