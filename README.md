<div align="center">

<img src="docs/assets/latch-mark.png" width="96" height="96" alt="Latch" />

# Latch

**Ultrawide window zones, aspect-locked layouts, and no-injection borderless game pinning for Windows 10 & 11.**

[![CI](https://github.com/MattrAus/latch/actions/workflows/ci.yml/badge.svg)](https://github.com/MattrAus/latch/actions/workflows/ci.yml)
[![Release](https://github.com/MattrAus/latch/actions/workflows/release.yml/badge.svg)](https://github.com/MattrAus/latch/releases)
![Platform](https://img.shields.io/badge/platform-Windows%2010%20%2F%2011%20(x64)-0078D4)
![Runtime](https://img.shields.io/badge/.NET-10.0%20self--contained-512BD4)
[![Sponsor](https://img.shields.io/badge/sponsor-MattrAus-ea4aaa?logo=githubsponsors&logoColor=white)](https://github.com/sponsors/MattrAus)

</div>

![Latch Workspace — 32:9 Ultrawide Monitor Studio](docs/assets/latch-workspace.png)

---

## Why Latch?

Super-ultrawide (`32:9` / `21:9`) and multi-monitor displays are incredible for productivity, until a game forces full-width stretching or Windows snaps apps into awkward halves.

**Latch** carves any monitor into pixel-exact zones (including aspect-locked `16:9` or `21:9` center stages with side wings for Discord, browsers, or OBS) and keeps apps & borderless games locked cleanly in place — **100% out-of-process**, with zero DLL injection, zero kernel drivers, and zero polling overhead during gameplay.

---

## Highlights

- **Visual Zone Studio & Aspect Locks** — Split any display horizontally or vertically, drag seams live on screen, or lock a zone to exact `16:9`, `16:10`, `21:9`, or `4:3` proportions.
- **Borderless Game Pinning (`Force` Mode)** — Requires the game in **Borderless Windowed** (exclusive fullscreen cannot be snapped). Strips `WS_CAPTION` / `WS_THICKFRAME` / `WS_EX_TOPMOST` and uses event-driven Win32 `WINEVENT_OUTOFCONTEXT` hooks scoped to the game's PID (`0` background polls/sec during gameplay) to snap games right back if resolution or graphics settings reset the window. Elevated games need Latch running as Administrator.
- **App & Game Launch Rules** — Automatically switch monitor layouts when a specific `.exe` opens, snap or pin it into a target zone, and restore your everyday desktop layout as soon as the game exits.
- **Effortless Everyday Snapping**
  - **Shift + Drag** any window into a live glass zone overlay
  - **Snap on Maximize** into the zone under the window (`Alt + Maximize` bypasses to full monitor)
  - **Hover maximize** to open the Latch zone picker
  - **`Win + Arrow` Zone Navigation** across zones with clean modifier handling
- **Smart Unlatch Restore** — Dragging a latched window out without `Shift` (or pressing `Alt + Win + U`) automatically restores its original pre-Latch width and height.
- **Zero-UAC Elevated Startup** — Optional scheduled logon task (`LatchStartup`) starts Latch elevated in the system tray at Windows sign-in without UAC prompts, so elevated games and tools snap seamlessly.
- **Seamless Delta Updates** — Packaged with [Velopack](https://velopack.io/) (`Latch-win-Setup.exe`) for 1-click installs and tiny background delta updates from GitHub Releases. While the repository stays private, installed copies will not see those updates.

### App & Game Launch Rules

![Latch App & Game Rules](docs/assets/latch-rules.png)

---

## Installation

1. Download **`Latch-win-Setup.exe`** from the [**latest GitHub Release**](https://github.com/MattrAus/latch/releases).
2. Run `Latch-win-Setup.exe` — Latch installs per-user under `%LocalAppData%\Latch` (self-contained; no separate .NET runtime download required) and launches automatically.
3. The studio UI needs the **Microsoft Edge WebView2 Runtime**. Windows 11 usually already has it. On Windows 10, install the [Evergreen Runtime](https://developer.microsoft.com/microsoft-edge/webview2/) if Latch asks for it.
4. On first launch, choose startup, admin, and telemetry preferences, then click **Get Started**.
5. Installed builds check GitHub Releases. While the repository is private, About Latch reports that updates are not public yet.

Installers are **not Authenticode-signed** yet. Windows SmartScreen may warn on first run — choose **More info → Run anyway** if you trust the GitHub Release. See [`docs/INSTALL.md`](docs/INSTALL.md) for packaging and update details.

---

## Default Keyboard Shortcuts

All shortcuts can be customized or disabled in the **Shortcuts** tab using native key capture (`F1–F24`, numpad, navigation keys, and arbitrary modifier combinations supported).

| Shortcut | Action |
| --- | --- |
| `Shift` + Drag Window | Default bind-and-drag chord: preview zones and snap on release (mouse wheel / `1`–`9` switch presets while dragging). The chord is configurable in Preferences. |
| `Win` + `Left` / `Right` / `Up` / `Down` | Move focused window to adjacent zone |
| `Alt + Win + H` | Flash current monitor zones on screen |
| `Alt + Win + E` | Open interactive on-screen **Edit Zones** overlay |
| `Alt + Win + C` | Cycle next layout preset |
| `Alt + Win + Shift + C` | Cycle previous layout preset |
| `Alt + Win + N` | Center focused window in its zone (or on the monitor if not in a zone) |
| `Alt + Win + Z` | Undo last snap (window bounds Latch moved) |
| `Alt + Win + M` | Move focused window to the next monitor (same relative zone when possible) |
| `Alt + Win + Shift + M` | Move focused window to the previous monitor |
| `Alt + Win + [` / `]` | Expand / contract focused window across neighboring zones |
| `Alt + Win + \` | Swap focused window with the neighbor sharing the largest seam |
| `Alt + Win + Tab` | Cycle focus among windows stacked in the same zone |
| `Alt + Win + S` | Snap active window to the zone under the cursor |
| `Alt + Win + 1` … `9` | Send active window to zone 1–9 |
| `Alt + Win + A` | Apply aspect-aware equal columns for the current monitor |
| `Alt + Win + B` | Force borderless into zone (pin while open) |
| `Alt + Win + P` | Toggle continuous borderless pin |
| `Alt + Win + U` | Unlatch window / stop borderless pin |
| `Alt + Win + O` | Toggle always-on-top for the focused window |
| `Alt + Win + -` / `=` | Decrease / increase focused window opacity |
| `Alt + Win + L` | Show / focus the Latch studio window |
| `Alt + Win + T` | Tile all open windows on the current monitor into the active layout |

---

## CLI

Installed / local `Latch.exe` accepts one-shot commands (no separate CLI binary):

```text
Latch.exe --list-monitors
Latch.exe --apply-preset "Two-way horizontal"
Latch.exe --tile-all
Latch.exe --cycle
Latch.exe --help
```

`--list-monitors` and `--help` exit without opening the UI. Apply / tile / cycle run after Latch services start.

---

## Window management & Privacy

- **No injection, same class of Win32 window management as FancyZones** — Latch **never** calls `SetWindowsHookEx` with a DLL module handle, never uses `CreateRemoteThread` or `WriteProcessMemory`, and never reads game memory. Window tracking uses `SetWinEventHook(..., WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS)` and standard `SetWindowPos` / `GetWindowLongPtr` calls. Win+Arrow uses a low-level keyboard hook in the Latch process because Windows reserves that chord. Some anti-cheat products dislike any global hook, even without injection.
- **Strictly Opt-In Anonymous Telemetry** — Nothing is ever sent before you complete setup. Turning stats off deletes the local random `InstallId` and asks the telemetry Worker to drop that install’s stored rows. Payloads contain **zero** personal data (no usernames, machine names, window titles, `.exe` names, or file paths). Cloudflare still sees request IPs at the edge. Click **Inspect payload** inside the app to view the exact JSON.

Full details: [`docs/PRIVACY.md`](docs/PRIVACY.md). Third-party components: [`NOTICE.md`](NOTICE.md). Security reports: [`SECURITY.md`](SECURITY.md).

## Known limits

- Exclusive fullscreen cannot be snapped. Games need **Borderless Windowed**.
- Elevated games need Latch running as Administrator.
- Some anti-cheat titles may block global hooks or window moves even though Latch does not inject.
- FancyZones / PowerToys Snap can fight Latch for the same windows. Disable the other snap tool while using Latch.
- Windows 10 needs the WebView2 Runtime if it is not already installed.
- Builds are `win-x64` only. ARM64 Windows is not supported.
- Mixed-DPI and unusual monitor arrangements can need a layout refresh after a display change.
- Live game compatibility is not a certification. Exclusive fullscreen, kernel anti-cheat, and title-specific window quirks still apply.

---

## License & Support

- **License:** [MIT License](LICENSE) · [Third-party notices](NOTICE.md) · Publisher: **MattrAus**
- **Security:** [`SECURITY.md`](SECURITY.md)
- **Help & Troubleshooting:** [`.github/SUPPORT.md`](.github/SUPPORT.md) · [Report a Bug](https://github.com/MattrAus/latch/issues/new?template=bug_report.yml) · [Request a Feature](https://github.com/MattrAus/latch/issues/new?template=feature_request.yml)
- **Sponsor:** If Latch improves your ultrawide or gaming workflow, consider supporting ongoing development via [**GitHub Sponsors (@MattrAus)**](https://github.com/sponsors/MattrAus).

---

## Repository Structure & Building from Source

### Prerequisites
- Windows 10 / 11 (`x64`)
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
- [Node.js 22+](https://nodejs.org/) & [pnpm 10+](https://pnpm.io/)
- *(Optional, for installer packaging)* Velopack CLI: `dotnet tool install -g vpk --version 1.2.161`

### Project Layout

```text
├── src/
│   ├── Latch.Core/          # Pure .NET 10 layout tree, aspect solver, navigation & config math
│   ├── Latch.App/           # WPF desktop host, Win32 services, overlays & WebView2 bridge
│   └── Latch.UI/            # React 19 + TypeScript + Vite + Tailwind v4 + Base UI studio
├── tests/
│   └── Latch.Core.Tests/    # xUnit test suite for geometry, seams, navigation & restore math
├── workers/
│   └── latch-telemetry/     # Cloudflare Worker + D1 anonymous telemetry endpoint
├── build/                   # Local Velopack packaging & release-note extraction scripts
├── docs/                    # Installation, privacy & architecture notes
├── LICENSE
├── NOTICE.md
└── SECURITY.md
```

### Build, Test & Package Locally

```powershell
# 1. Lint & build the React UI (copied into Latch.App/WebUi at build time)
Push-Location src/Latch.UI
pnpm install
pnpm lint
pnpm build
Pop-Location

# 2. Build & run unit tests
dotnet build Latch.slnx -c Release
dotnet test tests/Latch.Core.Tests/Latch.Core.Tests.csproj -c Release

# 3. Package self-contained Latch-win-Setup.exe into Releases/
.\build\package-release.ps1
```
