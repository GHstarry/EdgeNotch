using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;

namespace EdgeNotch.Services
{
    /// <summary>
    /// Reads the taskbar's pinned shortcuts from the Quick Launch folder Explorer keeps them in.
    ///
    /// Known gap: packaged/Store apps (and anything pinned through the newer cloud-synced
    /// store) don't appear here as .lnk files, so they only show up in the dock once running.
    /// </summary>
    public sealed class PinnedAppsService : IDisposable
    {
        private readonly string _folder;
        private readonly ConcurrentDictionary<string, string?> _targetCache = new(StringComparer.OrdinalIgnoreCase);
        private FileSystemWatcher? _watcher;

        public event EventHandler? Changed;

        public PinnedAppsService()
        {
            _folder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                @"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar");
        }

        public void Start()
        {
            try
            {
                if (!Directory.Exists(_folder)) return;
                _watcher = new FileSystemWatcher(_folder, "*.lnk")
                {
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite,
                    EnableRaisingEvents = true
                };
                _watcher.Created += OnChanged;
                _watcher.Deleted += OnChanged;
                _watcher.Renamed += OnChanged;
                _watcher.Changed += OnChanged;
            }
            catch { /* without the watcher the list just won't live-update */ }
        }

        private void OnChanged(object sender, FileSystemEventArgs e) => Changed?.Invoke(this, EventArgs.Empty);

        /// <summary>The pinned shortcuts, in a stable alphabetical order.</summary>
        public IReadOnlyList<string> GetPinnedShortcuts()
        {
            try
            {
                if (!Directory.Exists(_folder)) return Array.Empty<string>();
                return Directory.GetFiles(_folder, "*.lnk")
                    .OrderBy(p => Path.GetFileNameWithoutExtension(p), StringComparer.OrdinalIgnoreCase)
                    .ToArray();
            }
            catch { return Array.Empty<string>(); }
        }

        /// <summary>
        /// The executable a shortcut points at, used to tell whether a pin is already running.
        /// Returns null for packaged-app shortcuts, which have no plain target path.
        /// Must be called on an STA thread.
        /// </summary>
        public string? ResolveTarget(string shortcutPath)
        {
            if (_targetCache.TryGetValue(shortcutPath, out var cached)) return cached;

            string? target = null;
            try
            {
                var link = (Interop.ShellInterop.IShellLinkW)new Interop.ShellInterop.ShellLink();
                ((Interop.ShellInterop.IPersistFile)link).Load(shortcutPath, 0);
                var sb = new StringBuilder(1024);
                link.GetPath(sb, sb.Capacity, IntPtr.Zero, 0);
                var path = sb.ToString();
                if (!string.IsNullOrWhiteSpace(path)) target = path;
            }
            catch { }

            _targetCache[shortcutPath] = target;
            return target;
        }

        /// <summary>Launches a shortcut. ShellExecute resolves the .lnk, so we never have to.</summary>
        public static void Launch(string shortcutPath)
        {
            try
            {
                Process.Start(new ProcessStartInfo(shortcutPath) { UseShellExecute = true });
            }
            catch { /* a missing target shouldn't take the dock down */ }
        }

        public void Dispose()
        {
            try
            {
                if (_watcher != null)
                {
                    _watcher.EnableRaisingEvents = false;
                    _watcher.Dispose();
                    _watcher = null;
                }
            }
            catch { }
        }
    }
}
