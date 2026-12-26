using System.Collections.Generic;
using System.ComponentModel;

namespace EdgeNotch.Models
{
    /// <summary>What makes the notch drop down out of the top edge.</summary>
    public enum NotchExpandTrigger
    {
        Hover,       // point at it
        Click,       // click to open, click to close
        HoverOrClick // hover opens it; a click pins it open until clicked again
    }

    /// <summary>Which palette the notch, dock and settings window draw themselves with.</summary>
    public enum AppTheme
    {
        Dark,       // the original: near-black glass with a little wallpaper showing through
        OledBlack,  // fully opaque #000000, so OLED pixels are genuinely off
        Light,      // light frosted glass
        Slate,      // cool blue-grey glass
        Dusk,       // warm plum glass
        Sepia,      // warm paper
        Transparent // see-through; the rim and shadow carry the shape
    }

    public enum TaskbarMode
    {
        Normal,      // leave the taskbar alone
        Clear,       // fully transparent
        Transparent, // transparent tint (gradient)
        Blur,        // blur-behind
        Acrylic      // acrylic blur (Fluent)
    }

    /// <summary>Serialized to %AppData%\EdgeNotch\settings.json. Plain POCO so System.Text.Json just works.</summary>
    public sealed class AppSettings
    {
        // General
        public bool RunAtStartup { get; set; } = false;
        public AppTheme Theme { get; set; } = AppTheme.Dark;

        /// <summary>
        /// Overrides whichever accent the chosen theme ships with, as "#AARRGGBB".
        /// null leaves the theme's own accent alone.
        /// </summary>
        public string? AccentColor { get; set; }
        public bool ShowNotch { get; set; } = true;

        // Notch modules
        public bool ModuleMedia { get; set; } = true;
        public bool ModuleClock { get; set; } = true;
        public bool ModuleWidgets { get; set; } = true;        // volume + brightness + timer

        /// <summary>
        /// Put the track and how far through it is on the closed notch, in place of the clock.
        /// Only applies while something is actually playing; otherwise the clock stays.
        /// </summary>
        public bool CollapsedMedia { get; set; } = true;

        /// <summary>The closed notch grows to this while it's showing a track.</summary>
        public double NotchCollapsedMediaWidth { get; set; } = 300;
        public double NotchCollapsedMediaHeight { get; set; } = 48;
        public bool Use24HourClock { get; set; } = false;

        /// <summary>Drop files on the notch to park them; they're kept in shelf.json.</summary>
        public bool ModuleFileShelf { get; set; } = true;
        public int FileShelfMax { get; set; } = 20;

        // Notch placement / sizing
        public int NotchMonitorIndex { get; set; } = 0;        // 0 = primary
        public double NotchCollapsedWidth { get; set; } = 200;

        /// <summary>
        /// Height of the idle sliver. Below ~24px the clock is hidden rather than
        /// clipped, leaving a bare tab hanging off the top edge.
        /// </summary>
        public double NotchCollapsedHeight { get; set; } = 34;
        public double NotchExpandedWidth { get; set; } = 420;
        public double NotchExpandedHeight { get; set; } = 190;

        public NotchExpandTrigger NotchExpandTrigger { get; set; } = NotchExpandTrigger.Hover;

        /// <summary>
        /// Merged into the top edge of the screen. Drag the notch away from the edge to float
        /// it; drag it back up and it re-docks.
        /// </summary>
        public bool NotchDocked { get; set; } = true;

        /// <summary>
        /// Where the user dragged the notch to, in screen pixels. The horizontal anchor is the
        /// island's centre, not its left edge, so it still grows symmetrically when it opens.
        /// null means "never moved": centre it on the monitor, at the top.
        /// </summary>
        public int? NotchCenterX { get; set; }
        public int? NotchTop { get; set; }

        // Dock (floating replacement taskbar). Opt-in: with ShowDock off nothing below has any effect.
        public bool ShowDock { get; set; } = false;
        public bool DockAutoHideRealTaskbar { get; set; } = true;
        /// <summary>
        /// Monitors that get a dock, by index. Empty means "just DockMonitorIndex", which is
        /// how settings written before multi-monitor support are carried forward.
        /// </summary>
        public List<int> DockMonitors { get; set; } = new();

        /// <summary>Primary monitor the dock uses when DockMonitors is empty.</summary>
        public int DockMonitorIndex { get; set; } = 0;

        /// <summary>
        /// Show only the windows that live on the same monitor as the dock showing them.
        /// Pinned apps always appear on every dock, matching how Windows does it.
        /// </summary>
        public bool DockOnlyThisMonitorApps { get; set; } = false;
        /// <summary>Fade the dock out while the auto-hidden taskbar is revealed, so they don't overlap.</summary>
        public bool DockHideWhenTaskbarVisible { get; set; } = true;
        public bool DockShowPinnedApps { get; set; } = true;

        /// <summary>
        /// Monitors whose dock shows pinned apps, by index. null means "not configured", i.e.
        /// every dock shows them; an empty list means none do. The distinction matters because
        /// unticking every monitor has to be different from never having touched the setting.
        /// </summary>
        public List<int>? DockPinnedAppMonitors { get; set; }

        /// <summary>
        /// Monitors showing the left widgets pill, and the right tray pill. Same convention as
        /// DockPinnedAppMonitors: null is "not configured" (show everywhere), empty is "nowhere".
        /// </summary>
        public List<int>? DockWidgetPillMonitors { get; set; }
        public List<int>? DockTrayPillMonitors { get; set; }
        public bool DockShowRunningWindows { get; set; } = true;

        /// <summary>
        /// Dock icon order after the user has dragged things around, as item keys. Only pinned
        /// entries are kept: a running window's key is its HWND, which is meaningless once the
        /// app restarts.
        /// </summary>
        public List<string> DockItemOrder { get; set; } = new();

        // Dock widget modules (the left pill). Weather is the only part of EdgeNotch that
        // reaches the network, and wttr.in locates you by IP, so it stays off by default.
        public bool DockModuleSystemMonitor { get; set; } = true;
        public bool DockModuleWeather { get; set; } = false;
        public double DockPillHeight { get; set; } = 48;
        public double DockIconSize { get; set; } = 32;
        public int DockBottomMargin { get; set; } = 10;
        public int DockSideMargin { get; set; } = 16;

        // Taskbar styler
        public TaskbarMode TaskbarMode { get; set; } = TaskbarMode.Acrylic;
        public bool TaskbarStyleOnlyWhenNoWindowMaximized { get; set; } = false;
        // Tint color as ARGB bytes (A applied as the overlay alpha).
        public byte TintA { get; set; } = 110;
        public byte TintR { get; set; } = 18;
        public byte TintG { get; set; } = 18;
        public byte TintB { get; set; } = 22;
    }
}
