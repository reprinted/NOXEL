# NOXEL roadmap

The persistent plan for the 47-feature expansion. **Update this file whenever a feature changes status**, so progress
survives between sessions (and between Claude and Codex; see `docs/CODEX-HANDOFF.md` and `docs/CLAUDE-HANDOFF.md`).

Last updated: 2026-12-02 · Current phase: **Phase 2 (display management) complete, tagged `post-phase2`, awaiting approval** · Branch: `phase2-display` · Rollback: tag `pre-phase2` (= `post-phase0`, approved)

## Ground rules (from the owner, in force for every phase)

- One phase at a time. **No phase starts without the owner's approval.** No commit, push, release or update without approval.
- Rollback point before each phase (git tag `pre-phaseN`, plus a patch of any uncommitted work).
- Preserve the Awakening N Eye intro, the liquid-glass identity, existing features, presets, preset codes and user settings.
  Don't redesign the interface unnecessarily; no placeholder features; never silently remove a feature.
- If something isn't feasible, say why and propose a safe alternative. No fake implementations.
- No DLL injection, game memory access, anti-cheat bypasses, unreliable workarounds or unsupported hardware modification.
  Never touch monitor firmware, voltage or hardware safety limits.
- Optional modules (gaming, community, remote, Discord, automation extras) are **off by default**.
- Idle resource use stays at the v1.0.3 baseline; measure before and after each phase.
- NVIDIA first (the only GPU available for testing), with an architecture that scales to AMD and Intel.
- Per-monitor colour stays a priority. Recording/screen-share compatibility must be labelled honestly per control.
- Every SDK's licence is checked individually before it is used (see [SDK licences](#sdk-licences)).
- Backend, hosting and running costs are presented before any Phase 6 work.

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
Recording note: only Windows colour-matrix effects show in recordings/screen shares; curves, Dark Boost, highlights,
LUTs and driver colour are applied at the GPU output and **don't**. Each control will be labelled.

| # | Feature | Status | Approach / limits | Depends on | Testing |
|---|---|---|---|---|---|
| 1 | Saturation up to 300% | 🟡 0–200% | Widen the matrix range; warn about clipping above ~200%. | — | Matrix unit tests; visual check; recording check |
| 2 | Sharpening | ⛔ desktop-wide filter | A desktop capture-and-redraw filter adds lag and fails in fullscreen. **Alternatives:** monitor sharpness via DDC/CI (15) and vendor driver sharpening where documented. | 15 | Per-monitor DDC capability test |
| 3 | Dark Boost / shadows | ❌ | Per-display curve (GDI ramp or vendor 1D LUT). | Curve engine | Ramp unit tests; restore-on-exit test |
| 4 | Highlights | ❌ | Same curve engine. | 3 | As 3 |
| 5 | Interactive RGB curves | ❌ | Curve engine plus editor. | 3 | Editor UI tests; ramp output tests |
| 6 | 3D LUT (.cube) | ⚠️ | No Windows desktop 3D-LUT API; **no public NVIDIA 3D-LUT API** (see [3D LUT research](#nvidia-3d-lut-research)). NVIDIA: approximate a LUT with matrix + per-channel 1D curves, labelled as an approximation, or Windows 11 ICC/MHC2. AMD/Intel true 3D LUT is **blocked by SDK licences** until resolved. Strict `.cube` validation (size ≤ 65, finite values, file size). No bundled LUTs. | 3, licences | Parser fuzz tests; approximation error report; restore tests |
| 7 | LUT intensity 0–100% | ❌ | Blend with identity before applying. | 6 | Blend unit tests |
| 8 | Colour temperature | ✅ | Exists (matrix). Per-monitor version is parked (`per-monitor-color.patch`). | — | — |
| 9 | Automatic blue-light filter | ❌ | Temperature on a schedule or sunset from a typed location; warn if Night Light is on. | 26 | Schedule tests incl. resume/clock change |
| 10 | HDR-compatible adjustments | 🟡 HDR detected, SDR-only controls disabled | Research spike (Windows ACM, vendor HDR). No HDR claims until verified on a real HDR display. | — | Owner HDR test |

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

Done before Phase 1, as requested. Conclusion: **there is no safe, documented way to apply a true desktop-wide 3D LUT on NVIDIA.**

- **NVAPI** (public) has no 3D-LUT or desktop colour-pipeline entry points. Its colour-related calls are vibrance
  (via undocumented setting IDs, already used and recoverable), HDR metadata and colour-format/bit-depth control.
- **novideo_srgb's approach** uses an undocumented NVIDIA colour-space-conversion call (a 3×3 matrix plus per-channel
  curves, not a 3D LUT). It stops working under HDR on drivers since 531.79. Undocumented and fragile: excluded.
- **dwm_lut** injects into the Desktop Window Manager: excluded (injection).
- **Safe options for NVIDIA:**
  1. *Approximate a `.cube` with a 3×3 matrix + per-channel 1D curves* (Windows colour matrix + GDI gamma ramp, both
     already used and recoverable). Exact for LUTs that are separable or linear-plus-curve; NOXEL would compute and show
     the approximation error and label it "approximated".
  2. *Windows 11 Auto Color Management / ICC with MHC2* (matrix + 1D, applied by Windows, survives HDR better).
     Per-display, documented. Requires generating an ICC profile; to research in Phase 1.
- **AMD and Intel** have true per-display 3D LUTs in their official SDKs, but both SDK licences currently conflict with
  NOXEL's GPL-3.0 (see above).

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
