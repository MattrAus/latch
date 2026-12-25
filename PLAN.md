# Latch — product plan (shipped 0.1.x)

**Goal:** Ultrawide-first Windows zone manager: custom layouts, Shift+Drag snap, borderless pin for games, app launch rules, and Velopack updates — without injection.

**Stack:** .NET 10 WPF host + WebView2 (`Latch.UI`), `Latch.Core` pure geometry, Win32 out-of-process (`SetWinEventHook` WINEVENT_OUTOFCONTEXT, `SetWindowPos`, `RegisterHotKey`). Packaging: **Velopack** → GitHub Releases.

**Hard constraint:** No DLL injection, no `CreateRemoteThread` / remote `WriteProcessMemory`, no IddCx virtual displays. Games = borderless windowed + force place / pin.

```mermaid
flowchart LR
  subgraph ui [Latch.App plus WebView2]
    Tray[Tray menu]
    Studio[Workspace studio]
    Rules[Rules panel]
    Overlay[Highlight overlay]
  end
  subgraph core [Latch.Core]
    Regions[RegionGeometry]
    Presets[BuiltinPresets]
    Session[LayoutSession]
  end
  subgraph native [Win32]
    User32[SetWindowPos]
    WinEvents[SetWinEventHook OOP]
  end
  Studio --> Session
  Rules --> Session
  Tray --> Session
  Overlay --> Regions
  Session --> Regions
  WinEvents --> Rules
  Regions --> User32
```

---

## Shipped checklist

### Regions & presets
- [x] Binary split tree (H/V, fractional distance, nested)
- [x] One active layout per monitor + named presets + cycle forward/back
- [x] Full-screen Edit Zones overlay (Alt+Win+E)
- [x] 15 built-in presets (2–6 zones) + custom create/rename/delete
- [x] Aspect-aware equal columns (Alt+Win+A + studio **Columns** button)

### Snapping & window actions
- [x] Shift+Drag snap + seam span; mid-drag wheel / 1–9 layout switch
- [x] Win+Arrow zone navigation
- [x] Snap on maximize (Alt bypass); maximize zone picker
- [x] Center / expand / contract / swap / same-zone focus cycle
- [x] Monitor throw; tile-all into zones; distance snap to nearby windows
- [x] Optional always-on-top / opacity hotkeys

### Borderless / games
- [x] Force borderless pin while open / unlatch (Alt+Win+B / P / U)
- [x] Soft-resistant heuristics

### Rules & memory
- [x] App rules UI (exe → preset / zone / snap mode)
- [x] Triggers: on launch, on focus, on restore; delay; steal-focus toggle
- [x] Restore layout on close; per-monitor default layouts
- [x] Workspace profiles (save / restore snapshot of apps→zones)
- [x] Monitor reconnect reapplies default layouts

### App shell
- [x] Tray menu (Layouts / Window / Help); Show Latch hotkey
- [x] Shortcuts tab with native capture; Shortcuts README truth
- [x] Velopack updates + banner (MB progress, release notes); unsigned Setup / SmartScreen documented (no Authenticode)
- [x] CLI: `Latch.exe --list-monitors` | `--apply-preset` | `--tile-all` | `--cycle` | `--help`

### Explicit non-goals
- [ ] Paid Authenticode / EV signing
- [ ] Per-monitor taskbars / wallpapers / Alt+Tab replacement
- [ ] Injection / exclusive-fullscreen hooks / IddCx
- [ ] Continuous auto-tiling WM (yabai-style)

---

## Near-term polish (optional)
- Global rule exclude-exe editor in Preferences
- Jump List on the taskbar button (mirrors tray)

---

## Legal / engineering
- Clean-room vs MaxTo / FancyZones: observe behavior and public docs; write original code.
- Do not ship third-party binaries or decompiled sources.
