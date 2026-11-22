# Latch — MaxTo behavior-parity rebuild

**Goal:** Clean-room Windows region/window manager with MaxTo 2.2.1 *capability* parity, then add app-launch layout switching and a layout-flash overlay.

**Not in scope:** Pixel-perfect MaxTo UI, licensing, Squirrel auto-update, Raygun telemetry, or copying MaxTo code/assets.

**Reference install:** `C:\Users\Matthew\AppData\Local\MaxTo\app-2.2.1` (MaxTo 2.2.1.772)  
**User config observed:** `%AppData%\Roaming\MaxTo\`

---

## Architecture (Latch)

```mermaid
flowchart LR
  subgraph ui [Latch.App WPF]
    Tray[Tray]
    EditRegions[Edit regions]
    Settings[Settings recipes]
    Overlay[Highlight overlay]
  end
  subgraph core [Latch.Core]
    Regions[RegionEngine]
    Presets[PresetStore]
    Snap[SnapService]
    Recipes[RecipeEngine]
    WinEvt[WindowEvents]
  end
  subgraph native [Win32]
    User32[user32 SetWindowPos]
    WinEvents[SetWinEventHook out-of-process]
  end
  Tray --> Recipes
  EditRegions --> Regions
  Settings --> Recipes
  Overlay --> Regions
  Recipes --> Regions
  Recipes --> Overlay
  WinEvt --> Recipes
  Snap --> User32
  Regions --> Snap
```

**Stack:** .NET 9 WPF (`net9.0-windows`), System.Text.Json, Win32 P/Invoke (user32 / dwmapi / shcore).

**Hard constraint — no game-style injection:** Never use `SetWindowsHookEx` DLL injection, `CreateRemoteThread` / `LoadLibrary` into other processes, or companion hook DLLs (MaxTo’s `MaxTo.Hook.*.dll` model). Window control stays out-of-process: `SetWinEventHook` (WINEVENT_OUTOFCONTEXT), `SetWindowPos`, style changes, hotkeys. This is intentional for anti-cheat / Easy Anti-Cheat / BattlEye friendliness.

**Fullscreen / games (decision locked):**
- **Do not** ship virtual-display / IddCx drivers in Latch. Creating multiple logical displays on one panel needs a kernel display driver (signing, admin, update fragility). Exclusive fullscreen still owns one entire logical output; splitting an ultrawide into fake monitors is a different product. Custom display drivers can also trip security/anti-cheat scrutiny.
- **Do** treat games as **borderless windowed + force place**: strip topmost/maximize/popup-exclusive styles where possible, `SetWindowPos` into the target region, and **re-assert** on a short timer because many “borderless” titles reset size every frame or on focus.
- Implemented: `BorderlessForceService` — Alt+Win+B (15s re-assert), Alt+Win+P (pin until unpin), Alt+Win+U (clear). Heuristic warn if window looks exclusive-fullscreen; still attempts force. No injection.
- If a title stays true exclusive DXGI fullscreen, switch the game to Borderless; Latch cannot flip swap chains without injection.

---

## Behavior-parity checklist (from MaxTo evidence + docs)

### Regions & presets
- [x] Binary split tree (H/V, fractional `distance`, nested children) — matches observed `config.json` / `Monitor/*.json` shape
- [ ] One active region layout per monitor
- [ ] Named presets; apply / cycle
- [ ] Change-regions editor (split / merge / drag divider)
- [x] Built-in starter presets (two-way, quarters, ultrawide three-way, etc.)


### Snapping
- [x] Maximize → region under cursor / active region policy
- [ ] Hotkey move / expand / contract / swap / center / grid positions (builtin recipe set)
- [ ] Snap-to window / region / screen with distance (config `behavior.snap`)
- [ ] Optional margins

### UI
- [x] Tray icon: change regions, settings, quit
- [x] Region highlight overlay (`regions:highlight` / flash on cycle)
- [ ] Resize/placement overlay (Win+Alt+Space equivalent) — Phase 2 if needed after core snap
- [x] Aspect-aware equal columns + divider snap helpers (editor wiring pending)

### Recipes
- [ ] Trigger + command model
- [ ] Triggers (v1): `keyboard:hotkey`, `window:opened`, `window:activated`, monitor connect/disconnect
- [ ] Commands (v1): `regions:apply`, `regions:cycle`, `regions:highlight`, window move/maximize/center
- [ ] Config persistence for custom recipes

### Later (parity stretch)
- [ ] Virtual-desktop-specific regions
- [ ] CLI command surface
- [ ] Passive / elevated companion process (only if required)

---

## Post-parity enhancements (your asks)

1. **App-launch layout rules** — first-class UI: map process/exe → preset (+ monitor), backed by `window:opened` → `regions:apply` (+ optional highlight).
2. **Layout flash overlay** — on any preset apply/cycle, briefly draw the template outline (and name) on the target monitor(s); tunable duration/opacity.
3. **Aspect-aware spacing** — when placing dividers / generating layouts, snap split distances so leaf regions land on common aspect ratios (16:9, 16:10, 4:3, 21:9, 1:1, …) for the monitor’s pixel size; equal-gap tiling helpers for “perfectly spaced” columns/rows.

---

## Phases

| Phase | Deliverable |
|-------|-------------|
| 0 | REA evidence ledger + this plan |
| 1 | Scaffold solution; region model + JSON load/save; unit tests for split→rects |
| 2 | Win32 tray/highlight/maximize — done |
| 2b | Hardening: monitor cache, DPI overlay, DWM bounds, gated re-assert, WinEventHub — done |
| 3 | Change-regions UI + aspect snap while dragging — done (Alt+Win+E) |
| 4 | Recipe engine + JSON config (`%AppData%\Latch\config.json`) — done |
| 4b | Phase C: pixel-perfect geometry, reconcile EnumWindows, elevation warn — done |
| 5 | Rules UI polish; more hotkey parity; daily-driver bake-off vs MaxTo |

---

## Legal / engineering rules

- Clean-room: observe behavior, configs, public docs, and REA metadata; write original code.
- Do not ship MaxTo binaries, resources, or decompiled C#.
- Prefer compatible *ideas* (split trees, recipe IDs) over identical branding/schemas if that conflicts with clarity.
