# Windows 11 look (Latch shell)

Latch stays React + shadcn inside WebView2. This branch maps WinUI / Windows app design onto existing tokens and WPF chrome. Behavior (snap, rules, updates) is unchanged.

## Canonical references

- [Design principles for Windows 11](https://learn.microsoft.com/en-us/windows/apps/design/design-principles) — Effortless, Calm, Personal, Familiar, Complete
- [Windows app design](https://learn.microsoft.com/en-us/windows/apps/design/)
- [Typography](https://learn.microsoft.com/en-us/windows/apps/design/signature-experiences/typography)
- [Geometry](https://learn.microsoft.com/en-us/windows/apps/design/signature-experiences/geometry)
- [Color](https://learn.microsoft.com/en-us/windows/apps/design/signature-experiences/color)
- [Mica](https://learn.microsoft.com/en-us/windows/apps/design/style/mica) and [materials](https://learn.microsoft.com/en-us/windows/apps/develop/ui/materials)
- [Title bar](https://learn.microsoft.com/en-us/windows/apps/design/basics/titlebar-design)
- [NavigationView](https://learn.microsoft.com/en-us/windows/apps/develop/ui/controls/navigationview)

Where [Fluent 2 on the web](https://fluent2.microsoft.design/) disagrees with the Windows app pages above, the Windows app pages win.

## Measurements we implement

| Token / surface | Value |
| --- | --- |
| Font | `"Segoe UI Variable", "Segoe UI", sans-serif` (system; no webfont) |
| Body | 14px Regular; titles Semibold; sentence case |
| Control corner | 4px (`ControlCornerRadius`) |
| Overlay / dialog corner | 8px (`OverlayCornerRadius`) |
| Window corner | 8px via DWM when restored; 0 when maximized / snapped |
| Standard control height | 32px |
| Focus stroke | 2px accent |
| Title bar height | 32px; 16px app icon; caption buttons full-bleed |
| Inactive title bar | Fade title / icon / captions (host `isWindowActive`) |
| Navigation | Top NavigationView (≤5 sections: Workspace, Rules, Shortcuts) |
| Window base | Mica (`DWMWA_SYSTEMBACKDROP_TYPE` = MainWindow); solid fallback when transparency is off |
| Content layers | Low-opacity `LayerFillColorDefault` on page sections; page chrome transparent so Mica shows |
| Transient overlays | Acrylic-like / solid popover fill; menus use overlay radius |

Accent color continues to come from the host (`WindowsThemeService`) into CSS variables. Accent is for interaction state only; neutrals follow light/dark theme fills.
