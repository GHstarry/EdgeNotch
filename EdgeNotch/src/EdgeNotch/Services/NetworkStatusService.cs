using System;
using System.Linq;
using System.Net.NetworkInformation;
using System.Windows.Threading;

namespace EdgeNotch.Services
{
    public enum NetworkState { Disconnected, Wired, Wireless }

    /// <summary>
    /// Connection state for the dock's network indicator. Mirrors what the taskbar icon
    /// conveys; the SSID and the controls live in the Quick Settings flyout, which the
    /// dock's gear button opens.
    /// </summary>
    public sealed class NetworkStatusService : IDisposable
    {
        private readonly DispatcherTimer _poll;

        public NetworkState State { get; private set; } = NetworkState.Disconnected;
        public string Description { get; private set; } = "No network";

        public event EventHandler? Updated;

        public NetworkStatusService()
        {
            // Backstop: the change events are reliable for link up/down but can miss
            // transitions like a captive portal dropping the route.
            _poll = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
            _poll.Tick += (_, _) => Refresh();
        }

        public void Start()
        {
            NetworkChange.NetworkAddressChanged += OnNetworkChanged;
            NetworkChange.NetworkAvailabilityChanged += OnNetworkChanged;
            Refresh();
            _poll.Start();
        }

        private void OnNetworkChanged(object? sender, EventArgs e) => Refresh();

        public void Refresh()
        {
            try
            {
                var live = NetworkInterface.GetAllNetworkInterfaces()
                    .Where(n => n.OperationalStatus == OperationalStatus.Up
                             && n.NetworkInterfaceType != NetworkInterfaceType.Loopback
                             && n.NetworkInterfaceType != NetworkInterfaceType.Tunnel
                             && n.GetIPProperties().GatewayAddresses.Count > 0)
                    .ToList();

                var wifi = live.FirstOrDefault(n => n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211);
                var chosen = wifi ?? live.FirstOrDefault();

                var state = chosen == null ? NetworkState.Disconnected
                    : chosen.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ? NetworkState.Wireless
                    : NetworkState.Wired;
                var desc = chosen?.Name ?? "No network";

                if (state == State && desc == Description) return;
                State = state;
                Description = desc;
                Updated?.Invoke(this, EventArgs.Empty);
            }
            catch { }
        }

        public void Dispose()
        {
            _poll.Stop();
            try
            {
                NetworkChange.NetworkAddressChanged -= OnNetworkChanged;
                NetworkChange.NetworkAvailabilityChanged -= OnNetworkChanged;
            }
            catch { }
        }
    }
}
