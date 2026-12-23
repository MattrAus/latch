# Latch privacy

Latch is designed to keep personal data off the network by default.

## What stays on your PC

- Layouts, rules, shortcuts, and preferences live in `%AppData%\Latch\config.json`. That file can include executable names and paths for launch rules.
- Extracted app icons are cached locally for the studio UI.
- Crash and warning notes are written to `%AppData%\Latch\logs\latch.log`. Logs are not uploaded by Latch.
- Optional elevated startup uses a Windows scheduled task (`LatchStartup`) on your account only.
- While the Latch window is focused, Workspace can show a **live desktop preview**. Latch copies the current screen into that local thumbnail and stops when the window is unfocused. The preview is not uploaded.

Nothing in those files, logs, or the live preview is uploaded by Latch.

## Anonymous usage stats (opt-in)

Telemetry is **off until you finish first-run setup** and only runs if you enable **Share anonymous usage stats**.

When enabled, Latch periodically POSTs a small JSON payload to:

`https://latch-telemetry.mtr.gg/v1/event`

Payloads are built so they contain **no personal data**: no usernames, machine names, window titles, `.exe` names, or file paths. You can open **Inspect payload** in Preferences to see the exact JSON before or after consenting.

The telemetry Worker stores the random `InstallId` plus the coarse snapshot needed for aggregate counts. It does not store IP addresses. Cloudflare still sees request IPs at the edge, as with any HTTPS site.

The ingest token inside a desktop build is extractable, like any secret shipped in a client app. The Worker still requires that token, rate limits, and schema checks. It is a noise filter, not proof that a caller is an official Latch install.

Turning telemetry **off** immediately deletes the local random `InstallId` GUID from disk and POSTs that id to `https://latch-telemetry.mtr.gg/v1/forget` so the Worker can delete the matching install and event rows. If the PC is offline, local unlink still happens and a later opt-in creates a new id.

## Updates

Installed builds check [GitHub Releases](https://github.com/MattrAus/latch/releases) for Velopack packages. Release builds do not require a GitHub token. While the repository is private, About Latch reports that updates are not public yet. Latch does not send your files or config as part of an update check.

## Bug reports

**About Latch → Report a bug** opens a public GitHub issue form. Latch pre-fills version, Windows build, privilege mode, and monitor resolutions. Those issues are public. Do not paste logs, window titles, or file paths you do not want published. See [`SECURITY.md`](../SECURITY.md) for vulnerability reports.

## Questions

Open a [GitHub Issue](https://github.com/MattrAus/latch/issues), or use **About Latch → Support guide**.
