# Latch Support

Thanks for using **Latch**. This page covers the fastest fixes, then how to report a bug or request a feature.

Current release: [**v1.0.0**](https://github.com/MattrAus/latch/releases/tag/v1.0.0)

## Quick troubleshooting

| Issue | What to do |
| --- | --- |
| **A game or app ignores drag snap, Win+Arrow, or Force mode** | Set the game to **Borderless Windowed**. Exclusive fullscreen cannot be snapped. Elevated apps need Latch running elevated too. Open **Preferences → System & Privacy → Always run as Admin**. |
| **Maximize snaps into a zone when you wanted the full monitor** | Hold **Alt** while clicking Maximize. That bypasses zone snap for that click. |
| **Settings file was damaged** | Latch keeps `config.json.bak` and the damaged file (`config.json.corrupt-*`) in `%AppData%\Latch`. Open **About Latch → Logs**, or **Preferences → System & Privacy → Folders: Logs**. |
| **Latch cannot start the studio window** | Install the [Microsoft Edge WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/). Windows 11 usually already has it. |
| **FancyZones or PowerToys is also snapping windows** | Disable the other snap tool while using Latch. Two zone managers fighting over the same window is a common conflict. |
| **A game with anti-cheat ignores snap or Win+Arrow** | Latch does not inject, but some anti-cheats still block global hooks or window moves. Use Borderless Windowed, and treat anti-cheat titles as unsupported unless you have confirmed that game yourself. |
| **Windows SmartScreen says “Windows protected your PC”** | Builds are not Authenticode-signed yet. Download `Latch-win-Setup.exe` only from [official GitHub Releases](https://github.com/MattrAus/latch/releases), then click **More info → Run anyway**. |
| **A global shortcut shows Unavailable** | Another app, or a second Latch tray instance, already owns that hotkey. Quit the extra instance, or rebind the shortcut on the **Shortcuts** tab. |
| **In-app update says to install Latch with the Velopack setup exe** | Updates only work from an installed build under `%LocalAppData%\Latch`. Run `Latch-win-Setup.exe` instead of an unpackaged `Latch.exe`. |
| **About Latch says updates are not public yet** | Expected while `MattrAus/latch` is private. Release builds never ask for a GitHub token. Public in-app updates start when the repository is public. |
| **Reset or back up layouts and rules** | Open **Preferences → System & Privacy → Folders: Config** (`%AppData%\Latch\config.json`). Quit Latch from the tray before replacing `config.json`. Uninstall keeps that folder. For a full reset, delete it or run `Latch.exe --purge-user-data`. |
| **A monitor was plugged in, unplugged, or scaled** | Latch refreshes displays after the change. If a zone overlay looks wrong, wait a moment or flash the layout again. |

More install and update detail: [`docs/INSTALL.md`](../docs/INSTALL.md)  
Privacy detail: [`docs/PRIVACY.md`](../docs/PRIVACY.md)

## Report a bug or request a feature

- **Bug:** open a [Bug Report](https://github.com/MattrAus/latch/issues/new?template=bug_report.yml). In Latch, use **About Latch → Report a bug** or the tray **Help → Report a bug…** item. Those links pre-fill version, Windows build, privilege mode, and monitor geometry. GitHub issues are public — do not paste logs, window titles, or paths you do not want published.
- **Security:** do not file a public issue for a vulnerability. Follow [`SECURITY.md`](../SECURITY.md).
- **Idea:** open a [Feature Request](https://github.com/MattrAus/latch/issues/new?template=feature_request.yml), or use **About Latch → Feature request**.
- Search [existing issues](https://github.com/MattrAus/latch/issues) before opening a new one.

The bug form expects the same field names Latch sends: `version`, `windows`, `privilege`, and `monitors`. A pre-filled report looks like `v1.0.0`, `Windows NT 10.0.26100.0`, `Administrator`, and `1: 5120x1440 (Primary)`.

## Support Latch

Latch is free and open source under the [MIT License](../LICENSE).

If it helps your ultrawide or multi-monitor setup, you can support development and future code signing on [GitHub Sponsors (@MattrAus)](https://github.com/sponsors/MattrAus).
