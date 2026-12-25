# Latch — install, releases, and updates

Latch ships on Windows with **[Velopack](https://docs.velopack.io/)**: a real setup installer, delta updates, and an out-of-process updater (`Update.exe`) — no DLL injection.

Release builds check **GitHub Releases** and never ask the user for a GitHub token.

## Architecture

| Piece | Role |
| --- | --- |
| **Velopack `vpk pack`** | Builds `Latch-win-Setup.exe` (+ full/delta nupkg assets) from a published `win-x64` folder |
| **GitHub Releases** | Hosts Velopack assets (`releases.win.json`, `.nupkg`, setup exe) |
| **`LatchUpdateService`** | In-app check/download via `Velopack.Sources.GithubSource` (no token in Release builds) |
| **`.github/workflows/release.yml`** | On tag `v*`: build UI → `dotnet publish` → `vpk pack` → `vpk upload github` |

Updates and support links point directly to `https://github.com/MattrAus/latch` (and `https://github.com/sponsors/MattrAus`).

Optional GitHub Actions variable: `LATCH_TELEMETRY_URL` (`https://latch-telemetry.<subdomain>.workers.dev/v1/event` — see [`workers/latch-telemetry/README.md`](../workers/latch-telemetry/README.md)).

Velopack pack id: **`Latch`** (`VelopackPackId`). Publisher / pack author: **MattrAus**.

## Signing (unsigned for now)

Release installers are **not Authenticode-signed**. Windows SmartScreen / Defender may show an unrecognized-app warning on first download or run. That is expected until code signing is added. Prefer downloading only from [official GitHub Releases](https://github.com/MattrAus/latch/releases).

## Install (end users)

1. Download **`Latch-win-Setup.exe`** from the latest GitHub Release.
2. If SmartScreen appears, use **More info → Run anyway** when you trust the source.
3. Latch installs per-user under `%LocalAppData%\Latch` and launches automatically.
4. The studio window needs the **Microsoft Edge WebView2 Runtime**. Windows 11 usually includes it. On Windows 10, install the [Evergreen Runtime](https://developer.microsoft.com/microsoft-edge/webview2/) if Latch cannot start the UI.
5. Installed builds check GitHub Releases and never ask for a token.
6. Uninstall removes the app, startup entry, and WebView2 cache (`%LocalAppData%\Latch\WebView2`). Layouts and rules stay in `%AppData%\Latch` so a reinstall can reuse them. Auto-update never deletes `config.json`. For a full reset after uninstall, delete `%AppData%\Latch` or run `Latch.exe --purge-user-data`.

Games: set **Borderless Windowed**. Exclusive fullscreen cannot be snapped. If the game runs as Administrator, run Latch as Administrator too.

Known limits: exclusive fullscreen, some anti-cheat titles, FancyZones/PowerToys snap conflicts, ARM64, and mixed-DPI quirks. See the README **Known limits** section.

Privacy overview: [`PRIVACY.md`](PRIVACY.md). License: [MIT](../LICENSE). Security reports: [`SECURITY.md`](../SECURITY.md).

## Cutting a release (CI)

Product version lives in **`Directory.Build.props`**. Bump `<Version>` there, add a changelog section, then tag. Keep the tag aligned with that file. The release workflow still stamps the published build from the git tag.

**Pre-release:** tags containing `alpha`, `beta`, or `rc` are published as GitHub **pre-releases**. Normal version tags, including `vX.Y.Z`, are published as full GitHub releases and marked latest so they appear on the repository homepage. `v0.1.4` itself was published as a pre-release because that tag was cut before this workflow change.

```bash
git tag vX.Y.Z
git push origin vX.Y.Z
```

The **Release** workflow will:

1. `pnpm build` in `src/Latch.UI`
2. `dotnet publish` self-contained `win-x64`
3. `vpk pack` → `Releases/Latch-win-Setup.exe` (name may vary slightly by Velopack version)
4. `vpk upload github --publish` attached to the tag’s GitHub Release

Download the **Setup** asset from the release page for a clean install test.

## Local packaging (no upload)

```powershell
.\build\package-release.ps1
# Or pass -Version to override Directory.Build.props.
```

Run `Releases\*-Setup.exe` to install. In-app updates only work from an installed Velopack build, not from `dotnet run`.

## Test the public update path

1. Install an older Setup from GitHub Releases (or a local `Releases` build).
2. Open **About Latch → Updates** and click **Check**.
3. Tag and push a newer version; wait for CI to publish.
4. **Check** again → **Install** → confirm **Restart Latch** to launch the new version.

Optional: enable **Check on startup** in the same panel (installed builds only).

## Beta updates (opt-in)

Stable builds only see full GitHub releases from `main` (tags like `vX.Y.Z`). Beta builds are pre-releases tagged on the `beta` branch (for example `vX.Y.Z-beta.1`).

1. Open **About Latch**, click the overflow menu beside **Check** in **Updates**, and turn on **Receive beta updates**. Latch checks for the latest beta automatically.
2. While **Receive beta updates** is on, Latch checks both beta pre-releases and newer stable releases.
3. To return to stable: open the same menu, turn **Receive beta updates** off, and use **Return to stable** to install the latest full release (Velopack downgrades the installed version if latest stable is older than your current beta).

CI also runs on pushes to the `beta` branch. After this change lands on `main`, create `beta` from `main` on the remote if it does not exist yet:

```bash
git push origin origin/main:refs/heads/beta
```

## Private update testing (Debug maintainers only)

Release Velopack packs never embed a token and never prompt for one.

For **Debug** builds only, maintainers can exercise private or pre-release GitHub feeds:

1. Create a fine-grained PAT with **Contents: Read-only** on the private repo (or a classic PAT with `repo`).
2. Put `LATCH_GITHUB_TOKEN=…` in `%AppData%\Latch\.env.development` (preferred for installed builds), **or** a gitignored repo-root `.env` / `.env.local`, **or** the process environment.
3. Either:
   - `dotnet run --project src/Latch.App` (Debug) for UI-only checks that do not need Velopack install state, **or**
   - Pack an installed Debug build: `.\build\package-release.ps1 -Configuration Debug` then run `Releases\Latch-win-Setup.exe` (in-app Check uses the AppData token).

`LatchUpdateService` reads the env var into `GithubSource` only under `#if DEBUG`. Never commit tokens. Never bake `LATCH_GITHUB_TOKEN` into Release packs or CI publish folders.

## Troubleshooting

| Symptom | Fix |
| --- | --- |
| “Install Latch with the Velopack setup exe…” | You’re running an unpackaged debug build; use the Setup exe |
| SmartScreen / unrecognized app | Expected while unsigned — download from official Releases only |
| Latch says it needs WebView2 | Install the [Evergreen WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/), then start Latch again. Windows 10 PCs without Edge updates are the usual case. |
| About shows “Updates aren't public yet” | Release packs never embed a token. If this appears, confirm the machine can reach GitHub Releases. Debug builds can set `LATCH_GITHUB_TOKEN` for private feed testing. |
| Rate limit on check | Wait and retry. Confirm the machine can reach `api.github.com`. |
| CI `vpk download` fails on first release | Expected — workflow uses `continue-on-error`; deltas appear from the second release |
| Every Alt+Win shortcut “unavailable” in Shortcuts | Exit duplicate Latch instances in the tray, then rebind in **Shortcuts** (stored in `config.json` → `shortcuts`) |

## Security notes

- Publishing uses `GITHUB_TOKEN` in CI only — not shipped in the client.
- Velopack’s updater is a separate process; it does not hook games or inject into other processes.
- Older installs may have had `%AppData%\Latch\github-release-token.dat`; current builds delete that legacy file on startup and no longer store a PAT.
