using System;
using System.Windows.Forms;
using System.Windows.Threading;

namespace EdgeNotch.Services
{
    /// <summary>Polls Windows power status for battery percent and charging state.</summary>
    public sealed class BatteryService : IDisposable
    {
        private readonly DispatcherTimer _timer;

        public int Percent { get; private set; }     // 0-100, or -1 if unknown / no battery
        public bool Charging { get; private set; }
        public bool HasBattery { get; private set; }

        public event EventHandler? Updated;

        public BatteryService()
        {
            _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
            _timer.Tick += (_, _) => Refresh();
        }

        public void Start()
        {
            Refresh();
            _timer.Start();
        }

        public void Refresh()
        {
            var ps = SystemInformation.PowerStatus;
            HasBattery = ps.BatteryChargeStatus != BatteryChargeStatus.NoSystemBattery
                         && ps.BatteryChargeStatus != BatteryChargeStatus.Unknown;

            Percent = HasBattery ? (int)Math.Round(ps.BatteryLifePercent * 100) : -1;
            Charging = ps.PowerLineStatus == PowerLineStatus.Online;

            Updated?.Invoke(this, EventArgs.Empty);
        }

        public void Dispose() => _timer.Stop();
    }
}
