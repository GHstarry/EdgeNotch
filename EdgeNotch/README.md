# EdgeNotch

A dynamic "island" overlay and taskbar styler for Windows 10/11, written from
scratch in C# / .NET 8 (WPF). It gives you a floating pill at the top of the
screen that expands on hover to show media controls, a clock, battery, and a
few widgets, plus a styler that makes the real Windows taskbar transparent,
blurred, or acrylic.

This is an original implementation built around how these utilities generally
work (a topmost overlay window + the documented `SetWindowCompositionAttribute`
taskbar effect + the system media-session API). It does not contain or derive
from any other app's code or assets.

## Features

**Dynamic notch (top-center overlay)**
- Collapsed pill shows the time and battery; hover to expand.
- **Media**: now-playing title, artist, album art, play/pause, previous, next,
  and a progress bar. Reads the system media session, so it works with Spotify,
  browsers, Groove, and most players that report to Windows.
- **Clock, date & battery**: large clock, date, and a battery chip (with a
  charging indicator).
- **Widgets**: master volume slider + mute, display brightness slider, a
  countdown timer with 5/15/25-minute presets, and a clipboard-history flyout.

**Taskbar styler**
- Modes: Normal, Clear, Transparent, Blur, Acrylic.
- Custom tint color and alpha, with a live preview in Settings.
- Re-applies automatically (Explorer resets the effect on state changes) and
  restores the taskbar to Normal when you exit.

**App**
- Lives in the system tray (double-click for Settings).
- Optional run-at-startup (per-user `Run` key, no admin needed).
- Settings saved to `%AppData%\EdgeNotch\settings.json`.
- Single-instance; runs as `asInvoker` (no elevation).

## Requirements

- Windows 10 version 1809 (build 17763) or later, or Windows 11.
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) with the
  **Windows Desktop** workload (included in the normal Windows SDK installer),
  or Visual Studio 2022 17.8+ with the ".NET desktop development" workload.

## Build & run

From a Developer PowerShell / terminal on Windows:

```powershell
# clone/unzip, then from the repo root:
dotnet build -c Release

# run it:
dotnet run --project src/EdgeNotch

# or produce a framework-dependent exe:
dotnet publish src/EdgeNotch -c Release -r win-x64 --self-contained false `
  -p:PublishSingleFile=true -o publish
# -> publish\EdgeNotch.exe
```

Or open `EdgeNotch.sln` in Visual Studio and press F5.

To start it with Windows automatically, open Settings from the tray icon and
tick "Run at Windows startup" (or just place a shortcut to the exe in
`shell:startup`).

## How it works (short version)

| Piece            | Mechanism |
| ---------------- | --------- |
| Overlay window   | A borderless, topmost, `WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW` layered WPF window. Empty areas use a null background so clicks pass through; only the island is hit-testable. |
| Expand/collapse  | `DoubleAnimation` on the island's width/height, with a short hover-out delay so moving to child controls doesn't collapse it. |
| Media            | `GlobalSystemMediaTransportControlsSessionManager` (read-only now-playing + the standard transport controls). Album art comes from the session thumbnail stream. |
| Volume           | Core Audio `IAudioEndpointVolume` on the default render device. |
| Brightness       | WMI `WmiMonitorBrightness` / `WmiMonitorBrightnessMethods` (laptops and DDC/CI monitors). |
| Battery          | `SystemInformation.PowerStatus`. |
| Clipboard        | `AddClipboardFormatListener` on a message-only window; history is in-memory only and clears on exit. |
| Taskbar effect   | `SetWindowCompositionAttribute` with an `ACCENT_POLICY` applied to `Shell_TrayWnd` and each `Shell_SecondaryTrayWnd`. |

## Project layout

```
src/EdgeNotch/
  App.xaml(.cs)              startup, service wiring, tray events
  Models/AppSettings.cs      serialized settings
  Interop/                   P/Invoke + Core Audio COM
  Services/                  media, battery, audio, brightness, clipboard,
                             taskbar styler, tray, settings, single-instance
  Notch/                     overlay window + view model
  Settings/                  settings window
  Common/                    MVVM helpers + converters
```

## Known limitations / notes

- Because Windows doesn't reserve space for third-party overlays, maximized apps
  won't "wrap around" the notch; it floats on top. Use the top-offset setting
  to nudge it down slightly if it overlaps window controls.
- Blur/Acrylic on the taskbar uses an undocumented-but-widely-used composition
  attribute. On some Windows 11 builds Acrylic can make taskbar drags feel
  laggy; switch to Transparent or Clear if you notice it.
- Brightness control only appears if your display reports support via WMI
  (most laptops do; many desktop monitors over HDMI/DP do not).
- Media controls depend on the player cooperating with the Windows media
  session; a handful of apps don't.

## License

MIT — see [LICENSE](LICENSE).
