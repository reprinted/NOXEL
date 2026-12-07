# Known limitations

These are limits of Windows and graphics drivers, not bugs NOXEL hides. Each one is shown in the app where it applies.

## Color

| Control | Engine | Works on | Does not work on |
|---|---|---|---|
| Digital vibrance | NVIDIA driver (NVAPI DVC, same as NVIDIA Control Panel) | Desktop, windowed, borderless **and exclusive-fullscreen** games, all NVIDIA-connected displays | AMD / Intel GPUs (disabled with a message). Displays on a non-NVIDIA adapter. |
| Saturation, brightness, contrast, temperature | Windows full-screen color matrix (Magnification API — same mechanism as Windows color filters) | Desktop, windowed and borderless games, all displays | Exclusive-fullscreen games, protected (DRM) video, HDR output, Remote Desktop sessions. |
| Gamma, RGB curves, Dark Boost, Highlights | Hardware gamma ramp (`SetDeviceGammaRamp`) | PCs whose driver allows ramps; also exclusive fullscreen | HDR output, some Windows 11 PCs with auto color management, Remote Desktop, some virtual/USB displays. A color matrix is linear and cannot change gamma, so NOXEL disables these controls instead of faking them. |
| LUT Approximation (Beta) | A Windows color profile, or NOXEL's matrix + gamma ramp | SDR displays | A 3D LUT can only be approximated: the accuracy shown is an estimate. HDR output. |

* **One app at a time.** Windows allows only one process to own the full-screen color matrix. If another color app
  (for example Scarlet), Windows Magnifier or a color-filter tool holds it, NOXEL's matrix controls are disabled
  with a message naming the running app and a **Retry** button.
* **Latency.** While a non-identity matrix is active, Windows composes every frame (no independent flip). Measured
  in December 2026 on one PC (RTX 4060 Ti, Windows 11 23H2, 320 Hz) with a presentation-latency proxy (present to
  vblank, not input latency): about one refresh of added display latency in every kind of game load (+3.2 ms V-Sync,
  +4.1 ms CPU-bound, +5.3 ms GPU-bound uncapped) with no change in frame rate. Other PCs may differ. This comes from
  Windows itself; NOXEL can't remove it. NOXEL releases the matrix whenever saturation, brightness, contrast,
  temperature and the engine LUT are neutral, so for the lowest latency use gamma, curves, Dark Boost or Highlights
  instead. In the same tests the gamma ramp showed no measurable added latency; digital vibrance wasn't measured.
  Settings › Safety and compatibility says the same.
* **Vibrance vs. saturation are different.** Vibrance is the GPU's own output adjustment; saturation is a
  luminance-preserving matrix applied by Windows. They are not duplicates, but both increase colorfulness, so
  using both stacks the effect.
* **Persistence.** All color effects are temporary: Exit restores the original state. Driver vibrance would
  otherwise persist after NOXEL closes, so NOXEL writes a recovery journal and restores it on the next launch if it
  was killed. The matrix is dropped by Windows automatically when the process ends.
* **Night light** and NOXEL's gamma share the hardware ramp on PCs where ramps work; turn Night light off to use
  Gamma.
* **Screenshots** taken by most tools do not include the color matrix.

## Display

* **Custom resolutions are NVIDIA-only.** On NVIDIA, NOXEL can add custom resolutions and refresh rates through the
  public NVAPI, capped at what the monitor declares; the monitor always gets its native timing and the GPU scales.
  On AMD and Intel, NOXEL switches between modes the driver already offers; create others in AMD Software, Intel's
  tools or CRU first.
* **Stretching is separate from resolution.** Whether 4:3 fills a 16:9 panel depends on GPU or monitor scaling. NOXEL
  can request GPU stretch/center via `DEVMODE.dmDisplayFixedOutput`, but some drivers ignore it; set scaling in the
  GPU control panel if so.
* **Refresh rates are integers.** `EnumDisplaySettingsEx` lists whole numbers (e.g. 320 Hz); the driver picks the
  matching timing (e.g. 319.998 Hz). The current exact rate from `QueryDisplayConfig` is shown on the Dashboard.
