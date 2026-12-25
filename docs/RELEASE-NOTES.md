# NOXEL release notes

`scripts/release.ps1` copies the section for the version being released into the GitHub release, so each version
needs a `## x.y.z` section here before it can be released.

## 1.3.1

**Downloads**
* `NOXEL-Setup.exe` — Installer (recommended) for Windows x64.
* `NOXEL.exe` — Portable Version (no installation required), self-contained Windows x64 app.
* `NOXEL-source.zip` — Matching source code and build instructions (GPL-3.0-only).

### Fixes
* **"NOXEL couldn't start. Native host did not respond":** when Windows is busy at sign-in, NOXEL no longer stops.
  It starts anyway and finishes setting up the tray icon, shortcuts and color support in the background as soon as
  Windows answers.
* **Color Studio resets:** resetting a control, double-clicking it, Reset all and curve resets go back to the active
  preset's values (for example Cinema), not to the defaults.
* **Smooth scrolling:** turning it off now really gives plain, instant mouse-wheel scrolling.

### Easier updates
* **One "Update now" button:** NOXEL looks for the newest version again, downloads it, checks it, then closes,
  updates and reopens by itself. No separate Download and Install steps and no second question.
* **Downloads that get cut off continue:** a dropped or stalled connection is retried up to four times, continuing
  where it stopped, and the part already downloaded is kept if it still fails.
* **Clearer messages** for being offline, GitHub being busy, a full disk or a folder NOXEL can't write to, and the
  Updates page shows the time left.
* **An update downloaded earlier is reused** after a restart instead of being downloaded again.
* **An install that didn't finish is reported** the next time NOXEL starts, with Try again and Open folder.
* After being offline, NOXEL looks for updates again within an hour instead of the next day.
* Updates still come only from the official releases on GitHub and are installed only after the size, SHA-256
  checksum and version match.

### Simpler installer
* **Fewer pages:** one page with the desktop shortcut option and Install, then Finish with Launch NOXEL ticked.
  No license page (the GPL needs no acceptance; LICENSE.txt is still installed), no "for me or all users" question
  and no folder page. `/ALLUSERS` and `/DIR=` still work from the command line, and an existing copy is updated
  where it is.
* **NOXEL open while installing:** Setup offers to close it (colors go back to normal and settings are saved), then
  opens it again. NOXEL 1.3.0 and older still need Exit from the tray icon first; Setup then continues with Retry.
* **An older installer can't replace a newer NOXEL:** it explains and points to the latest release instead.

