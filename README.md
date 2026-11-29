<p align="center">
  <img src="assets/icon-256.png" width="128" alt="MacStyle icon">
</p>

<h1 align="center">MacStyle</h1>

<p align="center">
  A native macOS-style desktop for Windows 11: menu bar, Dock, Control Center and Liquid Glass panels,
  built to use almost no battery.
</p>

<p align="center">
  <a href="../../releases/latest"><b>Download the installer</b></a>
</p>

---

## Features

- **Menu bar.** Shows the active app's name, the clock and status icons. Every icon opens its own panel:
  - **Control Center:** Wi-Fi, Bluetooth, battery, Energy Saver, power mode, brightness and volume.
  - **Wi-Fi menu:** an on/off switch, the network list, password entry, and connect/success/wrong-password animations.
  - **Battery panel:** charge, time remaining, power mode and Energy Saver.
  - **Calendar and clock.**
  - **Search:** a Spotlight-style app launcher.
- **Dock.**
  - Pinned apps, running-app indicators and frequently used apps.
  - Smooth magnification and launch bounce.
  - Auto-hides and slides back in from the bottom edge.
  - Works on stacked dual screens such as the ASUS Zenbook Duo: the Dock never leaks onto the second screen.
- **Liquid Glass.** Panels refract and blur what is behind them, with light-catching edges. The glass is computed once when a panel opens, so it costs nothing at rest.
- **Mac-style Alt+Tab** app switcher.
- **Desktop widgets:** clock, calendar, battery and notes, freely placed.
- **Hides the Windows taskbar** while running. The taskbar is restored on exit, on crash recovery and on uninstall.
- **Optional system tweaks:** Snap layouts on/off and free desktop icon placement.

## Battery first

MacStyle is designed to sit at **0% CPU when idle**:

- **No polling.** Everything is event-driven: window events, power notifications and the clock's minute tick.
- **Rendering stops between animations.** The Dock's animation loop runs only while something is moving.
- **Glass blur is computed once per panel open,** never per frame.
- **Panels are reused.** They are prepared once in the background, so they open instantly without rebuilding.
- **Lean runtime settings:** workstation, non-concurrent GC with no background PGO, and ReadyToRun code for a fast start.

## Install

1. Download `MacStyle-Setup-x.y.z.exe` from [Releases](../../releases/latest).
2. Run it. It installs per-user, so no admin rights are needed. The .NET runtime is bundled.
3. Optionally, choose to start MacStyle when you sign in.

**Requirements:** Windows 11 (x64).

**Settings:** click the logo at the far left of the menu bar, then **MacStyle**. From there you can toggle:
- Start at login
- Hide the Windows taskbar
- The glass effect
- Snap
- Alt+Tab
- Widgets

**Uninstall:** use *Settings › Apps* as usual. The uninstaller closes MacStyle and brings the Windows taskbar back.

> **Note:** the user interface is currently in **Turkish**. An English UI is planned. Contributions are welcome.

## Optional scripts

`scripts/` contains two standalone PowerShell scripts. Each one backs up your current settings first and can be undone with `-Restore`:

| Script | What it does |
| --- | --- |
| `battery-optimize.ps1` | Tunes **on-battery only** power settings: display/sleep timeouts, hibernate after long sleep, Wi-Fi/PCIe/USB power saving and the iGPU battery profile. `-Extreme` also disables Turbo Boost on battery. |
| `apply-theme.ps1` | Turns on dark mode and transparency, and generates a dark, macOS-flavoured wallpaper at your screen resolution. |

```powershell
powershell -ExecutionPolicy Bypass -File scripts\battery-optimize.ps1
powershell -ExecutionPolicy Bypass -File scripts\battery-optimize.ps1 -Restore
```

## Build from source

You need:
- [.NET 11 SDK](https://dotnet.microsoft.com/download)
- [Inno Setup 6](https://jrsoftware.org/isinfo.php) (only to build the installer): `winget install JRSoftware.InnoSetup`

```powershell
git clone https://github.com/mustafa-rxf/MacStyle.git
cd MacStyle

# run
dotnet run --project MacStyle -c Release

# build the installer -> dist\MacStyle-Setup-<version>.exe
.\build.ps1
```

Pushing a tag such as `v1.0.1` makes GitHub Actions build the installer and attach it to a new release.

### Project layout

| Path | Contents |
| --- | --- |
| `MacStyle/` | WPF app (C#, .NET 11) |
| `MacStyle/Backdrop.cs` | Screen capture, blur and Liquid Glass refraction |
| `MacStyle/PopupPanel.cs` | Reusable panels: prewarming, open/close animations, outside-click dismiss |
| `MacStyle/DockWindow.xaml.cs` | Dock: magnification, auto-hide, AppBar |
| `installer/MacStyle.iss` | Inno Setup script |
| `scripts/` | Optional battery and theme scripts |

## Disclaimer

MacStyle is an independent project. It is not affiliated with, endorsed by or sponsored by Apple Inc.
macOS is a trademark of Apple Inc. The app ships no Apple artwork; all icons are drawn in code or come from Windows' own fonts.

## License

[MIT](LICENSE)
