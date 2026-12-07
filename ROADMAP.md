# NOXEL roadmap

The persistent plan for the 47-feature expansion. **Update this file whenever a feature changes status**, so progress
survives between sessions (and between Claude and Codex; see `docs/CODEX-HANDOFF.md` and `docs/CLAUDE-HANDOFF.md`).

Last updated: 2026-12-07 · **v1.1.0 release candidate** (Phases 0–2) on branch `release/v1.1.0`, waiting for the owner's approval to publish. Share Output, universal capture compatibility, virtual cameras and DWM experiments are **on hold** (owner, 2026-12-07); their research and code are kept on the local branch `experimental/share-output`, outside releases.

## Ground rules (from the owner, in force for every phase)

- One phase at a time. **No phase starts without the owner's approval.** No commit, push, release or update without approval.
- Rollback point before each phase (git tag `pre-phaseN`, plus a patch of any uncommitted work).
- Preserve the Awakening N Eye intro, the liquid-glass identity, existing features, presets, preset codes and user settings.
  Don't redesign the interface unnecessarily; no placeholder features; never silently remove a feature.
- If something isn't feasible, say why and propose a safe alternative. No fake implementations.
- No DLL injection, game memory access, anti-cheat bypasses, unreliable workarounds or unsupported hardware modification.
  Never touch monitor firmware, voltage or hardware safety limits.
- Optional modules (gaming, community, remote, Discord, automation extras) are **off by default**.
- **Safety and compatibility policy** (below) is permanent: zero injection, documented/official APIs first, Gaming Safety Mode on by default, warnings for sensitive features.
- Idle resource use stays at the v1.0.3 baseline; measure before and after each phase.
- NVIDIA first (the only GPU available for testing), with an architecture that scales to AMD and Intel.
- Per-monitor colour stays a priority. Recording/screen-share compatibility must be labelled honestly per control.
- Every SDK's licence is checked individually before it is used (see [SDK licences](#sdk-licences)).
- Backend, hosting and running costs are presented before any Phase 6 work.

## Safety and compatibility policy (permanent; owner requirements 2026-12-02)

These are permanent development policies. They apply to every phase, every feature and every dependency.

**Never built, no exceptions** (a warning is never a substitute for a safe design):
1. No injection into games, `dwm.exe` or any other external process.
2. No hooking of external rendering pipelines (Present/swap-chain hooks, DWM hooks, overlays drawn inside a game).
3. No reading or writing another process's memory; no anti-cheat interference or evasion; no hardware-limit bypass.
4. No feature known to violate a game's published rules.

Enforced in code: `SafetyRegistry.Validate` rejects any feature declaring a `ForbiddenMechanism` (unit-tested), and the
source audit below is repeated whenever a dependency or native API is added.

**Preferred implementation order:** documented Windows APIs, then official GPU vendor APIs (licence-checked), otherwise
not at all. Undocumented driver calls are avoided; the one already used (NVIDIA vibrance setting ids) is recoverable
and noted.

**Risk classification** (`Noxel.Core.Safety`): every feature that changes what games show is declared with its real
mechanism, a level and a revision.
- **None:** standard display settings and native GPU color adjustments in their usual ranges (resolution, refresh, HDR,
  layout, DDC/CI, custom resolutions, color effects: vibrance, saturation up to 200 %, brightness, contrast, gamma,
  temperature). Not restricted.
- **Sensitive:** features whose anti-cheat or competitive-rules compatibility is uncertain: extended saturation
  (above 200 %), Dark Boost / shadow lift, highlights and curves used as a visibility aid, LUTs, sharpening, crosshair
  overlay, FPS overlay, magnifier, and anything else whose implementation warrants it. Sensitive features are **off by
  default**, show the compatibility warning before first use, need explicit acknowledgment (optionally remembered per
  feature), show a warning icon with an explanation tooltip, and are kept off by Gaming Safety Mode.

**Gaming Safety Mode is on by default** and keeps every Sensitive feature off until the user turns it off.
**Acknowledgments** are stored per feature with the feature's revision; raise the revision whenever the implementation or
the risk classification changes, so users are asked again. Settings can reset all acknowledgments.
**Known restrictions:** a feature is kept off while a game whose published rules forbid it is in the foreground; entries
come only from verified sources, never guesses; the foreground check runs only once such a list exists.
**Wording:** nothing is ever described as guaranteed or anti-cheat safe (`Validate` rejects such wording). Warnings state
the actual implementation and verified information, not assumptions. Personal experience with a tool (for example
dwm_lut used without bans) is not treated as verification.
**Design and cost:** warnings use NOXEL's standard dialog and tokens; the safety system adds no background work.

### Audit (2026-12-02)

