# NOXEL

<img src="src/NOXEL.App/Assets/noxel-256.png" alt="NOXEL app icon" width="80" height="80" align="right">

**Display settings and presets for Windows 10/11 x64.**

Switch resolution and refresh rate, toggle between native and stretched modes, and save display and color settings together in presets you can apply with hotkeys.

**[Download the Windows installer (recommended)](https://github.com/reprinted/NOXEL-Releases/releases/latest/download/NOXEL-Setup.exe)** · [Portable NOXEL.exe (no installation)](https://github.com/reprinted/NOXEL-Releases/releases/latest/download/NOXEL.exe) · [Release notes and checksums](https://github.com/reprinted/NOXEL-Releases/releases/latest)

**Latest stable release: [v1.1.1](https://github.com/reprinted/NOXEL-Releases/releases/tag/v1.1.1)** · [Telegram development updates](https://t.me/noxelhome)

## App preview

![NOXEL Dashboard showing the active display mode, color profile, presets, and quick actions](docs/screenshots/noxel-dashboard.png)

*Earlier NOXEL v1.0.3 interface on Windows 11; some visuals have changed in v1.1.0.*

<details>
<summary>See Display, Color Studio, and Presets</summary>

### Display

![Display page showing available resolutions, refresh rates, and GPU scaling](docs/screenshots/noxel-display-resolutions.png)

### Color Studio

![Color Studio showing live preview and controls for vibrance, saturation, brightness, and contrast](docs/screenshots/noxel-color-studio.png)

### Presets

![Presets page showing built-in looks and options to save, import, export, and apply presets](docs/screenshots/noxel-presets.png)

</details>

## Features

| Area | What it does |
|---|---|
| Dashboard | Live monitor data (name, resolution, exact refresh rate, max Hz, native mode, color profile, HDR), active preset, favorites, quick actions. |
| Display | Every driver-exposed mode per monitor, refresh-rate picker, favorites, native/stretched and keep-aspect-ratio scaling, and custom resolutions and refresh rates on NVIDIA (capped at what the monitor declares). Every change asks **Keep / Revert** and reverts by itself after 15 s; a watchdog rolls it back if NOXEL crashes or hangs mid-change. |
| Color Studio | Digital vibrance (NVIDIA driver), saturation, brightness, contrast, temperature (Windows color matrix), gamma, RGB curves, Dark Boost and Highlights (gamma ramp, where Windows allows it), night warmth, an HDR look through a Windows color profile, and LUT Approximation (Beta). Live preview, compare, look codes. Unavailable controls are disabled with the reason. |
| Monitor Control | Specifications read from each monitor's EDID, main display, HDR on/off, drag-to-arrange, hardware brightness and contrast over DDC/CI, enable or disable a monitor's device and disconnect or reconnect a display. Asks first, undoes itself after 15 s unless you keep the change, and never removes your last screen. |
| Presets | Display mode + colors in one profile, per monitor, with favorites, hotkeys, import/export and protected built-ins. |
| Safety and recovery | Emergency reset (Ctrl+Alt+Shift+R, also when NOXEL hangs, or a desktop shortcut) restores colors and every display's saved mode. Safe mode after repeated crashes, change history with Revert, validated backup and restore, Gaming Safety Mode (on by default) and portable mode. |
| Settings | Grouped settings with a search box (Ctrl+F). Links to the official [Telegram channel](https://t.me/noxelhome) for development news; the Dashboard card can be closed. |
| Shell | Global hotkeys (`RegisterHotKey`, no keyboard hooks), tray menu, compact always-on-top view, single instance, optional start with Windows. |
| Updates | Checks [NOXEL-Releases](https://github.com/reprinted/NOXEL-Releases) at start and daily (notify only by default). Installs only after size, SHA-256 and version checks, never during a pending display change. |

Privacy: no telemetry or accounts. Administrator approval is asked for only when you enable or disable a monitor
device in Monitor Control. The only network access is the update check (can be set to manual); the Telegram links just open your browser when clicked. Settings and presets are JSON files in `%LOCALAPPDATA%\NOXEL`.

## Compatibility

| | Status |
|---|---|
| Windows 11 23H2, NVIDIA RTX 4060 Ti | Tested on this configuration; see testing and known limitations |
| Windows 10 1809+ and other Windows 11 builds | Supported target, not tested |
| AMD GPUs | Not validated on AMD GPUs. Display switching and Windows color controls use vendor-independent APIs; NVIDIA digital vibrance is unavailable. |
| Intel GPUs | Supported target, not yet tested. Display switching and Windows color controls use vendor-independent APIs; NVIDIA digital vibrance is unavailable. |
| 125–200 % display scaling, high contrast, touch, clean VM | Not tested |

Details: [docs/GPU-COMPATIBILITY-AUDIT.md](docs/GPU-COMPATIBILITY-AUDIT.md) and [docs/KNOWN-LIMITATIONS.md](docs/KNOWN-LIMITATIONS.md).

## Build

Requirements: Windows 10/11 x64, .NET 10 SDK. Optional: [Inno Setup 6](https://jrsoftware.org/isinfo.php) for the
installer.

```powershell
dotnet build src/NOXEL.App/NOXEL.App.csproj          # Debug build
dotnet test tests/NOXEL.Tests                          # unit tests
./scripts/publish.ps1                                  # tests + NOXEL.exe (+ NOXEL-Setup.exe if Inno Setup is installed)
./scripts/release.ps1 -Version 1.0.0                   # release folder with SHA256SUMS.txt; uploads nothing
```

The version is set only in `Directory.Build.props`. More in [docs/BUILD.md](docs/BUILD.md).

## Documentation

* [docs/BUILD.md](docs/BUILD.md): build, publish, installer, deployment
* [docs/TESTING.md](docs/TESTING.md): what was verified on real hardware
* [docs/KNOWN-LIMITATIONS.md](docs/KNOWN-LIMITATIONS.md)
* [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md)
* [docs/HOW-TO-PUBLISH.md](docs/HOW-TO-PUBLISH.md): releasing a version
* [docs/LICENSING.md](docs/LICENSING.md): dependency licenses and GPL compatibility
* [docs/RELEASE-NOTES.md](docs/RELEASE-NOTES.md)
* [CONTRIBUTING.md](CONTRIBUTING.md) · [SECURITY.md](SECURITY.md)

## License

Copyright (C) 2026 reprinted

This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public
License as published by the Free Software Foundation, version 3 of the License only. It is distributed in the hope
that it will be useful, but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS
FOR A PARTICULAR PURPOSE. See [LICENSE](LICENSE) for details.

Bundled third-party components (.NET runtime, Windows App SDK, WebView2 loader, Inter and Rajdhani fonts) keep
their own licenses: [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt). NVIDIA is a trademark of NVIDIA
Corporation; NOXEL is not affiliated with NVIDIA.
