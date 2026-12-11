# VirtuaSwitcher

<img src="Resources/icon.png" alt="VirtuaSwitcher" width="96">

A lightweight Windows system tray application for switching between display and audio presets — designed for setups where you regularly switch between multiple monitor arrangements (e.g., a desktop workstation and a TV).

[![Release](https://github.com/masonkuck/VirtuaSwitcher/actions/workflows/release.yml/badge.svg)](https://github.com/masonkuck/VirtuaSwitcher/actions/workflows/release.yml)
[![Pre-Release](https://github.com/masonkuck/VirtuaSwitcher/actions/workflows/prerelease.yml/badge.svg)](https://github.com/masonkuck/VirtuaSwitcher/actions/workflows/prerelease.yml)
## Features

- **Display presets**: capture and name any display configuration, including active monitors, resolution, refresh rate, and layout, and see it drawn as a monitor map
- **Audio output**: each preset can also switch the default audio device
- **Global hotkeys**: switch presets from anywhere with a configurable keyboard shortcut
- **System tray**: lives in the notification area; right-click for your presets (in the same order as the app) with the active one ticked
- **Drag to reorder** presets
- **Auto-restore**: optionally re-apply the current preset when a display drops out
- **Light and dark themes**: follows Windows, or pick one
- **Launch on startup**: optionally start with Windows
- **Up to 10 displays** supported

## Requirements

- Windows 10 or 11 (x64 or x86)
- No additional runtime required (self-contained build)

## Installation

1. Download `VirtuaSwitcher.exe` from the [Releases](../../releases) page
2. Place it in a permanent location (e.g. `%LOCALAPPDATA%\VirtuaSwitcher\`)
3. Run it — the icon will appear in the system tray

> **Note on Windows SmartScreen:** The executable is currently unsigned. Windows may show a "Windows protected your PC" warning on first run — click **More info → Run anyway** to proceed. Code signing requires an established download reputation, which this project is still building. If sufficient users have downloaded and run the app, SmartScreen will stop warning automatically. If I am able to, I will set up signing eventually. This requires a reputation that this project does not have currently.

> **Note:** Place the exe in its final location before enabling "Launch on startup." The startup registry entry is written to wherever the exe currently lives.

## Usage

### Creating a preset

1. Open VirtuaSwitcher (double-click the tray icon, or right-click → **Open VirtuaSwitcher**)
2. Click **+ New** and give the preset a name
3. Arrange your displays the way you want them (resolution, which monitors are active, etc.) using Windows display settings
4. Click **Capture current layout**
5. Optionally pick an **Audio output** for the preset
6. Optionally assign a shortcut: click the **Keyboard shortcut** box and press the keys

Changes save automatically; the header shows **All changes saved** once they're written.

### Switching presets

- **Hotkey**: press the assigned key combination from anywhere
- **Tray menu**: right-click the tray icon and click a preset name
- **App window**: select a preset and click **Apply preset**

### Resetting Windows display memory

Windows remembers a layout for every combination of displays it has seen, and falls back to those saved layouts when a display reconnects or a game leaves exclusive fullscreen. If your layout keeps reverting, open **Settings → Displays** and click **Reset…** under **Reset Windows display memory**. It:

1. Backs up `HKLM\SYSTEM\CurrentControlSet\Control\GraphicsDrivers` to `%LOCALAPPDATA%\VirtuaSwitcher\DisplayDatabaseBackups\`
2. Asks for admin permission, then deletes the `Configuration` and `Connectivity` subkeys
3. Offers to restart (required for Windows to rebuild them)

Your presets are not affected. After restarting, apply your preset once so Windows saves it again. To undo, double-click the backup `.reg` file and restart.

## Releases

Releases are built automatically via GitHub Actions when a version tag is pushed. Both `win-x64` and `win-x86` executables are attached to each release.

To cut a release:

```powershell
git tag v1.2.3
git push origin v1.2.3
```

## Building from Source

**.NET 10 SDK** is required.

```powershell
# Clone and build
git clone https://github.com/masonkuck/VirtuaSwitcher.git
cd VirtuaSwitcher
dotnet build

# Publish self-contained single-file executables (win-x64 and win-x86)
.\publish.ps1
```

Output is written to `./publish/win-x64/VirtuaSwitcher.exe` and `./publish/win-x86/VirtuaSwitcher.exe`.

## What Gets Captured

Each preset stores a snapshot of the active display topology via the Windows CCD API (`QueryDisplayConfig`):

| Setting | Captured |
|---|---|
| Which monitors are active | ✓ |
| Resolution (per monitor) | ✓ |
| Refresh rate | ✓ |
| Monitor positions / arrangement | ✓ |
| Primary display | ✓ |
| Rotation | ✓ |
| UI scaling (DPI %) | ✗ |
| HDR / Night Light | ✗ |

## Tech Stack

- .NET 10 / WPF
- [CommunityToolkit.Mvvm](https://github.com/CommunityToolkit/dotnet)
- [Microsoft.Extensions.DependencyInjection](https://learn.microsoft.com/en-us/dotnet/core/extensions/dependency-injection)
- Windows CCD API via P/Invoke
- Windows Core Audio API via COM interop (audio device switching)

## Settings

Open **Settings** from the top-right of the app window:

- **General**: launch at Windows startup, a notification after each switch (errors always show), and the theme (System, Light or Dark)
- **Displays**: auto-restore the current preset, and reset Windows display memory
- **Diagnostics**: open the logs folder
- **About**: version and release notes

## Diagnostics

The app keeps local health logs in `%LOCALAPPDATA%\VirtuaSwitcher\logs` (memory, handles, exceptions, UI hangs and key events). Nothing is sent anywhere. Logs are deleted after 30 days.