| Area | Mechanism | Injection / hooks / external memory | Level |
|---|---|---|---|
| Color effects (built) | Windows Magnification API full-screen color effect (applied by Windows), GDI gamma ramps (`SetDeviceGammaRamp`), NVIDIA digital vibrance (NVAPI, undocumented setting ids, recoverable) | None: every call is made from NOXEL's own process to documented Windows APIs or the NVIDIA driver API | None |
| Display, HDR, layout, custom resolutions (built) | `ChangeDisplaySettingsEx`, `SetDisplayConfig`, `DisplayConfigSetDeviceInfo`, public NVAPI custom display | None | None |
| Monitor Control, DDC/CI, EDID (built) | SetupAPI, dxva2 Monitor Configuration API (VCP 0x10/0x12 only), registry read | None | None |
| Hotkeys, tray, single instance, watchdog | `RegisterHotKey`, own windows, named events, own child process | None (no `SetWindowsHookEx`) | None |
| Source scan | `CreateRemoteThread`, `WriteProcessMemory`, `ReadProcessMemory`, `VirtualAllocEx`, `SetWindowsHookEx`, `SetWinEventHook`, `OpenProcess`, `QueueUserAPC`, `LoadLibrary`, Detours / MinHook / EasyHook | **No matches** in `src/` | n/a |
| Dependencies | Windows App SDK 2.6.5 (Microsoft), .NET 10; tests: xunit, Microsoft.NET.Test.Sdk. Native: user32, gdi32, setupapi, cfgmgr32, dxva2, shell32, wtsapi32, dwmapi (own window only), kernel32 (own module/thread), wintrust, Magnification, nvapi64 | None | n/a |
| Planned: game/app profiles (#23) | `SetWinEventHook` **with `WINEVENT_OUTOFCONTEXT` only** (no DLL in other processes) and the process name via `QueryFullProcessImageName` with `PROCESS_QUERY_LIMITED_INFORMATION` only | None if built this way; in-context hooks and memory-read access rights are forbidden | None |
| Planned: FPS overlay (#31) | ETW frame events (the PresentMon method), own overlay window | None. Present-hook FPS counters (RTSS-style) are forbidden | Sensitive |
| Planned: crosshair (#30), magnifier (#32) | Own click-through topmost window; Windows Magnification API | None. Not shown in exclusive fullscreen (that would need hooking) | Sensitive |
| Planned: extended saturation, Dark Boost, highlights, curves (#1, #3 to #5) | Magnification color matrix / GDI gamma ramp (same engines as today) | None | Sensitive (visibility aids) |
| Planned: sharpening (#2) | The monitor's own sharpness over DDC/CI where supported | None | Sensitive |
| Planned: LUTs (#6, #7) | See the 3D LUT research below | Only non-injection options considered | Sensitive |
| Excluded | dwm_lut (injects into `dwm.exe`), ReShade-style game injection, RTSS-style Present hooks, novideo_srgb (undocumented API, breaks under HDR) | Would violate the policy | Not built |

### 3D LUT research (non-injection alternatives to dwm_lut)

dwm_lut works by injecting into `dwm.exe` and applying a 3D LUT inside the compositor. NOXEL won't do that. Findings:

| Option | What it can do | Limits | Verdict |
|---|---|---|---|
| **Windows Advanced Color / Auto Color Management with an MHC2 ICC profile** (documented, Windows 11) | 3x4 matrix plus per-channel 1D curves, applied by Windows and the GPU's display pipeline to the whole desktop, SDR and HDR, including games | Matrix + 1D, **not a true 3D LUT**; needs a Windows 11 build and GPU driver that support ACM/MHC2; profile installed per display | **Best documented path.** Represents any "matrix + curves" LUT exactly and approximates others |
| **NOXEL's existing engines** (Magnification matrix + GDI gamma ramp) | 5x5 matrix plus a 256-step 1D curve per channel | SDR only; ramps are blocked on some setups (disabled monitor devices); not a 3D LUT | Approximation fallback when ACM isn't available |
| **AMD ADLX / Intel IGCL** (official vendor APIs) | **True per-display 3D LUT** in the display hardware | Licences conflict with GPL-3.0 (see SDK licences); AMD/Intel GPUs only | Parked behind the licence decision |
| **NVIDIA public NVAPI** | Nothing for desktop LUTs | Checked nvapi.h: only color format / bit depth, HDR metadata and tone-mapping mode for GeForce; CSC and gamma exist only for SDI video I/O cards | Not possible on NVIDIA through documented APIs |
| **Screen-capture filter** (Windows Graphics Capture, apply the LUT, draw in NOXEL's own click-through window) | True 3D LUT on any GPU without injection | At least one frame of extra latency and GPU load, not in exclusive fullscreen, protected content turns black, an overlay over games (Sensitive) | Non-injection but poor for gaming; not recommended |

**Measured on real LUTs (2026-12-02, read-only, not bundled):** the owner's 59 creative .cube LUTs were graded
with both models (CIEDE2000 over each LUT's full grid; Excellent: mean ≤ 1 and 95th percentile ≤ 2; Good: ≤ 2 / ≤ 4;
Approximate: ≤ 3.5 / ≤ 7; otherwise rejected). Best of the two models: **1 Excellent, 3 Good, 14 Approximate,
41 Rejected.** Hue-selective grades (teal and orange, single-colour boosts, hue shifts) can't be represented by a
matrix and per-channel curves, so most creative LUTs will be refused; tone, white-balance, contrast and simple film
looks work. Fitting both models takes about 130 ms per LUT.

**Conclusion:** a **true 3D LUT on NVIDIA can't be done without injection** through documented APIs, so true 3D LUTs
stay **parked**. What can be built safely: `.cube` import approximated as **matrix + 1D curves**, applied through Windows
ACM/MHC2 where supported, otherwise through NOXEL's existing engines, with the approximation error shown; true 3D LUTs on
AMD/Intel only if the SDK licence question is resolved. **Awaiting the owner's decision before any LUT or new
color-processing method is implemented.**

## Status legend

| Mark | Meaning |
|---|---|
| ✅ | Exists and verified |
| 🟢 | Implemented in the current phase, tests pass, awaiting owner approval |
| 🟡 | Partial: exists but needs the improvement listed |
| ❌ | Missing |
| ⛔ | Not feasible as asked; the safe alternative is listed instead |
| ⚠️ | Feasible only with the stated limits |

## Baseline (v1.0.3, measured before Phase 0)

Idle with the window open, RTX 4060 Ti, Windows 11 23H2: **0% CPU, 0% GPU, 113 MB working set (74 MB private), 43 threads.**
Phase results are recorded under each phase.

---

## Phase 0: Reliability foundations (from Phase 7) ✅ approved 2026-12-02

Required before any risky display or colour change. Rollback point: tag `pre-phase0` (main `69915e1`) plus
`artifacts/preview/parked/pre-phase0-uncommitted.patch`.

| # | Feature | Status | What was built |
|---|---|---|---|
| 42 | Emergency display reset shortcut | 🟢 | Global hotkey **Ctrl+Alt+Shift+R** (rebindable), handled off the UI thread so it works when the window hangs. Turns colour effects off and restores every display's saved mode, undoing any change not yet kept. Also `NOXEL.exe --emergency-reset` (signals a running NOXEL, or restores on its own if none is running), a "Reset now" button and a desktop-shortcut button in Settings. |
| 46 | Automatic crash recovery | 🟢 | A **display watchdog** process lives only during the Keep/Revert countdown and restores the previous mode if NOXEL crashes, hangs or is killed mid-change. **Safe mode** after two unclean exits within 10 minutes (no colour re-apply, no startup preset; `--safe-mode` forces it). Windows shutdown counts as a clean exit. Existing colour journal now also recoverable without the app. |
| 47 | Display configuration history | 🟢 | Append-only `history.jsonl` (crash-safe, trimmed 1000 → 500). Records kept/reverted/recovered display changes, presets, colour on/off, Monitor Control, emergency resets, upgrades, restores and safe mode. Settings shows the 12 newest, with **Revert** on kept display changes (through the normal confirmation). |
| — | Versioned settings | 🟢 | Settings schema v3 with migrations; the old file is copied to `backups/settings-v{N}-*.json` (5 kept) before migrating. Unknown fields from newer versions are preserved (settings, preset file and each preset). Atomic writes with `.bak` fallback (existing). |
| 41 | Complete backup and restore | 🟢 | `.noxelbackup` (zip: manifest, settings, presets, history). Validated before restore (allowed entries only, size limits, format/version, settings and presets must parse). A safety backup is written first, then NOXEL restarts. |
| 45 | Portable mode | 🟢 | A `NOXEL-data` folder next to `NOXEL.exe` makes the portable EXE keep all data there. Toggle in Settings (portable EXE only; the installed edition is detected and labelled). Data is copied, the old folder kept/renamed, never deleted. |

**Testing requirements:** unit tests for migration and unknown-field preservation, history append/recent/trim,
session guard/safe mode, backup round-trip and rejection of bad archives; isolated runtime checks (test data dir) of
the Recovery card, backup, history, `--emergency-reset` with nothing running, `--safe-mode`; owner-run check of the
watchdog during a real mode change. Performance compared with the baseline.

**Results:** see [Phase 0 results](#phase-0-results).

---

## Phase 1: Advanced Color Studio

Depends on: Phase 0; one colour pipeline per display with a single owner (architecture item 1).
Recording note (owner checks 2026-12-02, OBS and a screen share): the colour-matrix controls (saturation, brightness,
contrast, temperature) **show** in recordings and screen shares. Digital vibrance, gamma, Dark Boost, Highlights, RGB curves,
a LUT through a Windows profile and the HDR look are applied at the GPU output and **don't**. LUT Approximation has a
**Show in recordings** switch: matrix-only fit through NOXEL's engines (captured), less accurate (on the owner's 59 LUTs:
8 usable matrix-only vs 12 with matrix + curves). Color Studio › "How each control works" says all this.

| # | Feature | Status | Approach / limits | Depends on | Testing |
|---|---|---|---|---|---|
| 1 | Saturation up to 300% | 🟢 owner-tested 2026-12-02 | Range 0–300 %. **Above 200 % = Sensitive "Extended saturation"**: warning icon, first-use acknowledgment, off in Gaming Safety Mode (the applied look is capped at 200 %, the saved look keeps the value). Same color matrix as before. | — | Tests (clamp, restrict, look codes); verified in test copy that Gaming Safety Mode caps it with a notice |
| 2 | Sharpening | 🟡 built, untestable on owner hardware | **Sensitive.** Monitor Control › Monitor hardware › Sharpness: the monitor's own sharpness (DDC/CI VCP 0x87, now the third and last allowed code), warning icon, acknowledgment before the first change, disabled by Gaming Safety Mode (the monitor keeps its stored value). Shown only when the monitor answers: **neither of the owner's monitors reports sharpness over DDC/CI** (checked read-only). A desktop-wide software sharpening filter stays excluded (capture and redraw). NVIDIA driver sharpening researched 2026-12-02: the public NVAPI driver-settings API (MIT) exposes only an on/off "NVIDIA Quality upscaling" (Image Scaling, NIS) setting, not the 0-100 % sharpness level (undocumented, so excluded). NIS works in exclusive-fullscreen games, adds scaled resolutions to the mode list, changes a global driver profile that persists after NOXEL exits, and recordings capture the pre-upscale image. Owner chose to add it; built and tested 2026-12-02, then **removed**: the driver accepted and stored the public setting (read back as on), but NVIDIA Control Panel's Image Scaling stayed off and no NIS resolutions appeared, so the public "Quality upscaling" setting is not the Control Panel switch. The real one uses undocumented setting IDs, excluded by policy, so NOXEL has no NVIDIA sharpening control. Driver confirmed back at its default. | 15 | Needs a monitor with DDC/CI sharpness |
| 3 | Dark Boost / shadows | 🟢 owner-tested 2026-12-02 | **Sensitive.** 0–100; smooth shadow lift (peak at 1/3, up to +0.25) in the gamma ramp before gamma, endpoints fixed and always rising. Composes with gamma and LUT curves. Needs gamma ramps (unavailable while a monitor device is disabled). | Ramp engine | Monotonic/endpoint tests; owner test |
| 4 | Highlights | 🟢 owner-tested 2026-12-02 | **Sensitive.** −50…50; highlight curve (peak at 2/3, ±0.12) in the gamma ramp. Look codes gain `d=`/`h=` only when used (older NOXEL ignores them). | 3 | Tests; owner test |
| 5 | Interactive RGB curves | 🟢 owner-tested 2026-12-02 | Master + R/G/B curves (2–16 points, monotone cubic, no overshoot) in the gamma ramp: master → channel → Dark Boost/Highlights → gamma; composes with LUT Approximation. Sensitive (`rgb-curves`), identity under Gaming Safety Mode. Look-code keys `km`/`kr`/`kg`/`kb` (only when bent), saved in presets. Editor: click adds, drag moves, double-click removes; Tab/Shift+Tab select, arrows move (Shift ×8), Insert adds, Delete removes. | 3 | 8 curve tests (monotone, sanitise, encode, ramp, look code, restrict, JSON); test-copy render check; owner test: master and per-channel edits, remove/reset, presets, look code |
| 6 | 3D LUT (.cube) | 🟢 LUT Approximation (Beta) owner-tested 2026-12-02 (Windows MHC2 path); true 3D LUT parked | **Sensitive** (off by default, first-use warning, Gaming Safety Mode). Color Studio › LUT Approximation: .cube import (strict validation, wide-gamut values clipped), CIEDE2000 accuracy shown before applying (Excellent / Good / Approximate with confirmation / Rejected and never applied), three-panel preview from a built-in test image (Original / Real LUT / approximation; no screen capture), intensity 0–100 %, saved in presets. Backends: Windows MHC2 profile per display (per-user scope, no admin; journaled, restored on remove, exit, emergency reset and next start) once the one-time pipeline check confirms it works on this PC; otherwise NOXEL's matrix + gamma ramp (all displays). SDR only. True 3D LUT stays parked (see 3D LUT research). | 3, licences | 23 LUT tests; real-LUT grading; owner pipeline check and apply test |
| 7 | LUT intensity 0–100% | 🟡 built with #6 | The LUT is blended with no change at the chosen intensity and re-fitted (cached in 1 % steps, ~65 ms per fit). | 6 | Unit test; owner test |
| 8 | Colour temperature | ✅ | Exists (matrix). Per-monitor version is parked (`per-monitor-color.patch`). | — | — |
| 9 | Automatic blue-light filter | 🟢 owner-tested 2026-12-02 | Color Studio › Night warmth: extra color temperature on fixed times or sunset→sunrise (NOAA formula from a typed latitude/longitude, computed locally), fade 0–120 min, one timer that wakes only at the next change (every minute while fading) and after resume. Standard color (not Sensitive). Applied while color effects are on. Windows Night light isn't read (undocumented storage); the card says both add warmth. | — | 10 schedule/sun tests (London solstice ±5 min, midnight sun); owner test |
| 10 | HDR-compatible adjustments | 🟢 owner-tested 2026-12-02 (Beta) | Color Studio › HDR bar › **Look in HDR (Beta)**, off by default. Per HDR display, a per-user MHC2 profile on Windows' HDR (EXTENDED) list: matrix = saturation × temperature (× LUT matrix) in linear light; 1D LUT on the PQ signal = the SDR tone chain (contrast/brightness → curves → Dark Boost/Highlights → gamma → LUT curves) up to the SDR white level, the gain fading out (log space) by the display's peak; always rising, untouched above peak. Luminance + primaries copied from DXGI `GetDesc1` and the SDR white level (refused if implausible); an existing HDR calibration profile is read, kept underneath (matrix and LUT composed after the look) and restored. Coalesced (≤ 4/s), journaled (`recovery-hdr-color.json`), restored on look off, exit, emergency reset and crash. "Use my settings" switch shared with the SDR LUT path (`PerUserColorSwitch`, `recovery-peruser.json`). Sensitive parts still follow Gaming Safety Mode. | 6 | 12 HDR tests (PQ, identity, monotone, SDR chain, matrix, profile read/compose); owner-tested with HDR on (controls unlock with Look in HDR, look applies) |

### HDR research (#10, 2026-12-02)

**Why the current controls stop in HDR.** Microsoft documents that the legacy gamma ramp "has undefined behavior" with HDR (ST.2084) signaling, and the Magnification color matrix is ignored for HDR output. NOXEL therefore disables those controls while HDR is on.

**Documented path: the Windows MHC2 pipeline in HDR.** This is the same mechanism as LUT Approximation, and it explicitly supports both SDR and HDR (BT.2100) signaling. It needs Windows 10 2004+, WDDM 2.6+ and an NVIDIA Pascal+, AMD RX 400+ or Intel Ice Lake+ GPU. The `ColorProfile*` APIs need build 20348+. This PC (22631, RTX 4060 Ti) qualifies.
- **Stages:** framebuffer (sRGB / scRGB / HDR10) is decoded by the driver, then goes to XYZ, then **our matrix (linear XYZ → XYZ)**, then target RGB, then the wire encoding (**PQ in HDR**), then **our 1D LUT (input is the PQ signal)**, then out to the monitor. There are up to 4096 entries; hardware precision varies.
- **HDR association:** `ColorProfileAddDisplayAssociation(..., associateAsAdvancedColor: true)` adds to the HDR (EXTENDED subtype) association list. The getters return only the active mode's subtype. The SDR association NOXEL uses now is not used in HDR, and an HDR one is not used in SDR.
- **Luminance metadata:** an MHC2 profile's ST.2086 min/peak nits and `lumi` override EDID and driver values, which changes Windows' HDR tone mapping. NOXEL must **copy the values Windows already uses** (DXGI `IDXGIOutput6::GetDesc1` read with HDR on, or the user's existing HDR Calibration profile), never invent them.
- **What could work in HDR:**
  - Saturation, temperature and the LUT matrix go through the matrix, in linear light.
  - Contrast, brightness, gamma, Dark Boost, Highlights, curves and the LUT curves go through the 1D LUT. The LUT decodes PQ to nits, applies the SDR-style curve to the range up to the SDR white level, and leaves HDR highlights alone or rolls them off smoothly.
- **Other evidence:** an open-source tool ships MHC2 profiles that change the 1D LUT in HDR (sRGB to gamma 2.2 for SDR content), which indicates NVIDIA drivers honour the LUT in HDR. NOXEL still has to confirm this on the owner's monitor.
- **Existing HDR calibration:** if the user has a Windows HDR Calibration profile, NOXEL must read it, compose its matrix, LUT and luminance with the look, and restore it exactly. The same journal and crash-restore rules apply as for the SDR LUT path.
- **Capture and safety:** like the SDR MHC2 path, the change happens after composition (OBS recorded the uncorrected image with an SDR LUT, owner check 2026-12-02; the HDR path uses the same stage). There is no injection or hooking; documented API only.

**Vendor APIs (official, not testable on the owner's NVIDIA PC):**
- **AMD ADLX:** `IADLXDisplay3DLUT::SetHDRUser3DLUT` is a documented true 3D LUT for HDR on AMD. It is a candidate for a future AMD backend for #6 and #10. `IADLXDisplayCustomColor` (brightness, contrast, saturation, hue, temperature) documents no HDR behaviour.
- **NVIDIA:** no public HDR color API. Digital vibrance (`NvAPI_SetDVCLevel`) may apply in HDR, which needs an owner test before any claim.
- **Intel IGCL:** pixel transformation (1D/3D LUT) is unverified for HDR. Parked.

**Excluded under the safety policy:** setting the SDR content brightness (the documented API only reads it, so setting it is undocumented), dwm or compositor hooks, and shader injection.

**This PC (read-only probe, HDR off):** both monitors report HDR supported (Windows reports 250 nits peak; SDR white is 80 nits). No SDR or HDR profiles are associated, and the color settings use system scope.

### Phase 1 results (2026-12-02)

Branch `phase1-color` (from `post-phase2`). This branch also carries the uncommitted safety-and-compatibility system (policy, `SafetyRegistry`/`SafetyGate`, warning dialog, Gaming Safety Mode).

**Status:**
- **Owner-tested:**
  - #1 saturation to 300 %. A clamp bug at 200 % in `BuildSaturationMatrix` was found and fixed during #10.
  - #3 Dark Boost and #4 Highlights.
  - #5 RGB curves.
  - #6 LUT Approximation (Beta, Windows MHC2, on/off switch).
  - #9 Night warmth.
  - #10 Look in HDR (Beta).
- **Built, not separately confirmed:** #7 LUT intensity.
- **Built, untestable here:** #2 monitor sharpness (DDC/CI). The NVIDIA Image Scaling attempt was removed.
- **Parked:** true 3D LUT processing, and per-monitor colour (patch saved).

**Recording:** OBS did not capture a LUT applied through a Windows profile. A screen share showed the colour-matrix controls but not vibrance or the gamma-ramp controls (owner checks). Added a **Show in recordings** switch for LUTs (matrix only, through NOXEL's engines), awaiting owner test.

**Tests:** 215 unit tests pass (Debug and Release). The Release build succeeds.

**Performance** (Release builds, same isolated profile, colour effects off; raw data in `artifacts/preview/phase1-perf*.csv` and `phase1-startup*.csv`):

| | Phase 2 | Phase 1 |
|---|---|---|
| Idle CPU (window / tray) | 0–31 ms/min | 0–155 ms/min (≈0.01 %) |
| Idle GPU | 0 % | 0 % |
| Private memory | 126–134 MB | 131–136 MB |
| Startup, window / ready (median of 7) | 505 / 556 ms | 532 / 580 ms |

One earlier Phase 1 idle round read 161 MB and 0.5 % GPU. It ran at the same time as another measurement and did not repeat in two later rounds.

**Compute cost** (nothing applied):
- LUT fit: ~95 ms, cached per 1 % intensity.
- SDR LUT profile: 0.4 ms.
- HDR profile (curves + profile): 1.1 ms.
- Gamma ramp with curves: 0.23 ms.

**Display latency:** MHC2 (LUT, HDR look) and gamma ramps are fixed-function GPU output stages, so Microsoft documents no added frame. The Magnifier matrix can add up to one frame. Measured in December 2026 (S3, one PC, present-to-vblank proxy, not input latency): matrix about +1 refresh, gamma ramp no measurable cost; MHC2 and vibrance not measured.

**Not done / follow-ups:**
- Per-monitor colour (parked).
- With HDR on one monitor, SDR monitors don't get the matrix or gamma effects (existing behaviour).
- AMD ADLX HDR 3D LUT backend (untestable here).
- #13 GPU-vs-monitor scaling.
- #16 linked brightness (untested).

## Phase 2: Advanced Display Management

Depends on: Phase 0 change framework (test → confirm → auto-rollback → history, watchdog-protected).

| # | Feature | Status | Approach / limits | Depends on | Testing |
|---|---|---|---|---|---|
| 11 | Custom resolution | 🟢 owner-tested 2026-12-02 (NVIDIA only) | Display › Custom resolution › Apply (NVIDIA): the monitor always gets its own EDID native timing (generic CVT timings at other sizes showed static on a 320 Hz panel) and the GPU scales the desktop; up to 2× native; limits from the monitor's own EDID (≤ native size, inside its declared refresh range, ≤ declared pixel clock; refused without EDID or when rotated); timing from `NvAPI_DISP_GetTiming` (CVT reduced blanking); `TryCustomDisplay` trial → Keep = `SaveCustomDisplay` (this monitor model only) + saved as the Windows mode; Revert/timeout/crash (mode watchdog) restore the saved mode. Struct sizes self-checked (32/144/96 bytes). | 20 | 9 limit tests; read-only timing probe on both monitors; owner test |
| 12 | Custom refresh rate | 🟢 owner-tested 2026-12-02 (NVIDIA only) | Same flow (e.g. `1440x1080@300`), within the EDID refresh range and pixel clock. No overclocking past declared limits. | 11 | Owner test |
| 13 | GPU scaling controls | 🟡 partial | Done: driver default / stretch / centered / keep aspect (#14). **Not done: choosing GPU vs monitor scaling.** It needs `NvAPI_DISP_SetDisplayConfig` with nested, versioned path/target structures; a wrong layout there changes the whole display configuration, so it is left for a dedicated spike with the same struct self-checks, rather than rushed. | — | — |
| 14 | Aspect ratio | 🟢 owner-tested 2026-12-02 (black bars, revert) | Display page › Scaling › "Keep aspect ratio (black bars)" (also for the stretched toggle): mode applied as before, then the target's scaling set to aspect-ratio (documented `SetDisplayConfig`, unsaved). Snapshot + layout journal + watchdog; Keep saves both, Revert/timeout/crash restore both. | 13 | Owner test |
| 15 | DDC/CI hardware brightness | 🟢 owner-tested 2026-12-02 (device enabled) | Monitor Control › "Monitor hardware": brightness and contrast sliders via dxva2 (only VCP 0x10/0x12 can be sent), debounced 250 ms, one request at a time. **Finding:** Windows only reaches DDC/CI through an enabled monitor device (error 1168 with both devices disabled here), so the card says so. | — | Owner test with a monitor device enabled and DDC/CI on in its menu |
| 16 | Brightness sync | 🟡 built, owner test pending | "Move all monitors' brightness together": moving one slider moves the others by the same amount, each clamped to its own range. | 15 | Owner test (needs two DDC/CI monitors) |
| 17 | Interactive arrangement | 🟢 owner-tested 2026-12-02 | Monitor Control › Arrangement: drag (or arrow keys) tiles that snap to valid spots (shared edge, no overlap, all attached, aligned edges within ~14 px); Apply moves sources via `SetDisplayConfig` unsaved, primary kept at 0,0; Keep/Go back countdown, journal + watchdog. | Phase 0 | 5 snapping/validation tests; owner test |
| 18 | Primary monitor switch | 🟢 owner-tested 2026-12-02 | Monitor Control › "Make main display": source positions shifted so the display is at 0,0 (`SetDisplayConfig`, unsaved), Keep/Go back countdown, journaled; watchdog restores the layout if NOXEL closes or hangs. | Phase 0 | 3 unit tests; owner test |
| 19 | HDR quick toggle | 🟢 owner-tested 2026-12-02 (on, off, keep, undo) | Monitor Control › "Turn HDR on/off" (documented `DisplayConfigSetDeviceInfo` advanced-color state). Windows saves it at once, so the previous state is journaled and put back on Switch back, timeout, crash/hang (watchdog), next start and emergency reset. | Phase 0 | Owner HDR test |
| 20 | Specs and read-only EDID | 🟢 | Monitor Control › "Specifications": EDID read from the present monitor device's own registry key (stale copies ignored), parsed (base 1.3/1.4, CTA-861 incl. HDR metadata/HDMI/colorimetry, DisplayID type I/VII), shown with what Windows reports; Copy button. Serial numbers left out. Verified on both monitors here. | — | 8 parser/report tests incl. 500 random inputs |

### Phase 2 results (2026-12-02)

Branch `phase2-display`, rollback tag `pre-phase2`, committed locally and tagged `post-phase2` (not pushed). NVIDIA RTX 4060 Ti only.

**Status:** 8 of 10 owner-tested on real hardware (#11, #12, #14, #15, #17, #18, #19, plus #20 read-only); #16 built, untested (needs two DDC/CI monitors with devices enabled); #13 partial (GPU-vs-monitor scaling deferred, see its row).

**Performance** (release builds, same isolated profile, Phase 0 vs Phase 2, 2 idle rounds and 5 startup runs each; raw: `artifacts/preview/phase2-perf.csv`, `phase2-startup.csv`):

| | Phase 0 | Phase 2 |
|---|---|---|
| Idle CPU | 0–0.02% (0–281 ms/min) | 0–0.01% (0–219 ms/min) |
| Idle GPU | 0–0.05% | 0% |
| Private memory | 125.9–129.6 MB | 129.7–131.9 MB |
| Threads / processes | 85–90 / 1 | 87–91 / 1 |
| Startup (window / ready, median) | 494 / 539 ms | 502 / 541 ms |

No measurable change. New work only runs when used: EDID and DDC/CI are read when Monitor Control opens, the watchdog exists only during a countdown.

**Tests:** 139 unit tests pass (27 new: EDID parsing incl. 500 random inputs, layout snapping/validation, custom-mode limits).

**Found and fixed during owner testing:**
- Generic CVT timings at non-native sizes showed static on the 320 Hz panel; the trial was undone automatically. Custom modes now send the monitor's own EDID native timing and the GPU scales (matches NVIDIA Control Panel exactly at 320 Hz).
- Custom-resolution "Find" silently selected an existing mode higher up the page; it now applies (or creates) at once with the Keep/Revert prompt, and saved custom resolutions can be removed.
- Display-mode prompt didn't match the other Keep/Revert dialogs; all now share one dialog (separate window only when NOXEL's window is hidden).
- History said "1440×1080 → 1440×1080" for scaling-only changes; it now names the scaling.

**Known limitations:** custom resolutions are NVIDIA-only (AMD/Intel SDK licences, see SDK licences); DDC/CI needs the monitor device enabled and DDC/CI on in the monitor's menu; custom resolutions are refused on rotated displays; everything outside NVIDIA is untested.

## Phase 3: Display Diagnostics

| # | Feature | Status | Approach / limits | Depends on | Testing |
|---|---|---|---|---|---|
| 21 | Dead pixel test | ❌ | Steady full-screen colours per monitor, Esc to exit, no flashing. Doesn't claim repair. | — | UI test; exit shortcut test |
| 22 | Refresh / frame-skip test | ❌ | Slow marker plus frame grid; "software-reported" vs "physically verified" (photo) clearly separated. No strobing. | — | Owner test |

## Phase 4: Intelligent Automation

Master switch for all automation; rules engine with priorities; event-driven, no polling.

| # | Feature | Status | Approach / limits | Depends on | Testing |
|---|---|---|---|---|---|
| 23 | Game/app profiles | ❌ | Foreground-change hook (no admin, no polling). | Rules engine | Rule-resolution unit tests |
| 24 | Restore on close | ❌ | Snapshot before apply; restore on exit/focus loss. | 23, Phase 0 history | Restore tests |
| 25 | Global shortcuts | ✅ | Exists; Phase 0 added emergency reset. Next/previous preset to add. | — | Hotkey tests |
| 26 | Scheduled presets | ❌ | Timers that re-arm on resume and clock change. | Rules engine | Schedule tests |
| 27 | Day/night profiles | ❌ | Built on 26 with sunrise/sunset. | 26 | As 26 |
| 28 | Profiles by connected monitors | ❌ | Existing monitor-change events, matched by stable monitor ID. | Rules engine | Matching tests |
| 29 | Desktop shortcut per preset | ❌ | `.lnk` running `NOXEL.exe --preset=<id>`, forwarded to the running instance (Phase 0 `ShellShortcut` reusable). | — | Argument-routing tests |

## Phase 5: Gaming Utilities (module off by default)

| # | Feature | Status | Approach / limits | Depends on | Testing |
|---|---|---|---|---|---|
| 30 | Crosshair overlay | ⚠️ | Topmost click-through window: windowed/borderless only, not exclusive fullscreen. Per-game allow-list and a fairness/anti-cheat warning. No injection. | Module system | Owner in-game test; benchmark off/on |
| 31 | FPS + refresh overlay | ⚠️ | Refresh is easy; other games' FPS via ETW (PresentMon, MIT) needs admin or "Performance Log Users". | 30 | Benchmark off/on |
| 32 | Screen magnifier | ✅ feasible | Magnification API, shared with the colour matrix (single owner). Not in exclusive fullscreen. | Colour owner | Conflict tests |
| 33 | Session statistics | ❌ | Playtime from 23, optional FPS from 31; local only. | 23, 31 | Storage tests |

## Phase 6: Community and Connectivity (backend decision first)

| # | Feature | Status | Approach / limits | Depends on | Testing |
|---|---|---|---|---|---|
| 34 | Community preset browser | ❌ | Backend options with costs to present first: GitHub gallery repo ($0, PR moderation), Cloudflare Workers + D1 (~$0–5/mo), Supabase ($0–25/mo). Data-only presets, validated; no account needed to browse. | Backend choice | Validator fuzz tests |
| 35 | Ratings and downloads | ❌ | Needs a server-side store (not possible with the GitHub-only option). | 34 | — |
| 36 | Preview thumbnails | ❌ | Rendered locally from the look code (no uploads). | 34 | Render tests |
| 37 | Mobile remote (LAN) | ❌ | Local HTTPS/WebSocket page, off by default, LAN only, QR pairing + per-device token, never internet-exposed. | — | Security review; pairing tests |
| 38 | Discord Rich Presence | ❌ | Local IPC (discord-rpc-csharp, MIT). Needs an owner-created Discord app ID. Off by default. | — | Opt-in tests |

## Phase 7: Quality of Life and Reliability

| # | Feature | Status | Notes |
|---|---|---|---|
| 39 | Compact floating panel | ✅ | Exists (always-on-top compact view). |
| 40 | Tray quick controls | ✅ | Exists. |
| 41 | Backup and restore | 🟢 | Done in Phase 0. |
| 42 | Emergency reset shortcut | 🟢 | Done in Phase 0. |
| 43 | Custom accent colours | ✅ | Exists. |
| 44 | Customizable dashboard | ❌ | Card show/hide and order. |
| 45 | Portable mode | 🟢 | Done in Phase 0. |
| 46 | Crash recovery | 🟢 | Foundations done in Phase 0; each new engine (DDC, curves, LUT, HDR, arrangement) must add its own journal entry and recovery path. |
| 47 | Configuration history | 🟢 | Done in Phase 0; later phases add their change kinds. |

## Recommended order

Phase 0 → Phase 2 (safest first: 20 → 18 → 19 → 14/13 → 15/16 → 17 → 11/12) → Phase 1 → Phase 3 → Phase 4 → Phase 5
→ Phase 6 (after the backend and cost decision). Each needs the owner's approval to start.

---

## SDK licences

Checked individually on 2026-12-02 against the files in each official repository. NOXEL is GPL-3.0-only.
**Correction to the audit:** the audit said ADLX and IGCL were MIT-licensed. They are not.

| SDK | Licence (as read) | Redistribution | GPL-3.0 fit | Decision |
|---|---|---|---|---|
| NVAPI (NVIDIA/nvapi) | `License.txt`: `nvapi*.lib` under MIT | Allowed with notice | Compatible | ✅ In use (vibrance, display info). |
| AMD ADLX | "ADLX SDK License Agreement" (proprietary). Licence limited to software "for use solely with the appropriate AMD hardware"; object-code distribution only, under an end-user licence that must forbid reverse engineering and transfer and name AMD as third-party beneficiary (§2c, §3); may not be used in a way that requires it to be under a free-software licence (§4f); confidentiality clause (§12). | Only under AMD's EULA terms | **Conflicts** with GPL-3.0's no-further-restrictions rule | ⛔ Not used until resolved. Options: an owner-approved GPL §7 additional permission is **not** enough (the EULA terms themselves conflict); a separately licensed, optional AMD plugin distributed apart from NOXEL; or legal advice. AMD features stay on Windows-standard APIs meanwhile. |
| Intel IGCL (drivers.gpu.control-library) | "Intel Software License Agreement": use and redistribute "solely for use on Intel platforms", no reverse engineering. Runtime ships with the Intel driver. | Restricted to Intel platforms | **Likely conflicts** (field-of-use and reverse-engineering restrictions) | ⛔ Not used until resolved; same options as ADLX. Never bundle the driver DLLs. |
| PresentMon (GameTechDev) | MIT | Allowed with notice | Compatible | Candidate for 31. |
| discord-rpc-csharp | MIT | Allowed with notice | Compatible | Candidate for 38. |
| novideo_srgb | GPL-3.0 | — | Compatible licence | ⛔ Not used: relies on an undocumented NVIDIA colour-space API that drivers ≥ 531.79 reject while HDR is on (unreliable). |
| dwm_lut | GPL-3.0 | — | Compatible licence | ⛔ Not used: injects into DWM (excluded by the rules). |

## NVIDIA 3D LUT research

Superseded by **Safety and compatibility policy › 3D LUT research** near the top of this file.

## Architecture items (cross-phase)

1. One colour pipeline per display under a single owner; per-vendor backends with the Windows matrix/ramp as fallback; every backend journals for recovery. (Phase 1)
2. Change framework: snapshot → apply → confirm → auto-rollback → history, watchdog-protected. (Phase 0 ✅ for display modes; extend in Phase 2)
3. Automation rules engine with priorities and a master switch. (Phase 4)
4. Versioned settings with migrations and backups. (Phase 0 ✅)
5. Lazy optional modules, off by default. (Phases 5–6)

## Phase 0 results

Tested 2026-12-02 on the RTX 4060 Ti PC. Release builds of `pre-phase0` (v1.0.3) and Phase 0, same isolated test
profile, measured one after the other with nothing else running. Raw data: `artifacts/preview/phase0-perf.csv`,
`phase0-startup.csv`.

**Idle usage** (30 s per sample, 3 rounds each; the window-open and tray states were both measured):

| | v1.0.3 | Phase 0 |
|---|---|---|
| CPU | 0–0.05% (bursts in both builds: 0–781 ms/min) | 0–0.04% (0–625 ms/min) |
| GPU | 0% | 0% |
| Working set | 163.6–166.2 MB | 165.3–166.0 MB |
| Private memory | 124.9–133.1 MB | 129.1–131.9 MB |
| Threads | 87–93 | 86–94 |
| NOXEL processes | 1 | 1 |

A dedicated per-thread sample (30 s, window open) gave 0 ms CPU for both builds. An earlier run that overlapped a
preview build and launch showed inflated Phase 0 numbers; it was discarded and repeated.

**Startup** (process start → window, and → navigation ready; 8 runs each, intro off):
v1.0.3 median 496 / 591 ms · Phase 0 median 506 / 594 ms. No measurable difference.

**Background processes:** the watchdog exists only during a Keep/Revert countdown and exited in 0.1–3.1 s in every
case; the emergency listener is a thread-pool wait inside NOXEL (no process, no polling, no extra thread at rest).

**Tests:** 112 unit tests pass (19 new). Runtime checks in isolated copies:

| Check | Result |
|---|---|
| Existing settings/presets (your real files, copied) | v2 → v3, all 33 keys kept, user preset kept, old file backed up; only addition: the new emergency-reset shortcut |
| Settings › Recovery and backup card | Renders; all controls present |
| `--emergency-reset`, NOXEL not running | Restores journals and saved modes; no change when nothing differs |
| `--emergency-reset`, NOXEL running | Running copy resets off the UI thread |
| Safe mode | Third start after two killed sessions is in safe mode; next clean start normal |
| Watchdog (fake device `\\.\DISPLAY99`, real modes checked before/after) | Normal end: exits at once. Crash: acts ~0.1 s after exit. Hang: acts at the deadline. Bad args: exit 2. Real modes unchanged. |
| Backup → change settings → restore (through the real file dialogs) | Validated, confirmed, safety backup written, restarted, settings restored |
| Portable copy with `NOXEL-data` | Uses that folder, labelled "Portable edition"; profile data untouched |

**Bugs found and fixed during testing:** preset file dropped unknown top-level fields; an upgraded settings file
wasn't saved at once (upgrade could repeat); **restore was undone** by the exiting NOXEL saving its in-memory settings
(stores are now frozen during a restore or data move); turning portable mode off could recreate the folder it had
just renamed (now marked, and retired by the next start); watchdog history claimed success when Windows refused the
restore.

**Not verified (needs the owner):** watchdog during a real mode change (kill NOXEL during the countdown); the hotkey
undoing a real unconfirmed change; the portable switch round trip (it writes the real profile folder); AMD/Intel GPUs.

**Known limitations:** the watchdog covers changes made through NOXEL's Keep/Revert flow, not other apps' changes;
safe mode counts unclean ends by session start time; `Ctrl+Alt+Shift+R` may already be used by another app (it can be
rebound under Shortcuts, and the desktop shortcut works without it).
