# NOXEL security overview

This document describes the security-relevant behavior of the public NOXEL source code and the current stable release. It is intended to help users and reviewers find the evidence behind the project's security and privacy claims.

**Scope:** This is a project-maintained technical overview, not an independent security audit, malware analysis, or guarantee that every downloaded file is safe. The implementation and documentation can change; check the source and release corresponding to the version you use.

## Source and release locations

- Source code: https://github.com/reprinted/NOXEL
- Official Windows releases: https://github.com/reprinted/NOXEL-Releases/releases
- Vulnerability reporting: [SECURITY.md](../SECURITY.md)
- Build instructions: [BUILD.md](BUILD.md)
- Technical architecture: [ARCHITECTURE.md](ARCHITECTURE.md)
- Hardware test record: [TESTING.md](TESTING.md)
- Known limitations: [KNOWN-LIMITATIONS.md](KNOWN-LIMITATIONS.md)

NOXEL is distributed under GPL-3.0-only. The source repository and release repository are separate. The matching source tag for a release is linked from that release's notes.

## What NOXEL accesses on Windows

NOXEL is a desktop display utility. Its Windows integration is used for the following functions:

| Area | Interfaces / behavior | Purpose |
|---|---|---|
| Display configuration | \`QueryDisplayConfig\`, \`DisplayConfigGetDeviceInfo\`, \`EnumDisplaySettingsEx\`, \`ChangeDisplaySettingsEx\` | Read monitor information and available modes, apply and revert display-mode changes |
| Color adjustments | Windows Magnification API (\`MagSetFullscreenColorEffect\`), \`GetDeviceGammaRamp\` / \`SetDeviceGammaRamp\` | Apply supported Windows color-matrix and gamma-ramp adjustments |
| NVIDIA vibrance | NVIDIA NVAPI DVC interface | Read and adjust NVIDIA digital vibrance where supported |
| Monitor controls | Windows device/display APIs and DDC/CI | Read monitor information and request supported brightness, contrast, enable/disable and arrangement operations |
| Global hotkeys | \`RegisterHotKey\` | Register user-configured keyboard shortcuts; NOXEL does not use keyboard hooks for these shortcuts |
| System tray and notifications | \`Shell_NotifyIcon\` and normal Windows UI facilities | Provide tray controls and notifications |

Some operations depend on the GPU driver, monitor firmware, Windows version, and display connection. Unsupported controls are intended to be disabled with an explanation rather than presented as universally available. See [known limitations](KNOWN-LIMITATIONS.md).

### Privileges

NOXEL is designed to run as a normal desktop application. The application requests administrator approval for Monitor Control operations that enable or disable a monitor device. Ordinary display and color controls do not require the application to run elevated.

Windows may display its own prompts or restrictions depending on the operation and system configuration.

### Process interaction

The documented architecture uses Windows display APIs and NVIDIA's driver interface. NOXEL does not inject code into games or other processes, read other processes' memory, or install a keyboard hook for its global hotkeys. Gaming Safety Mode is enabled by default. This is a description of the current project implementation, not a guarantee about future versions.

## Network activity and privacy

The public README documents:

- No telemetry.
- No user accounts.
- Settings and presets stored locally as JSON under \`%LOCALAPPDATA%\\NOXEL\`.
- The application's update check contacts the GitHub API for \`reprinted/NOXEL-Releases\` over HTTPS.
- Telegram links open in the user's browser when clicked; they are not background application telemetry.

The application does not need a NOXEL account or a separate NOXEL-hosted service to operate. Building the source requires network access to restore NuGet dependencies; that is build-time activity, not the application's documented runtime update behavior.

These statements describe the intended and documented behavior. They are not a substitute for an independent network traffic assessment.

## Update integrity

The updater downloads releases from the official \`NOXEL-Releases\` repository over HTTPS. Before installing an update, NOXEL checks:

1. The downloaded file's size.
2. Its SHA-256 digest against the release asset digest and \`SHA256SUMS.txt\`.
3. The version reported by the downloaded executable against the release version.

A mismatch causes the update to be rejected. The release preparation script also generates \`SHA256SUMS.txt\` for the portable executable and installer.

**Important distinction:** A checksum can detect a changed or corrupted file when compared with a trusted checksum. A checksum alone does not prove who produced the file. GitHub-hosted release assets are not currently Authenticode code-signed, so Windows SmartScreen may show an unfamiliar-app warning.

## Build and verification status

The repository includes [documented build instructions](BUILD.md) and a GitHub Actions workflow that builds and tests the source on Windows. On version-tag builds, the workflow also generates a GitHub artifact attestation for its CI-built \`NOXEL.exe\`.

The attestation describes the source repository and workflow that produced that CI artifact. It is useful provenance evidence, but it does **not** by itself prove that a separately uploaded file in \`NOXEL-Releases\` is byte-for-byte identical to the CI artifact.

The CI artifact is a reference build for inspection and comparison. It is not currently the official release publishing pipeline.

### What is not yet established

- Byte-for-byte reproducible builds have not been demonstrated.
- Official release executables are not currently Authenticode code-signed.
- VirusTotal scan reports are not yet published systematically for every release.
- NOXEL has not undergone a published independent security audit.
- The hardware test record covers a limited set of configurations; see [GPU compatibility](GPU-COMPATIBILITY-AUDIT.md).

Do not interpret a passing CI build, checksum, or artifact attestation as proof that software is free of vulnerabilities or malware.

## Reporting security issues

Please use the private reporting process in [SECURITY.md](../SECURITY.md). Do not publish exploit details in a public issue before coordinating with the maintainer.
