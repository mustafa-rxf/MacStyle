<p align="center">
  <img src="assets/icon-256.png" width="128" alt="MacStyle icon">
</p>

<h1 align="center">MacStyle</h1>

<p align="center">
  A native macOS-style desktop for Windows 10 and 11: menu bar, Dock, Control Center and Liquid Glass panels,
  built to use almost no battery.
</p>

<p align="center">
  <a href="../../releases/latest"><b>Download the installer</b></a>
</p>

<p align="center">
  <img src="docs/screenshots/hero.jpg" alt="MacStyle desktop with the menu bar, Control Center, desktop widgets and the Dock">
</p>

---

## Features

- **Menu bar.** Shows the active app's name, the clock and status icons. Every icon opens its own panel:
  - **Control Center:** Wi-Fi, Bluetooth, battery, Energy Saver, power mode, brightness and volume.
  - **Wi-Fi menu:** an on/off switch, the network list, password entry, and connect/success/wrong-password animations.
  - **Battery panel:** charge, time remaining, power mode and Energy Saver.
  - **Notification Center:** click the clock. Your Windows notifications as cards (click to open the app, hover to dismiss, *Temizle* to clear all), with calendar, weather and system widgets below. The list is only read while the panel is open.
  - **Search:** a Spotlight-style launcher for apps (including Steam games), settings, quick math, files and the web.
- **Dock.**
  - Pinned apps, running-app indicators and frequently used apps. Everything pinned to the Windows taskbar (including Store apps and Edge sites) is pinned to the Dock as well.
  - Smooth magnification and launch bounce.
  - Appears when you are on the desktop and slides away as soon as an app opens. Bring it back by moving the pointer to the bottom edge (a wider trigger zone is used when a second screen sits below).
  - Works on stacked dual screens such as the ASUS Zenbook Duo: the Dock never leaks onto the second screen.
