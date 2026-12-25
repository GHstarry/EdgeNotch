using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Windows.Threading;
using EdgeNotch.Interop;

namespace EdgeNotch.Services
{
    /// <summary>
    /// CPU / memory / network / disk for the dock's monitor widget. Everything here comes
    /// from cheap Win32 calls rather than PerformanceCounter, which is slow to initialise
    /// and would stall the dock on first paint.
    /// </summary>
    public sealed class SystemMonitorService : IDisposable
    {
        private const int HistoryLength = 40;

        private readonly DispatcherTimer _timer;

        private long _prevIdle, _prevKernel, _prevUser;
        private long _prevRx, _prevTx;
        private DateTime _prevSample = DateTime.MinValue;

        public double CpuPercent { get; private set; }
        public double MemoryPercent { get; private set; }
        public ulong MemoryUsedBytes { get; private set; }
        public ulong MemoryTotalBytes { get; private set; }

        /// <summary>Bytes per second since the last sample.</summary>
        public double NetworkDownBps { get; private set; }
        public double NetworkUpBps { get; private set; }

        public ulong DiskFreeBytes { get; private set; }
        public ulong DiskTotalBytes { get; private set; }

        public IReadOnlyList<double> CpuHistory => _cpuHistory;
        public IReadOnlyList<double> MemoryHistory => _memHistory;

        private readonly List<double> _cpuHistory = new();
        private readonly List<double> _memHistory = new();

        public event EventHandler? Updated;

        public SystemMonitorService()
        {
            _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _timer.Tick += (_, _) => Sample();
        }

        public void Start()
        {
            Sample(); // primes the deltas; the first reading is discarded
            _timer.Start();
        }

        private void Sample()
        {
            try
            {
                SampleCpu();
                SampleMemory();
                SampleNetwork();
                SampleDisk();

                Push(_cpuHistory, CpuPercent);
                Push(_memHistory, MemoryPercent);

                Updated?.Invoke(this, EventArgs.Empty);
            }
            catch { /* a bad sample just leaves the previous numbers up */ }
        }

        private static void Push(List<double> history, double value)
        {
            history.Add(value);
            if (history.Count > HistoryLength) history.RemoveAt(0);
        }

        private void SampleCpu()
        {
            if (!NativeMethods.GetSystemTimes(out long idle, out long kernel, out long user)) return;

            if (_prevKernel != 0 || _prevUser != 0)
            {
                long idleDelta = idle - _prevIdle;
                long totalDelta = (kernel - _prevKernel) + (user - _prevUser);
                if (totalDelta > 0)
                    CpuPercent = Math.Clamp(100.0 * (totalDelta - idleDelta) / totalDelta, 0, 100);
            }

            _prevIdle = idle;
            _prevKernel = kernel;
            _prevUser = user;
        }

        private void SampleMemory()
        {
            var mem = new NativeMethods.MEMORYSTATUSEX
            {
                dwLength = (uint)System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.MEMORYSTATUSEX>()
            };
            if (!NativeMethods.GlobalMemoryStatusEx(ref mem)) return;

            MemoryPercent = mem.dwMemoryLoad;
            MemoryTotalBytes = mem.ullTotalPhys;
            MemoryUsedBytes = mem.ullTotalPhys - mem.ullAvailPhys;
        }

        private void SampleNetwork()
        {
            long rx = 0, tx = 0;
            foreach (var n in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (n.OperationalStatus != OperationalStatus.Up) continue;
                if (n.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
                var s = n.GetIPv4Statistics();
                rx += s.BytesReceived;
                tx += s.BytesSent;
            }

            var now = DateTime.UtcNow;
            if (_prevSample != DateTime.MinValue)
            {
                double seconds = (now - _prevSample).TotalSeconds;
                if (seconds > 0.1)
                {
                    NetworkDownBps = Math.Max(0, (rx - _prevRx) / seconds);
                    NetworkUpBps = Math.Max(0, (tx - _prevTx) / seconds);
                }
            }

            _prevRx = rx;
            _prevTx = tx;
            _prevSample = now;
        }

        private void SampleDisk()
        {
            var sysDrive = Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows)) ?? "C:\\";
            var drive = DriveInfo.GetDrives().FirstOrDefault(d =>
                d.IsReady && string.Equals(d.Name, sysDrive, StringComparison.OrdinalIgnoreCase));
            if (drive == null) return;

            DiskFreeBytes = (ulong)drive.AvailableFreeSpace;
            DiskTotalBytes = (ulong)drive.TotalSize;
        }

        /// <summary>Short human-readable byte size, e.g. "3.4 GB".</summary>
        public static string FormatBytes(double bytes)
        {
            string[] units = { "B", "KB", "MB", "GB", "TB" };
            int i = 0;
            while (bytes >= 1024 && i < units.Length - 1) { bytes /= 1024; i++; }
            return bytes >= 100 || i == 0 ? $"{bytes:0} {units[i]}" : $"{bytes:0.0} {units[i]}";
        }

        public void Dispose() => _timer.Stop();
    }
}
