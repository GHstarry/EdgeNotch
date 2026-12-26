using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using EdgeNotch.Interop;

namespace EdgeNotch.Services
{
    /// <summary>One file parked on the notch. Only the path is persisted; the rest is derived.</summary>
    public sealed class ShelfEntry
    {
        public string Path { get; set; } = "";
        public DateTime Added { get; set; } = DateTime.UtcNow;
    }

    /// <summary>
    /// The notch's file shelf: drop files on the notch, pick them up later from anywhere.
    ///
    /// Kept in its own %AppData%\EdgeNotch\shelf.json rather than settings.json because it's
    /// data the user generates, not configuration they'd ever hand-edit.
    /// </summary>
    public sealed class FileShelfService
    {
        private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

        private readonly string _path;
        private int _max = 20;

        public ObservableCollection<ShelfEntry> Items { get; } = new();

        public event EventHandler? Changed;

        public FileShelfService()
        {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "EdgeNotch");
            Directory.CreateDirectory(dir);
            _path = Path.Combine(dir, "shelf.json");
        }

        public void SetMax(int max)
        {
            _max = Math.Clamp(max, 1, 100);
            if (Trim()) Save();
        }

        /// <summary>
        /// Reads the shelf back, dropping anything that has since been moved or deleted --
        /// a chip that can't open anything is worse than no chip.
        /// </summary>
        public void Load()
        {
            try
            {
                if (!File.Exists(_path)) return;
                var saved = JsonSerializer.Deserialize<List<ShelfEntry>>(File.ReadAllText(_path));
                if (saved == null) return;

                Items.Clear();
                foreach (var e in saved)
                {
                    if (string.IsNullOrWhiteSpace(e.Path)) continue;
                    if (!Exists(e.Path)) continue;
                    Items.Add(e);
                }
                Trim();
            }
            catch { /* a corrupt shelf shouldn't stop the app starting */ }
            Changed?.Invoke(this, EventArgs.Empty);
        }

        public void Save()
        {
            try { File.WriteAllText(_path, JsonSerializer.Serialize(Items, JsonOpts)); }
            catch { }
        }

        /// <summary>Returns how many were actually new, so the caller can tell a no-op drop.</summary>
        public int Add(IEnumerable<string> paths)
        {
            int added = 0;
            foreach (var raw in paths)
            {
                var path = Normalize(raw);
                if (path == null || !Exists(path)) continue;

                // Re-dropping something already on the shelf bumps it to the front rather
                // than making a second chip for the same file.
                var existing = Items.FirstOrDefault(i => Same(i.Path, path));
                if (existing != null) { Items.Remove(existing); Items.Insert(0, existing); continue; }

                Items.Insert(0, new ShelfEntry { Path = path, Added = DateTime.UtcNow });
                added++;
            }

            if (added > 0 || Items.Count > _max) { Trim(); Save(); Changed?.Invoke(this, EventArgs.Empty); }
            return added;
        }

        /// <summary>Takes the file off the shelf. The file itself is left exactly where it is.</summary>
        public void Remove(string path)
        {
            var hit = Items.FirstOrDefault(i => Same(i.Path, path));
            if (hit == null) return;
            Items.Remove(hit);
            Save();
            Changed?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>
        /// Sends the file to the Recycle Bin and takes it off the shelf -- the point being that
        /// you never have to go and find it first.
        ///
        /// FOF_ALLOWUNDO keeps it recoverable; FOF_WANTNUKEWARNING is what makes Windows still
        /// speak up in the cases where it CAN'T recycle (too big for the bin, a network or
        /// removable volume with no bin) and would otherwise delete outright, silently.
        /// </summary>
        public bool Delete(string path, IntPtr owner)
        {
            var normalized = Normalize(path);
            if (normalized == null) return false;

            if (!Exists(normalized))
            {
                // Already gone from disk; just clear the stale chip.
                Remove(normalized);
                return true;
            }

            try
            {
                var op = new ShellInterop.SHFILEOPSTRUCT
                {
                    hwnd = owner,
                    wFunc = ShellInterop.FO_DELETE,
                    pFrom = normalized + "\0", // the marshaller adds the second terminator
                    fFlags = ShellInterop.FOF_ALLOWUNDO | ShellInterop.FOF_WANTNUKEWARNING
                };

                int rc = ShellInterop.SHFileOperation(ref op);
                if (rc != 0 || op.fAnyOperationsAborted) return false;
            }
            catch { return false; }

            Remove(normalized);
            return true;
        }

        /// <summary>Hands the file to whatever Windows says should open it.</summary>
        public void Open(string path)
        {
            try
            {
                if (!Exists(path)) { Remove(path); return; }
                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            }
            catch { }
        }

        /// <summary>Opens Explorer with the file selected, for when the shelf isn't enough.</summary>
        public void RevealInExplorer(string path)
        {
            try
            {
                if (!Exists(path)) { Remove(path); return; }
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"")
                {
                    UseShellExecute = true
                });
            }
            catch { }
        }

        /// <summary>Drops entries whose file has disappeared behind our back.</summary>
        public void PruneMissing()
        {
            var gone = Items.Where(i => !Exists(i.Path)).ToList();
            if (gone.Count == 0) return;
            foreach (var e in gone) Items.Remove(e);
            Save();
            Changed?.Invoke(this, EventArgs.Empty);
        }

        private bool Trim()
        {
            bool changed = false;
            while (Items.Count > _max) { Items.RemoveAt(Items.Count - 1); changed = true; }
            return changed;
        }

        private static bool Exists(string path) => File.Exists(path) || Directory.Exists(path);

        private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        private static string? Normalize(string raw)
        {
            try { return string.IsNullOrWhiteSpace(raw) ? null : Path.GetFullPath(raw.Trim()); }
            catch { return null; }
        }
    }
}
