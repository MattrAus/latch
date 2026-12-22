# Latch Support

Thanks for using **Latch**! Here is the fastest way to troubleshoot common setups, report bugs, or suggest improvements.

---

## Quick Troubleshooting

| Issue | Fix |
| --- | --- |
| **Game or app ignores Shift+Drag / Win+Arrow / Force mode** | Set the game to **Borderless Windowed**. Exclusive fullscreen cannot be snapped. Elevated apps (many games, launchers, Task Manager, admin terminals) require Latch to run elevated too. Open **Preferences → Always run as Admin** — Windows only asks for UAC once. |
| **Settings file was damaged** | Latch keeps a backup (`config.json.bak`) and the damaged file (`config.json.corrupt-*`) in `%AppData%\Latch`. Open **Preferences → Open logs folder** if you need the recovery note. |
| **Windows SmartScreen says "Windows protected your PC"** | Builds are not Authenticode-signed yet. Download `Latch-win-Setup.exe` only from [**official GitHub Releases**](https://github.com/MattrAus/latch/releases), then click **More info → Run anyway**. |
| **Global shortcut shows "Unavailable"** | Another app (or a duplicate tray instance of Latch) already registered that hotkey. Quit any extra tray instance, or rebind/disable the shortcut in the **Shortcuts** tab. |
| **In-app update says "Install Latch with the Velopack setup exe…"** | Delta updates require installing via `Latch-win-Setup.exe` (into `%LocalAppData%\Latch`), not running an unpackaged build. |
| **Reset or back up your layouts & rules** | Open **Preferences → Open config folder** (`%AppData%\Latch\config.json`). Close Latch from the tray before replacing or deleting `config.json`. Uninstall removes the WebView2 cache and leaves `%AppData%\Latch` in place so a reinstall keeps your layouts. Auto-update never deletes `config.json`. For a full reset, delete that folder or run `Latch.exe --purge-user-data`. |
| **A monitor was plugged in, unplugged, or scaled** | Latch refreshes displays after the change. If a zone overlay looks wrong, wait a moment or flash the layout again. |

More setup and update details: [`docs/INSTALL.md`](../docs/INSTALL.md) · Privacy details: [`docs/PRIVACY.md`](../docs/PRIVACY.md)

---

## Reporting Bugs & Requesting Features

- **Found a bug?** Open a [**Bug Report**](https://github.com/MattrAus/latch/issues/new?template=bug_report.yml) (or click **Help → Report a bug…** inside Latch to pre-fill your version, Windows build, and display geometry).
- **Have an idea?** Open a [**Feature Request**](https://github.com/MattrAus/latch/issues/new?template=feature_request.yml).
- **Before opening a new issue**, please search [existing issues](https://github.com/MattrAus/latch/issues) in case a fix or workaround is already tracked.

---

## Supporting Latch

Latch is free, open-source software released under the [MIT License](../LICENSE) with zero ads, paywalls, or invasive tracking.

If Latch makes your ultrawide or multi-monitor setup better, consider supporting ongoing development (and future Windows code-signing certificates) via [**GitHub Sponsors (@MattrAus)**](https://github.com/sponsors/MattrAus).
