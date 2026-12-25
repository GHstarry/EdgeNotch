using System;
using System.IO;
using System.Text.Json;
using EdgeNotch.Models;
using Microsoft.Win32;

namespace EdgeNotch.Services
{
    /// <summary>Loads/saves AppSettings as JSON and manages the HKCU autostart entry.</summary>
    public sealed class SettingsService
    {
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string RunValueName = "EdgeNotch";

        private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

        public string SettingsPath { get; }
        public AppSettings Settings { get; private set; } = new();

        public event EventHandler? Changed;

        public SettingsService()
        {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "EdgeNotch");
            Directory.CreateDirectory(dir);
            SettingsPath = Path.Combine(dir, "settings.json");
        }

        public void Load()
        {
            try
            {
                if (File.Exists(SettingsPath))
                {
                    var json = File.ReadAllText(SettingsPath);
                    var loaded = JsonSerializer.Deserialize<AppSettings>(json);
                    if (loaded != null) Settings = loaded;
                }
            }
            catch
            {
                // Corrupt file: fall back to defaults rather than crashing on startup.
                Settings = new AppSettings();
            }
        }

        public void Save()
        {
            try
            {
                File.WriteAllText(SettingsPath, JsonSerializer.Serialize(Settings, JsonOpts));
            }
            catch { /* best effort */ }
            Changed?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>Writes or removes the per-user Run key to match Settings.RunAtStartup.</summary>
        public void ApplyAutostart()
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true)
                                ?? Registry.CurrentUser.CreateSubKey(RunKey);
                if (key == null) return;

                if (Settings.RunAtStartup)
                {
                    var exe = Environment.ProcessPath;
                    if (!string.IsNullOrEmpty(exe))
                        key.SetValue(RunValueName, "\"" + exe + "\"");
                }
                else
                {
                    if (key.GetValue(RunValueName) != null)
                        key.DeleteValue(RunValueName, throwOnMissingValue: false);
                }
            }
            catch { /* best effort */ }
        }
    }
}
