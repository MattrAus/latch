# Changelog

All notable changes to **Latch** are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

### Changed
- **Publisher identity** — Assembly and Velopack packages identify **MattrAus**; About shows publisher and copyright.
- **Public updates** — In-app updates use public GitHub Releases with no user-facing GitHub PAT. Legacy DPAPI token files are removed on startup.
- **MIT license & privacy doc** — Root `LICENSE` and [`docs/PRIVACY.md`](docs/PRIVACY.md).

### Notes
- Installers are **not Authenticode-signed**. Windows SmartScreen may warn on first run until code signing is added. Download only from official GitHub Releases.

## [0.1.1] - 2026-11-22

### Changed
- **Accent-matched shell icon** — Taskbar, window, and tray icons redraw from the Windows accent color (same mark as the in-app title tile) and refresh when Personalization changes.
- **Larger zone app rows** — Workspace / Rules occupants show bigger rows with extracted app icons.

## [0.1.0] - 2026-11-22

Initial pre-release of **Latch** for Windows 10 & 11 (`win-x64`).

### Highlights
- **Monitor Zone Studio & Live On-Screen Editor** — Carve ultrawide (`32:9`, `21:9`) and multi-monitor setups into arbitrary split trees with live seam dragging, customizable pixel gaps, and exact aspect-ratio locks (`16:9`, `16:10`, `21:9`, `4:3`).
- **Event-Driven Borderless Game Pinning (`Force` Mode)** — Strips window chrome (`WS_CAPTION`, `WS_THICKFRAME`, `WS_EX_TOPMOST`) and pins borderless games into any target zone using `WINEVENT_OUTOFCONTEXT` hooks scoped strictly to the game's PID (`0` background polls/sec during normal gameplay; instant re-enforcement if the game resets resolution or fullscreen styles).
- **App & Game Launch Rules** — Automatically switch monitor layouts when a target `.exe` opens, snap or pin it into a chosen zone, and optionally restore your previous layout when the app closes.
- **Everyday Window Snapping**
  - `Shift` + drag window snapping with glass zone preview overlays
  - Snap-on-Maximize into the zone under the cursor (`Shift` + Maximize bypasses to full monitor)
  - Caption-button hover zone picker flyout
  - `Win + Arrow` directional zone navigation (preserving native `Win` key release and `Ctrl + Win + Arrow` virtual desktop switching)
  - Smooth spring-interpolated snap animations
- **Pre-Latch Window Restore** — Dragging a latched window out without `Shift`, clicking **Unlatch**, or pressing `Alt + Win + U` restores its original pre-Latch dimensions.
- **Custom Global Shortcuts** — Rebind or disable any global action via native Win32 key capture (`F1–F24`, numpad, navigation keys, and multi-modifier combos).
- **Zero-UAC Admin Startup & Single-Instance Tray** — Optional `LatchStartup` scheduled logon task (`/RL HIGHEST`) launches Latch elevated in the system tray at Windows sign-in with zero UAC prompts.
- **Velopack Installer & Delta Updates** — Self-contained `Latch-win-Setup.exe` installer (`win-x64`) with in-app GitHub Releases update checks.

### Installation
Download **`Latch-win-Setup.exe`** below and run it — no separate .NET runtime required. Builds are unsigned; SmartScreen may prompt on first run.
