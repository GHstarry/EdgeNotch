using System;
using System.IO;
using System.Windows.Media;
using EdgeNotch.Common;

namespace EdgeNotch.Notch
{
    /// <summary>One chip on the notch's file shelf.</summary>
    public sealed class ShelfItem : ObservableObject
    {
        public ShelfItem(string path)
        {
            Path = path;
            IsFolder = Directory.Exists(path);
            Name = System.IO.Path.GetFileName(path.TrimEnd(System.IO.Path.DirectorySeparatorChar));
            if (string.IsNullOrEmpty(Name)) Name = path; // a drive root has no file name

            try
            {
                var info = new FileInfo(path);
                SizeText = IsFolder ? "Folder" : Format(info.Length);
            }
            catch { SizeText = ""; }
        }

        public string Path { get; }
        public string Name { get; }
        public bool IsFolder { get; }
        public string SizeText { get; }

        /// <summary>Shown as a tooltip, where the full path is useful but too long to display.</summary>
        public string Tooltip => string.IsNullOrEmpty(SizeText) ? Path : $"{Path}\n{SizeText}";

        private ImageSource? _icon;
        public ImageSource? Icon { get => _icon; set => Set(ref _icon, value); }

        private static string Format(long bytes)
        {
            string[] units = { "B", "KB", "MB", "GB", "TB" };
            double v = bytes;
            int u = 0;
            while (v >= 1024 && u < units.Length - 1) { v /= 1024; u++; }
            return u == 0 ? $"{bytes} B" : $"{v:0.#} {units[u]}";
        }
    }
}