- **Liquid Glass.** Panels refract and blur what is behind them, with light-catching edges. While a panel is open, the glass follows whatever moves behind it (video, scrolling, dragged windows) and slows down on its own when nothing changes. Bright content behind the glass is toned down so white text stays readable.
- **Tray icons in the menu bar.** Discord, Steam, antivirus and safe USB removal: click, double-click and right-click behave as they do on the taskbar. Windows 11 22H2 and later no longer expose these icons, so a button briefly shows the real taskbar there.
- **Keyboard language** in the menu bar when more than one layout is installed.
- **Dock extras:** live window previews on hover, recent files on right-click, a bounce when an app wants attention, and unread counts and progress for apps that show them in the window title.
- **Sound:** pick the output device and set the volume of each app in Control Center.
- **Genie effect:** a minimized window bends and flows into its Dock icon, and flows back out when you click it. Works with the window's own minimize button and with the Dock. Windows opened as administrator keep the normal Windows animation.
- **Dynamic Island** in the middle of the menu bar: the playing song with controls, a countdown timer, running downloads, notifications, focus changes and charging. Click it to expand. It hides in full-screen apps and can be turned off in Settings.
- **Mission Control** (Win+Tab, Alt+F3, a hot corner or the logo menu): all open windows side by side as live previews. Click one to bring it forward.
- **Hot corners:** pick an action for each screen corner (Mission Control, desktop, Launchpad, Notification Center, clipboard, lock, sleep). Ignored in full-screen apps and while dragging.
- **Quick Look:** select a file in File Explorer or on the desktop and press Space to preview pictures, video, music, PDF, text, zip contents and folders. Arrow keys move to the next file.
- **Clipboard history** (Alt+V): text, pictures and files you copied, kept in memory only and never written to disk. Items that password managers mark as private are skipped.
- **Focus modes:** Do Not Disturb, Study, Gaming and Sleep, with an optional end time. Banners are held back and stay in Notification Center.
- **Dynamic wallpaper:** the coast wallpaper changes through morning, day, evening and night, using real sunrise and sunset times when a weather city is set.
- **Speed and cleanup** (logo menu): old PC mode, Windows tweaks, startup apps and temporary files. Every setting is backed up first and can be undone.
- **Mac-style Alt+Tab** app switcher.
- **Downloads stack** next to the Trash: your latest downloads in a glass panel above the Dock (click to open, right-click to show in folder).
- **Trash panel:** click the Trash in the Dock to see what you deleted last, put it back or empty the bin.
- **Mac-style notifications:** new notifications slide in at the top right under the menu bar, like macOS (click to open the app, hover for ✕). Windows' own bottom-right banners are hidden with Do Not Disturb (alarms only); your previous setting comes back when MacStyle closes. New notifications are noticed through the shell's notification counter, without polling. Turn off with *Mac tarzı bildirimler* in the logo menu → MacStyle.
- **Launchpad:** the first icon in the Dock. All your apps in a full-screen grid over the blurred wallpaper, with pages (scroll, arrow keys or the dots) and type-to-filter search.
- **Desktop widgets:** clock, calendar, battery, notes, weather (any city, via Open-Meteo, no API key) and system (CPU, memory, disk), freely placed.
- **Now Playing widget with lyrics:** cover, progress and controls for Spotify, YouTube or any media app, with time-synced lyrics from [LRCLIB](https://lrclib.net) that scroll like Apple Music. It shrinks when a song has no lyrics, and lyrics can be turned off from its right-click menu.
- **Fourteen original wallpapers** in the spirit of macOS (folded colour waves, a glowing flower, a mountain lake, green hills and more), with thumbnails in the logo menu under *Duvar Kağıdı*. You can also pick your own picture there.
- **Mac lock screen without Windhawk** (turn on *Mac tarzı kilit ekranı*): when the screen locks, MacStyle loads a small DLL (`native/LockScreen`) into the Windows lock screen app that centers a big clock under the date and hides widgets and dimming. XAML interfaces are generated from Windows.winmd (`native/gen`).
- **Mac lock screen mod for Windhawk** (`windhawk/macstyle-lockscreen.wh.cpp`, Windows 10 and 11): the date above a big centered clock, widgets and dimming removed. Copy it from the logo menu → MacStyle → *Mac Kilit Ekranı ve Menüler*, then paste it into a new mod in [Windhawk](https://windhawk.net).
- **Mac-style lock screen** (optional): the lock screen shows your desktop wallpaper and follows it when it changes, with Spotlight images and tips turned off. Your previous lock screen settings are restored when you turn it off.
- **Hides the Windows taskbar** while running. The taskbar is restored on exit, on crash recovery and on uninstall.
- **Optional system tweaks:** Snap layouts on/off and free desktop icon placement.
- **Automatic updates** from GitHub Releases. New versions download in the background, are checked against their SHA-256 digest and install silently while you are away from the keyboard.

## Screenshots

| Wi-Fi menu | Battery | Calendar |
| :---: | :---: | :---: |
| <img src="docs/screenshots/wifi.jpg" alt="Wi-Fi menu with an on/off switch and nearby networks"> | <img src="docs/screenshots/battery.jpg" alt="Battery panel with power mode, battery health and energy use"> | <img src="docs/screenshots/calendar.jpg" alt="Calendar panel with the date and time"> |

| Spotlight-style search | Mac-style Alt+Tab |
| :---: | :---: |
| <img src="docs/screenshots/search.jpg" alt="Search panel listing apps, settings, files and web results"> | <img src="docs/screenshots/switcher.jpg" alt="App switcher above the Dock"> |

## Battery first

MacStyle is designed to sit at **0% CPU when idle**:

- **Event-driven.** Window events, power notifications and the clock's minute tick. The only sampling is the live glass, and only while glass is on screen over an app window.
- **Rendering stops between animations.** The Dock's animation loop runs only while something is moving.
- **Glass is redrawn only when the picture behind it changes.** The blur is computed off the UI thread, and energy saver slows it down further.
- **Panels are reused.** They are prepared once in the background, so they open instantly without rebuilding.
- **Lean runtime settings:** workstation, non-concurrent GC with no background PGO, and ReadyToRun code for a fast start.
- **Update checks piggyback on the clock.** At most one small request an hour, only while the screen is on. GitHub answers "not modified" when nothing changed.

## Install

1. Download `MacStyle-Setup-x.y.z.exe` from [Releases](../../releases/latest).
2. Run it. It installs per-user, so no admin rights are needed. The .NET runtime is bundled.
3. Optionally, choose to start MacStyle when you sign in.

**Requirements:** Windows 10 (version 1809 or later) or Windows 11, x64. On Windows 10 the panels use Segoe UI and Segoe MDL2 icons, since the Windows 11 fonts are missing.

**Settings:** click the logo at the far left of the menu bar, then **MacStyle**. From there you can toggle:
- Start at login
- Hide the Windows taskbar
- The glass effect
- Snap
- Alt+Tab
- Widgets
- Mac-style lock screen
- Automatic updates, or check for updates right away

**Updates:** an installed copy updates itself. When a new release appears it is downloaded in the background and installed once the computer has been idle for a couple of minutes, or at the next sign-in. MacStyle restarts by itself, keeping your settings.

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

Pushing a tag such as `v1.0.2` makes GitHub Actions build the installer and publish a new release. Installed copies pick it up automatically.

The screenshots above are rendered by the app itself on a generated wallpaper. Nothing is shown on screen and sample Wi-Fi names are used:

```powershell
python tools\showcase-wallpaper.py wall.png 2880 1800   # needs Pillow
MacStyle\bin\Release\net11.0-windows10.0.22621.0\win-x64\MacStyle.exe --showcase out wall.png
```

### Project layout

| Path | Contents |
| --- | --- |
| `MacStyle/` | WPF app (C#, .NET 11) |
| `MacStyle/Backdrop.cs` | Screen capture, blur and Liquid Glass refraction |
| `MacStyle/PopupPanel.cs` | Reusable panels: prewarming, open/close animations, outside-click dismiss |
| `MacStyle/DockWindow.xaml.cs` | Dock: magnification, auto-hide, AppBar |
| `MacStyle/Updater.cs` | Automatic updates from GitHub Releases |
| `MacStyle/Showcase.cs` | Renders the README screenshots |
| `installer/MacStyle.iss` | Inno Setup script |
| `scripts/` | Optional battery and theme scripts |
| `MacStyle/Wallpapers/` | Bundled wallpapers (generated by `tools/wallpapers.py`) |
| `tools/` | Wallpaper generators for the app and the screenshots |

## Disclaimer

MacStyle is an independent project. It is not affiliated with, endorsed by or sponsored by Apple Inc.
macOS is a trademark of Apple Inc. The app ships no Apple artwork; all icons are drawn in code or come from Windows' own fonts.

## License

[MIT](LICENSE)
