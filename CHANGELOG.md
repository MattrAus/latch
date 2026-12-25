# Changelog

All notable changes to **Latch** are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

## [1.1.1] - 2026-12-25

### Changed
- **About Latch updates**: Moved the **Receive beta updates** toggle into an advanced overflow menu beside **Check**, keeping the Updates panel compact on the stable channel while showing a subtle `Beta` badge when opted in or running a pre-release build.

## [1.1.0] - 2026-12-25

### Added
- **Opt-in beta update channel**: Turn on **Receive beta updates** in About to test pre-releases tagged from the `beta` branch. Turning it off while running a beta build offers **Return to stable** to switch back to the latest full release.

### Changed
- **Version**: Product version is stored once in `Directory.Build.props`. Local packs, the UI preview, and docs read that value instead of keeping separate copies.
- **Dependencies and CI**: Updated UI, test, and telemetry worker packages and hardened GitHub workflows.

## [1.0.1] - 2026-12-25

### Changed
- **First load**: A fresh install no longer adds a Discord launch rule. Latch does not move windows from a rule until setup is finished and the user has created or kept a rule.

## [1.0.0] - 2026-12-25

### Added
- **Security contact** — [`SECURITY.md`](SECURITY.md) points vulnerability reports at GitHub private advisories instead of public issues.
- **Third-party notices** — [`NOTICE.md`](NOTICE.md) lists the runtime, installer, WebView2, and studio UI licenses shipped with Latch.
- **Telemetry forget** — Turning anonymous stats off asks the Worker to delete that install’s stored rows.

### Changed
- **.NET 10 LTS** — Latch now targets .NET 10 so self-contained installers ship a supported runtime. .NET 9 reached end of support on 10 Nov 2026.
- **Docs and issue forms** — Support, install, privacy, and README notes match the current About, Preferences, and shortcut labels. Bug reports keep the `version`, `windows`, `privilege`, and `monitors` fields that Latch pre-fills.
- **Public-release notes** — README no longer claims anti-cheat certification. Install docs mention WebView2 on Windows 10. Privacy notes cover the live desktop preview, public bug reports, Cloudflare edge IPs, and telemetry deletion.
- **Preferences size** — The Preferences dialog keeps one height across Snapping, Zone Behavior, and System & Privacy.
- **Zone gap control** — None stays a separate button. Gap is a matching-height button whose fill, from the left edge to the slider pipe, matches the gap Latch will apply. None hides the pipe and dims the slider.
- **Preferences toggles** — Snapping, zone, and system switches use the default size so they are easier to hit.
- **Preferences rows** — Labels and descriptions sit closer, descriptions are slightly smaller, and toggles plus gap controls are larger than the original compact size without matching the full text-block height. Anonymous stats copy no longer uses an em dash.
- **First-run setup** — Welcome uses the same labels, descriptions, and middle-size toggles as Preferences. Start with Windows stays off until you turn it on. The snap hint is on the welcome card. Zone layouts flash after setup finishes, not while the welcome dialog is open.
- **Logs** — Preferences is the only place that opens the logs folder. About Latch no longer has a second Logs button.
- **Public updates** — README, install, privacy, and support notes no longer say the repository is private. Installed builds can check GitHub Releases without a token.

## [0.1.4] - 2026-12-23

### Added
- **Workspace live preview** — The monitor stage can show a live desktop thumbnail while Latch is focused, with the Latch window drawn as chrome and a static stage so the preview does not recurse.
- **Workspace app-card drag** — Grab a zone app card to move that window into another zone. A floating icon and name badge follows the pointer while dragging.

### Changed
- **Header and navigation** — One 40px title bar with segmented section tabs, Ctrl+, for Preferences, and Stop Forcing / About / caption buttons on the same row.
- **Workspace stage** — Zone app rows can be moved between zones, and the Zone popover can force borderless or create a launch rule.
- **Preset gallery** — Import and export live in an overflow menu, with layout filters when many presets exist.
- **Preferences** — Two-pane categorized dialog for snapping, zone behavior, and system settings.
- **Rules and Shortcuts** — Layout sits above the zone diagram, running apps can be suggested as rules, and unused zone shortcuts stay collapsed.
- **Zone labels** — Overlay and editor labels use the Win11 glass plaque style, including compact layouts.
- **Live preview cost** — Preview stops when Latch is unfocused, focused capture is capped at 10 fps, idle frames skip recomposite, and Shift+drag highlights stay current by caching occupancy for the drag.

### Fixed
- **Dark-mode menus** — Dialogs, menus, and tooltips no longer flash or blur the backdrop.
- **Private update feed** — A 404 from the still-private GitHub Releases feed is treated as expected until the public release.

### Notes
- Installers remain **unsigned**.
- The GitHub repository is still private, so installed copies will not see this update until the repo is public.

