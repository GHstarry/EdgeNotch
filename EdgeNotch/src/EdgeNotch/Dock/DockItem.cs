using System;
using System.Windows.Media;
using EdgeNotch.Common;

namespace EdgeNotch.Dock
{
    public enum DockItemKind
    {
        Pin,    // a pinned shortcut; click launches it
        Window  // an open window; click focuses or minimises it
    }

    /// <summary>One button in the dock's centre pill.</summary>
    public sealed class DockItem : ObservableObject
    {
        public DockItemKind Kind { get; init; }

        /// <summary>Stable identity used to diff the list across refreshes.</summary>
        public string Key { get; init; } = "";

        /// <summary>For pins: the .lnk to shell-execute.</summary>
        public string? LaunchPath { get; init; }

        private IntPtr _hwnd;
        public IntPtr Hwnd { get => _hwnd; set => Set(ref _hwnd, value); }

        private string _title = "";
        public string Title { get => _title; set => Set(ref _title, value); }

        private ImageSource? _icon;
        public ImageSource? Icon { get => _icon; set => Set(ref _icon, value); }

        /// <summary>True when this item's window is the foreground window.</summary>
        private bool _isActive;
        public bool IsActive { get => _isActive; set => Set(ref _isActive, value); }

        /// <summary>True when a pin has at least one window open.</summary>
        private bool _isRunning;
        public bool IsRunning { get => _isRunning; set => Set(ref _isRunning, value); }
    }
}
