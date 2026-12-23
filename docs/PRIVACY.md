# Latch privacy

Latch is designed to keep personal data off the network by default.

## What stays on your PC

- Layouts, rules, shortcuts, and preferences live in `%AppData%\Latch\config.json`.
- Extracted app icons are cached locally for the studio UI.
- Optional elevated startup uses a Windows scheduled task (`LatchStartup`) on your account only.

Nothing in those files is uploaded by Latch.

## Anonymous usage stats (opt-in)

Telemetry is **off until you finish first-run setup** and only runs if you enable **Share anonymous usage stats**.

When enabled, Latch periodically POSTs a small JSON payload to:

`https://latch-telemetry.mtr.gg/v1/event`

Payloads are built so they contain **no personal data**: no usernames, machine names, window titles, `.exe` names, file paths, or IP storage on our side beyond normal Cloudflare edge logs. You can open **Inspect payload** in Preferences to see the exact JSON before or after consenting.

Turning telemetry **off** immediately deletes the local random `InstallId` GUID from disk so later events cannot be correlated with earlier ones.

## Updates

Installed builds check [GitHub Releases](https://github.com/MattrAus/latch/releases) for Velopack packages. Release builds do not require a GitHub token. While the repository is private, About Latch reports that updates are not public yet. Latch does not send your files or config as part of an update check.

## Questions

Open a [GitHub Issue](https://github.com/MattrAus/latch/issues), or use **About Latch → Support guide**.
