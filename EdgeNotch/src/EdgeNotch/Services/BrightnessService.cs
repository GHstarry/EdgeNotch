using System;
using System.Management;

namespace EdgeNotch.Services
{
    /// <summary>
    /// Display brightness via WMI (root\wmi WmiMonitorBrightness). Works on most
    /// laptops and DDC/CI-capable monitors; gracefully reports Supported = false otherwise.
    /// </summary>
    public sealed class BrightnessService
    {
        public bool Supported { get; private set; }
        public int Current { get; private set; } // 0-100

        public void Refresh()
        {
            try
            {
                using var searcher = new ManagementObjectSearcher(
                    "root\\wmi", "SELECT CurrentBrightness FROM WmiMonitorBrightness");
                foreach (ManagementObject mo in searcher.Get())
                {
                    Current = Convert.ToInt32(mo["CurrentBrightness"]);
                    Supported = true;
                    return;
                }
                Supported = false;
            }
            catch
            {
                Supported = false;
            }
        }

        public void SetBrightness(int percent)
        {
            percent = Math.Clamp(percent, 0, 100);
            try
            {
                using var searcher = new ManagementObjectSearcher(
                    "root\\wmi", "SELECT * FROM WmiMonitorBrightnessMethods");
                foreach (ManagementObject mo in searcher.Get())
                {
                    mo.InvokeMethod("WmiSetBrightness", new object[] { (uint)1, (byte)percent });
                    Current = percent;
                    return;
                }
            }
            catch { /* unsupported display: ignore */ }
        }
    }
}