## [0.1.3] - 2026-11-27

### Fixed
- **Display hot-plug and DPI** — Latch refreshes monitor bounds, layouts, and overlays after `WM_DISPLAYCHANGE`, DPI, or work-area changes so snap and flyouts do not keep stale geometry.
- **Uninstall cache** — Velopack uninstall removes `%LocalAppData%\Latch\WebView2` and keeps `%AppData%\Latch`. Auto-update never deletes `config.json`. Run `Latch.exe --purge-user-data` for a full settings reset.
- **Damaged settings** — a corrupt `config.json` is copied aside, then Latch restores `config.json.bak` or defaults instead of silently starting blank.
- **Sleep and unlock** — monitors are refreshed and shortcuts re-registered after resume or session unlock.
- **Crash notes** — unexpected errors are written to `%AppData%\Latch\logs\latch.log`. Preferences and About can open that folder.

### Notes
- Marvel Rivals live snap was **not run**: leftover launcher/config folders exist, but no game executable was found on this machine. Use Borderless Windowed; exclusive fullscreen is unsupported.
- Installers remain **unsigned**. Uninstall keeps `%AppData%\Latch`.

### Added
- **Win+Arrow across displays** — at the outer zone, the arrow continues onto the adjacent monitor (same edge overlap as Windows display arrangement).
- **Workspace stage** — all displays are shown together, arranged from their desktop origins.

### Security
- **Telemetry** — welcome sharing and Run as Administrator start off. The client only posts to the built-in telemetry URL or real loopback, and sends `X-Latch-Ingest-Token` when the pack was built with `LATCH_TELEMETRY_INGEST_TOKEN`.
- **Telemetry worker** — `POST /v1/event` fails closed until `INGEST_TOKEN` is set. The rate-limit pepper is no longer a source literal.
- **Elevated rules** — an elevated Latch seals rules, shortcuts, and the admin flag. If that file changes outside this process, rules and custom shortcuts stay paused until you save them from the elevated window.
- **Startup updates** — a staged update no longer contacts GitHub for release notes when "Check for updates on startup" is off. Notes already stored with the package are still shown.

### Changed
- **Edit Launch Rule dialog** — Placement mode cards, collapsed layout picker, restore under layout, and When it applies behind progressive disclosure (trigger cards, then wait, flash / bring forward).
- **App picker** — Open chip aligns right; Browse lives beside search in the dropdown.
- **Borderless rules** — Always pin while the app is open (timed 15s/30s hold options removed from the dialog).
- **Maximize zone picker** — Renamed from Caption snap flyout; stays topmost and turns off Windows snap layouts on maximize hover while enabled so the shell UI no longer covers Latch.
- **Maximize into zone** — Full-screen bypass is now **Alt** (not Shift), so it no longer fights the default Shift+Drag snap chord. Drag-to-top Aero maximize no longer also zone-snaps when drag-to-snap is on.
- **Preferences** — Grouped into Dragging / Maximize / Keyboard / Zones; clearer maximize and zone labels.
- **Workspaces** — Moved off Rules onto the Layouts toolbar menu (save dialog + restore/delete; no `window.prompt`).
- **Force borderless hotkey / tray** — Pins while open (matches Borderless rules), not a 15s hold.

### Removed
- **Gaming session** one-shot compose button (layout + game pin + Discord side).
- **Game pocket 16:9** — Built-in aspect-locked pocket preset, dock/pocket zone roles, and related editor/UI. Legacy saved pockets migrate to Ultra-wide three-way on load.

## [0.1.2] - 2026-11-27

### Added
- **Fit-aware drag preview** — Zone hover shows a silhouette of the window Latch will place (full zone fill vs centered fixed size).
- **Snap undo** — `Alt + Win + Z` undoes the last Latch placement (rebindable in Shortcuts).
- **Empty-zone gravity** — Prefer unoccupied zones when dragging or using Win+Arrow; optional pack-on-vacate (off by default).
- **Soft spatial memory** — Remembers last snapped zone per app/monitor as a drag / Win+Arrow hint (never auto-places); clearable in Preferences.
- **Layout share** — Export/import `latch-layout/v1` JSON from the preset gallery; best-effort FancyZones template import.
- **Bind + Drag** — Editable modifier chord for drag snap (Disabled / plain Drag / Bind+Drag) in Preferences.
- **Caption snap flyout** — Latch-owned maximize-button zone picker for other windows (no Explorer hook).
- **Default layout** — Per-monitor Default preset restored on startup instead of silent Auto columns.

### Changed
- **Fixed-size soft snap** — Size is probed in place, then a single animation to fill or center (no corner-jump then recenter).
- **Square corners when zone-filling**; centered / constrained placements keep the app’s default corners.
- **Rules list** — Soft/Force/Layout mode chips dropped for an enable toggle plus compact meta chips.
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