### Known limitations
Unchanged from 1.3.0; see [docs/KNOWN-LIMITATIONS.md](https://github.com/reprinted/NOXEL/blob/main/docs/KNOWN-LIMITATIONS.md).
Not code-signed.

## 1.3.0

**Downloads**
* `NOXEL-Setup.exe` — Installer (recommended) for Windows x64.
* `NOXEL.exe` — Portable Version (no installation required), self-contained Windows x64 app.
* `NOXEL-source.zip` — Matching source code and build instructions (GPL-3.0-only).

### New interface
* **Rebuilt look:** graphite surfaces, softer buttons, accent-filled main buttons and calmer motion with no overshoot.
  Animations still follow the animations setting and Windows' reduced motion.
* **New sidebar:** pages are grouped (Look: Color Studio, Presets, Game profiles; Display: Display, Monitor Control),
  with Restore colors, Updates, Settings and Compact view at the bottom. The selected page has a glowing pill and an
  edge marker. Ctrl+B collapses it to an icon strip; it opens fully again when the window is maximized. Windows
  narrower than 1000 px use the strip.
* **Own pages for Game profiles and Updates,** moved out of Presets and Settings. Leaving a page scrolls it back to
  the top.
* **Status light** in the title bar: green and slowly pulsing while the look is on, grey when it's off.
* **New intro, "Signal":** a pixel lights up, becomes a scan line and opens into red, green and blue light that forms
  the N Eye. It can still be skipped, and follows the same rules as before.
* **Telegram card** now sits in the sidebar. It shows after each update until you close it, and Settings › About
  switches it.
* **Keys inside NOXEL** are listed under Settings › Shortcuts. The sidebar no longer shows hover popups.

### New features
* **Preview picture:** with live preview off, Color Studio shows waiting changes on a sample photo next to the
  original, with a draggable comparison line.
* **Display orientation:** turn or flip a display (landscape, portrait and both flipped) from the Display page or
  Monitor Control › Arrangement. It uses the same keep-or-go-back countdown as other display changes, so an
  unconfirmed change always comes back.
* **Your own background:** Settings › Appearance › Background › "Your own picture or GIF" (gif, png, jpg, bmp or
  webp, up to 40 MB) with a strength slider. GIFs hold still in games, in Color Studio, while NOXEL is hidden and
  with animations off.
* **Game icons:** each game profile shows the game's own icon from its .exe. NOXEL still never reads or writes a
  game's memory.

### Known limitations
Unchanged from 1.2.0; see [docs/KNOWN-LIMITATIONS.md](https://github.com/reprinted/NOXEL/blob/main/docs/KNOWN-LIMITATIONS.md).
Not code-signed.

## 1.2.0

**Downloads**
* `NOXEL-Setup.exe` — Installer (recommended) for Windows x64.
* `NOXEL.exe` — Portable Version (no installation required), self-contained Windows x64 app.
* `NOXEL-source.zip` — Matching source code and build instructions (GPL-3.0-only).

### New
* **Game profiles** (Presets › Game profiles): link a game to a preset. NOXEL applies the preset once when the game
  comes to the front and puts your previous look back when the game closes, if that preset is still active and
  unchanged. NOXEL only watches which window is in front and reads process names from Windows' process list; it never
  opens, reads or writes a game's memory. Gaming Safety Mode still applies. Off in safe mode.
* **Tray panel:** right-clicking the tray icon opens a NOXEL-styled panel with the current preset, mode, color switch,
  running game, favorite presets, Native/Stretched and Open, Compact, Settings and Exit.
* **Compact view:** previous and next preset buttons, a ring on the logo while color effects are on, and a line for
  the running game and its preset.
* **Preset desktop shortcuts:** "Add shortcut to desktop" in the preset editor makes a shortcut that applies that
  preset, whether NOXEL is running or not.
* **Next and previous preset hotkeys** (Ctrl+Alt+PageDown and Ctrl+Alt+PageUp, off by default). They cycle through
  your favorites, or through all presets when you have fewer than two favorites.
* **Dead pixel test** (Display › Dead pixel test): fills the chosen monitor with solid colors. Click or use the arrow
  keys to step, H for help, Esc to close.
* **Smoother page entrances** that respect the animations setting and Windows' reduced motion.

### Changes
* **Color Studio, live preview off:** slider, curve and LUT strength changes wait for **Apply changes**, and the new
  **Discard changes** button drops them. The effects switch and the LUT switch now act in one click.
* **Preset editor:** unsaved typing survives changes made from the tray, a hotkey or a game. Picking another preset
  with unsaved changes asks Save, Don't save or Cancel.
* **Portable mode and backups** now carry imported LUTs. Older backups still restore.

### Fixes
* Settings › Find a setting showed "Global shortcuts" for almost any search.
* Saving a preset from the current look didn't keep its LUT.
* A second preset applied while a display change waited for Keep / Revert could be rolled back by the first.
* Saving a preset whose monitor isn't connected dropped its display mode.
* The Display page could use a resolution picked for a different monitor.
* Emergency reset left LUT and HDR profile settings behind, so turning effects back on didn't reinstall them.
* Two crashes in a row didn't always start safe mode.
* The portable updater could fail when Windows wouldn't let it inspect the old NOXEL process.
* An oversized update download left a partial file behind, and an unexpected error left "Downloading" on screen.
* A display mode Windows wouldn't save was still treated as known-good. NOXEL now says it may go back after a restart.
* A failed Windows LUT profile write was retried on every slider move.
* Prerelease versions were compared as text (rc.10 sorted before rc.2).
* The color recovery journal missed monitors added after the first apply.
* Look import deleted other temp files, and rejected color JSON with only dark boost, highlights or curves.
* A de-duplicated preset name could go past the 48-character limit.
* A hotkey pressed while presets were refreshing could hit a half-built list.

### Known limitations
Unchanged from 1.1.1; see [docs/KNOWN-LIMITATIONS.md](https://github.com/reprinted/NOXEL/blob/main/docs/KNOWN-LIMITATIONS.md).
Not code-signed.

## 1.1.1

**Downloads**
* `NOXEL-Setup.exe` — Installer (recommended) for Windows x64.
* `NOXEL.exe` — Portable Version (no installation required), self-contained Windows x64 app.
* `NOXEL-source.zip` — Matching source code and build instructions (GPL-3.0-only).

### Fixes
* **Settings › Find a setting:** the text cursor no longer lands on top of the last character once the search text
  gets long. The search box now keeps a steady width while you type instead of growing with its text.

### Known limitations
Unchanged from 1.1.0; see [docs/KNOWN-LIMITATIONS.md](https://github.com/reprinted/NOXEL/blob/main/docs/KNOWN-LIMITATIONS.md).
Not code-signed.

## 1.1.0

**Downloads**
* `NOXEL-Setup.exe` — Installer (recommended) for Windows x64.
* `NOXEL.exe` — Portable Version (no installation required), self-contained Windows x64 app.
* `NOXEL-source.zip` — Matching source code and build instructions (GPL-3.0-only).

### New: safety and recovery
* **Emergency reset:** Ctrl+Alt+Shift+R (works even when the NOXEL window hangs), a desktop shortcut or
  `NOXEL.exe --emergency-reset` restores colors and every display's saved mode, also when NOXEL isn't running.
* **Display watchdog:** while a display change waits for Keep / Revert, a small watchdog restores the previous mode if
  NOXEL crashes or hangs.
* **Safe mode** after two unexpected exits within 10 minutes (or `--safe-mode`).
* **Change history** for display and settings changes, with Revert for kept display changes.
* **Backup and restore** of settings and presets (`.noxelbackup`), validated before anything is replaced, with a
  safety backup first.
* **Portable mode:** a `NOXEL-data` folder next to `NOXEL.exe` keeps everything beside the app.
* **Gaming Safety Mode** (on by default) keeps potentially sensitive features off. Settings › Safety and compatibility
  explains how each one works.

### New: display management
* **Custom resolutions and refresh rates on NVIDIA** through NVIDIA's public NVAPI, capped at what the monitor
  declares. The monitor always gets its native timing and the GPU scales. Saved custom resolutions can be listed and
  removed.
* **Keep aspect ratio** scaling.
* **Monitor Control:** specifications read from each monitor's own EDID, make main display, HDR on/off,
  drag-to-arrange, and hardware brightness and contrast over DDC/CI.
* Every layout, HDR and mode change stays unsaved until you select Keep, and is undone on Revert, timeout, crash,
  hang or emergency reset. All Keep / Revert prompts share one dialog.

### New: Color Studio
* **RGB curves** (master and per channel), **Dark Boost** and **Highlights**.
* **Night warmth:** a warmer screen on a schedule.
* **HDR look** through a Windows color profile built from your display's reported brightness and colors.
* **LUT Approximation (Beta):** apply a `.cube` look as closely as Windows' color controls allow, through a Windows
  color profile or NOXEL's engines, with an estimate of how close it gets.
* Look codes include the new controls. Saturation above 200 % now applies.

### New: Settings and community
* **Redesigned Settings:** every option is now one row with a short explanation, grouped into clear sections, with a
  **Find a setting** search box (Ctrl+F).
* **Telegram channel:** a "Stay in the loop" card on the Dashboard and a link under Settings › About lead to the
  official channel, [t.me/noxelhome](https://t.me/noxelhome). The card can be closed and brought back in Settings.
  NOXEL never connects to Telegram itself; the link only opens your browser when you click it. GitHub stays the
  official place for downloads and source code.

### Improvements and fixes
* Trying to go past a limit that Gaming Safety Mode blocks now shows a warning that says where to turn it off, and
  sliders stop at the allowed limit. Turning Gaming Safety Mode on also brings any blocked values back within range.
* Safety warnings use the same dialog style as the display Keep / Revert prompt.
* The countdown line on notices now has rounded ends.
* After an update, NOXEL asks Windows to reload its icons, so the taskbar no longer keeps showing the old icon.
* Settings, presets and shortcuts from 1.0.x are upgraded automatically (a backup of the old file is kept), and
  unknown fields from newer versions are preserved. Going back to 1.0.3 keeps your settings; options it doesn't have
  (such as Gaming Safety Mode and the emergency reset hotkey) return to their defaults when you come back to 1.1.0.

### Known limitations
* Saturation, brightness, contrast, temperature and LUT Approximation use Windows' full-screen color filter. Windows
  then composes every frame, which added about one frame of display latency in games in our tests (+3 to +5 ms at
  320 Hz on one RTX 4060 Ti PC, measured as presentation latency, not input latency; frame rate unchanged). Gamma,
  curves, Dark Boost and Highlights use the gamma ramp, which showed no measurable added latency in the same tests.
  Digital vibrance wasn't measured. Leave the filter-based controls at their defaults for the lowest latency.
* Custom resolutions and Monitor Control were tested on NVIDIA only. DDC/CI depends on the monitor.
* Not code-signed; not tested on a clean VM, at 125–200 % scaling or with touch.
* More in [docs/KNOWN-LIMITATIONS.md](https://github.com/reprinted/NOXEL/blob/main/docs/KNOWN-LIMITATIONS.md).

### Validation
* 225 automated tests pass. A copy of real 1.0.3 settings and presets upgraded with every value kept, and 1.1.0
  settings were opened in the real 1.0.3 and back in 1.1.0 without being reset.
* Tested on Windows 11 23H2 with an NVIDIA RTX 4060 Ti.

## 1.0.3

**Downloads**
* `NOXEL-Setup.exe` — Installer for Windows x64.
* `NOXEL.exe` — Portable, self-contained Windows x64 app.
* `NOXEL-source.zip` — Matching source code and build instructions (GPL-3.0-only).

### New
* **Monitor Control:** enable or disable a monitor's device (like Device Manager) and disconnect or reconnect a
  display from the desktop. Every change asks first, can be undone with a countdown, and NOXEL never lets you
  remove your last screen. Administrator approval is requested only for device changes.
* **New app icon** and the "N Eye" mark across the app, the installer and the dashboard.
* **New startup intro, "The Awakening":** the N Eye forms from a line, its star wakes, and the logo hands over to
  the app. About 3 seconds, skippable with a click or any key; "Play intro on launch" works as before.

### Improvements
* Smoother, more consistent motion: pages cross-fade, theme changes fade, and every animation uses the same timing
  and easing. Pages keep their scroll position.
* Text fields are vertically centered (placeholder and typed text alike) and no longer show an underline; focus is
  an even accent outline.
* Resolution cards on the Display page fill the row at any window width.
* The gamma control re-checks itself when monitors change, explains when a disabled monitor is what blocks it, and
  resets gamma to its default (also on the screen) when it becomes unavailable.
* The resolution search box is simply labeled "Search".

### Fixes
* Switching theme with the Translucent window material no longer shows a "Something went wrong" error.
* Monitor Control no longer shows a misleading "Restart needed" label; enabling or disabling applies immediately.

### Validation
* 93 automated tests pass. The release was tested by the user, including Monitor Control and gamma on their PC.
* Monitor Control has only been tested on NVIDIA graphics. If a monitor is disabled in Device Manager (outside
  NOXEL) while gamma is changed, the screen keeps that gamma until the monitor is enabled again; Windows blocks
  every gamma change for a disabled monitor.

## 1.0.2

**Downloads**
* `NOXEL-Setup.exe` — Installer for Windows x64.
* `NOXEL.exe` — Portable, self-contained Windows x64 app.
* `NOXEL-source.zip` — Matching source code and build instructions (GPL-3.0-only).

### Changes
* Refreshed typography, rounded controls, spacing, layered surfaces and responsive layouts.
* Left-aligned, vertically centered text entry and neutral buttons with grey hover feedback.
* Theme-aware dropdown surfaces, with translucent material where supported by Windows.
* Compact view shows favorite presets only. Original is always a favorite.
* New installations default to dark translucent styling with a purple accent and 75% glass intensity.
  Existing saved preferences are preserved. Glass intensity now changes in single steps.
* Window placement is saved when the window is resized or moved.
* Improved dialog focus, disabled controls, screen-reader labels and motion cleanup.

### Validation
* 84 automated tests pass. The settings were also tested by the user.
* High-contrast themes, large Windows text, physical touch and some dropdown edge cases still need broader testing.

## 1.0.1

**Downloads**
* `NOXEL-Setup.exe` — **Installer (recommended).** Installs NOXEL for your user account; no administrator rights.
* `NOXEL.exe` — **Portable Version (no installation required).** Self-contained Windows x64 executable.

Copies of NOXEL 1.0.0 offer this update automatically (Settings › Updates).

### Changes
* The developer and copyright holder are now shown as **reprinted** (About page, installer, file properties).
* Cleaner text: the text shadow is kept only on the NOXEL wordmark; page titles, preset names, resolutions and
  refresh rates are crisp without it.
* Bolder interface text: navigation, buttons and settings labels are SemiBold; section headings use Rajdhani Bold.
* Shortcut boxes in Settings have rounded corners like the other controls.
* Window material (Settings › Visual effects): **Mica** or **Translucent**, which shows whatever is behind NOXEL,
  blurred, under the glass.

## 1.0.0

First stable public release of NOXEL, a Windows 10/11 display utility.

### Display
* Per-monitor resolution and refresh-rate switching from the modes your driver exposes, with search, aspect
  filters and favorite resolutions.
* Native / stretched toggle (F6) with an optional GPU scaling request.
* Every display change asks **Keep / Revert** and reverts by itself after 15 seconds (configurable). If NOXEL or
  Windows stops mid-change, the next start restores the previous mode.

### Color
* Color Studio: digital vibrance (NVIDIA driver), saturation, brightness, contrast and temperature (Windows
  full-screen color matrix), gamma (hardware gamma ramp where Windows allows it). Live preview, compare, reset.
* Look codes: copy the current look as a `NOXEL-LOOK ...` code and import codes, preset JSON or preset files.

### Presets, hotkeys, tray
* Presets combine a display mode and a color look per monitor, with favorites, hotkeys, import / export and
  protected built-ins.
* Global hotkeys (no keyboard hooks), tray menu, compact always-on-top view, single instance, optional Start with
  Windows.

### Interface
* Liquid Glass interface with dark, light and follow-Windows themes, accent colors and glass intensity.
* Window material: Mica (tinted from your wallpaper) or Translucent (whatever is behind NOXEL, blurred, under the
  glass).
* Responsive layout down to 420 × 520, Rajdhani and Inter typography, consistent rounded corners, subtle text
  depth on headings and key values.
* Composition-driven animations, smooth scrolling and optional motion blur (off by default). NOXEL's own motion
  settings decide; following Windows reduced motion is an opt-in.
* Notifications as glass cards with a countdown bar; hovering or focusing one pauses it. Up to three show at once,
  the rest wait in a queue. Decisions (updates, errors) stay until you act.
* Clearer confirmations: deleting a preset asks once, with Cancel as the default.
* Animated CRT eye intro ("Play intro on launch"). It does not replay when NOXEL is restored from the tray.

### Updates
* NOXEL checks the official release page (github.com/reprinted/NOXEL-Releases) shortly after starting and then
  once a day. Update Mode: **Notify only** (default), **Automatically download** or **Manual checks**.
* Downloads show progress and can be cancelled. NOXEL installs an update only after checking its source, version,
  size and SHA-256 checksum. It never installs while a display change is waiting for Keep / Revert.
* Installed copies update through the installer and keep their settings. Portable copies replace `NOXEL.exe`, keep
  the previous version as `NOXEL.previous.exe` and reopen.

### License
* NOXEL is free software under the GNU GPL v3 only (`GPL-3.0-only`); source code: github.com/reprinted/NOXEL.
  Third-party components and their licenses are listed in `THIRD-PARTY-NOTICES.txt` and in Settings › About.

### Known issues
See [KNOWN-LIMITATIONS.md](KNOWN-LIMITATIONS.md).

## Internal preview history (not published)

Before the first public release, development builds were numbered 1.0 to 1.1.1. Their changes are all part of
1.0.0 above; numbering restarted at 1.0.0 for the first public version.
