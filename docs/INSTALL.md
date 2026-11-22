# Latch — install, private GitHub Releases, and updates

Latch ships on Windows with **[Velopack](https://docs.velopack.io/)**: a real setup installer, delta updates, and an out-of-process updater (`Update.exe`) — no DLL injection.

## Architecture

| Piece | Role |
| --- | --- |
| **Velopack `vpk pack`** | Builds `Latch-win-Setup.exe` (+ full/delta nupkg assets) from a published `win-x64` folder |
| **GitHub Releases** | Hosts Velopack assets (`releases.win.json`, `.nupkg`, setup exe) |
| **`LatchUpdateService`** | In-app check/download via `Velopack.Sources.GithubSource` |
| **DPAPI token file** | `%AppData%\Latch\github-release-token.dat` — PAT never stored in `config.json` or the repo |
| **`.github/workflows/release.yml`** | On tag `v*`: build UI → `dotnet publish` → `vpk pack` → `vpk upload github` |

Default update repo is baked at build time:

- MSBuild property `LatchGitHubRepoUrl` in `src/Latch.App/Latch.App.csproj` (`https://github.com/MattrAus/latch`)
- GitHub Actions variable `LATCH_GITHUB_REPO_URL` (`https://github.com/MattrAus/latch`, configured on the repo)
- Optional GitHub Actions variable `LATCH_TELEMETRY_URL` (`https://latch-telemetry.<subdomain>.workers.dev/v1/event` — see [`workers/latch-telemetry/README.md`](../workers/latch-telemetry/README.md))

Velopack pack id: **`Latch`** (`VelopackPackId`).

## One-time: create a private GitHub repo

1. Create a **private** repository on GitHub (e.g. `MattrAus/latch` — already created for this project).
2. Push this project to that repo.
3. In GitHub → **Settings → Actions → General**, allow workflows and `contents: write` (default `GITHUB_TOKEN` uploads releases).
4. (Optional) Set **Actions variable** `LATCH_GITHUB_REPO_URL` to `https://github.com/MattrAus/latch` if you want CI to embed that URL in builds.

Update the placeholder in `Latch.App.csproj` when developing locally, or pass:

```powershell
-p:LatchGitHubRepoUrl=https://github.com/MattrAus/latch
```

## Create a GitHub PAT (for **your machine** testing private updates)

CI uses `secrets.GITHUB_TOKEN` to publish. **Installed clients** need their own token to read private release assets.

1. GitHub → **Settings → Developer settings → Personal access tokens**
2. Prefer a **fine-grained token** on the private repo:
   - **Repository access**: only this repo
   - **Permissions**: **Contents** → **Read-only** (enough for Releases/assets)
3. Copy the token (starts with `ghp_` or fine-grained prefix).
4. In Latch: **Help → About Latch → Updates → Set token** (saved encrypted under `%AppData%\Latch\`).

Never commit tokens. Do not put PATs in `config.json` or environment variables checked into git.

## Cutting a release (CI)

Version for a release tag is taken from the **git tag** (`v0.1.0` → `0.1.0`). Keep `Version` in `Latch.App.csproj` aligned for local dev; tags drive production builds.

**Pre-release:** `0.x` tags (e.g. `v0.1.0`) and tags containing `alpha`, `beta`, or `rc` are published as GitHub **pre-releases**. Stable `1.x` tags are full releases unless they include a pre-release suffix.

```bash
git tag v0.1.0
git push origin v0.1.0
```

The **Release** workflow will:

1. `pnpm build` in `src/Latch.UI`
2. `dotnet publish` self-contained `win-x64`
3. `vpk pack` → `Releases/Latch-win-Setup.exe` (name may vary slightly by Velopack version)
4. `vpk upload github --publish` attached to the tag’s GitHub Release

Download the **Setup** asset from the release page for a clean install test.

## Local packaging (no upload)

```powershell
.\build\package-release.ps1 -Version 0.1.0 -GitHubRepoUrl "https://github.com/MattrAus/latch"
# Or omit -Version to use the 0.1.0 default while Latch is pre-1.0.
```

Run `Releases\*-Setup.exe` to install. In-app updates only work from an installed Velopack build, not from `dotnet run`.

## Test the update path

1. Install **v0.1.0** from the GitHub Release setup exe (or local `Releases` setup).
2. In About → Updates: confirm repo URL, save PAT, click **Check** (0.x clients read pre-releases).
3. Tag and push **v0.1.1** (or **v0.2.0**); wait for CI to finish and publish the pre-release.
4. In the installed app, **Check** again → **Install** → app restarts on the new version.

Optional: enable **Check on startup** in the same panel (installed builds only).

## Troubleshooting

| Symptom | Fix |
| --- | --- |
| “Install Latch with the Velopack setup exe…” | You’re running an unpackaged debug build; use the Setup exe |
| Rate limit / 404 on check | Add PAT for private repo; verify repo URL |
| CI `vpk download` fails on first release | Expected — workflow uses `continue-on-error`; deltas appear from the second release |
| Every Alt+Win shortcut “unavailable” in Shortcuts | Exit duplicate Latch instances in the tray, then rebind in **Shortcuts** (stored in `config.json` → `shortcuts`) |

## Security notes

- Treat user-supplied PATs like passwords; DPAPI protects them at rest for the current Windows user.
- Publishing uses `GITHUB_TOKEN` in CI only — not shipped in the client.
- Velopack’s updater is a separate process; it does not hook games or inject into other processes.