* **Monitor Control** (enable/disable, disconnect, main display, arrangement, HDR on/off) always asks first, can be
  undone with a countdown and never removes your last screen. It has been tested on NVIDIA only.
* **Hardware brightness and contrast (DDC/CI)** depend on the monitor: many monitors, TVs and laptop panels don't
  support DDC/CI or have it turned off in their own menu. NOXEL only writes brightness and contrast. Some monitors
  apply a new value but always report the same one when read (one test monitor always reports 100), so after a
  restart the slider can show a different level from the screen. Moving the slider sets the real level again.
* **Hotkey and preset mode changes** apply without a prompt only for modes you already confirmed once with *Keep*;
  other modes bring up the confirmation window, also from games.
* **Monitor identity.** On PCs where Windows returns no monitor device path (including the development PC), NOXEL
  identifies monitors by EDID manufacturer/product + connector type + connector index. Two identical monitors on
  the same connector type can only be told apart by connector index.

## Intro and motion

* NOXEL's own motion settings decide by default. If *Respect Windows reduced-motion settings* is turned on and
  Windows *Animation effects* is off, NOXEL plays no animations, intro or smooth scrolling. NOXEL's own *Reduced
  motion* always stops all motion.
* The intro plays when NOXEL is started, and when it is opened again while it waits in the tray; clicking the tray
  icon reopens instantly without it.
* Motion blur is a compositor motion trail (live copies of the page trailing and fading during the 220 ms
  transition), not a per-pixel directional blur: Windows' composition effects have no directional blur, and a
  Gaussian pass would need an extra effects library.
* Smooth scrolling replaces mouse-wheel handling on the main page scroller only. Lists inside pages, dropdowns
  and the compact window use WinUI's native scrolling. Precision-touchpad behaviour is inferred (fine-grained
  deltas are applied 1:1) — no touchpad or touchscreen was available to test.
* Stock WinUI control animations (toggle thumbs, dropdown opening, pane slide) follow WinUI's own rules and are
  suppressed by Windows when its *Animation effects* is off, independently of NOXEL's settings.

## Memory

* About 120 MB private memory whether the window is open or NOXEL is in the tray. NOXEL's own .NET heap is ~1–2 MB
  and its display/color backend ~10 MB; the rest is the GPU's user-mode graphics driver and the WinUI compositor,
  which any GPU-accelerated WinUI app loads (on NVIDIA: `nvwgf2umx.dll`, `nvgpucomp64.dll`). These cannot be
  unloaded while the app runs.

## Packaging

* ~67 MB self-contained exe that extracts ≈155 MB to `%TEMP%\.net\NOXEL` on first run (see BUILD.md).
* Not code-signed (SmartScreen may warn on first run of `NOXEL.exe` or `NOXEL-Setup.exe`). Not tested on a clean VM: the build PC is Windows 11 Home without
  Windows Sandbox or Hyper-V.
* English only.
* Display scaling other than 100 % (125/150/200 %) was not tested: changing Windows' scaling is a system setting
  that was not altered on the user's PC. Layout uses DIPs and the minimum window size scales with DPI.

## Updates

* Update files are checked against the SHA-256 checksum GitHub publishes for each release file (and
  `SHA256SUMS.txt`), the expected size and the version stamped in the program. This proves the file is complete and
  is the one on the release page. It does not prove who published it: the checksum lives in the same GitHub
  repository. Until NOXEL is code-signed, the protection is the GitHub account itself (keep two-factor sign-in on).
  `UpdateService.RequiredSigner` is ready to require an Authenticode publisher once a certificate exists.
* Releases without a SHA-256 checksum are never installed; NOXEL says so and links the release page.
* Installs need a click (Install now / Install update), also in "Automatically download" mode, and are refused while
  a display change waits for Keep / Revert.
* GitHub allows 60 unauthenticated API requests per hour per IP address. NOXEL checks once at start and once a day,
  and reports "GitHub is limiting requests" if the limit is hit (for example on a shared network).
* A portable copy in a folder Windows won't let NOXEL write to (for example Program Files without admin rights)
  can't replace itself. NOXEL then reopens the current version, explains why and opens the folder with the
  verified download so it can be copied by hand.
* Pre-releases are ignored; there is no beta channel yet.
