# MaxTo 2.2.1 REA evidence ledger

Observations vs inferences are labeled. Static REA did not execute MaxTo.

## Artifact identity

| File | Role | Notes |
|------|------|-------|
| `MaxTo.Core.exe` | Engine | .NET Framework 4.7.2, CIL, SHA-256 `6171df20…ae88d8e`, MVID `c353435a-…` — Evidence `ev_54702f60…` |
| `MaxTo.UI.exe` | WPF UI | MahApps/Caliburn — Evidence `ev_2b1a8826…` |
| `MaxTo.Hook.x64.dll` | Native hook | Not managed (no CLI) — Evidence `ev_16bcfc0f…` |
| `MaxTo.DTO.dll` | License/update DTOs only | Not region model — Evidence `ev_b1823a99…` |

## Config (observed on disk)

- `%AppData%\Roaming\MaxTo\config.json` — presets as nested `type: split` trees; recipes list with `__builtin.*` ids
- `%AppData%\Roaming\MaxTo\Monitor\*.json` — per-monitor `active` split + identifiers (serial / device name)
- `%AppData%\Roaming\MaxTo\settings.json` — start with Windows, grid rows/cols legacy?, shortcuts

Preset node shape (observed):

```json
{
  "type": "split",
  "name": "Quarters",
  "splits": {
    "orientation": "Horizontal|Vertical",
    "distance": 0.0-1.0,
    "child1": null | <splits>,
    "child2": null | <splits>
  }
}
```

## Core types (observed metadata)

- `MaxTo.Core.Regions.RegionService` — `GetActiveRegionForMonitor`, `SetActiveRegionForMonitor`, `ResetRegions`, `RegionsChanged`, reload on config/VD/display change (user strings)
- `MaxTo.Core.Recipes.DefaultRecipeController` / `Keyboard.RecipeExecutor`
- `MaxTo.Core.Commands.Regions.ApplyCommand` / `CycleCommand` / `HighlightCommand`
- `IRegionHighlightManager`, `RegionHighlightForm*` (strings) — overlay for highlight

## Command / trigger surface (strings in Core)

**Commands:** `regions:apply|cycle|highlight|select`, `window:*` (move, maximize, …), `ui:open|close`, `settings:set`, `keyboard:hotkey` as trigger id

**Window triggers:** `window:opened`, `window:activated`, `window:moved`, `window:maximized`, …

Public docs also document recipe triggers/commands: https://docs.maxto.net/reference/

## Native boundary (managed declarations only)

ModuleRefs: user32, dwmapi, shcore, kernel32, advapi32, ntdll  
Notable imports: `SetWindowPos`, `SetWindowsHookEx` / `CallNextHookEx`, `EnumDisplayMonitors`, `GetDpiForMonitor`, `DwmGetWindowAttribute`, `SetLayeredWindowAttributes`

Inference: Core can install Win32 hooks itself; separate Hook DLLs likely for per-process maximize interception.

**Latch policy (locked):** Do **not** replicate MaxTo’s inject/hook-DLL path. Use out-of-process `SetWinEventHook` + `SetWindowPos` only, so Latch is not a foreign module inside game processes.

## Your features vs MaxTo today

| Want | MaxTo today | Latch plan |
|------|-------------|-------------|
| App launch → change layout | Likely `window:opened` + `regions:apply` recipe | First-class app→preset rules + same engine |
| Flash layout on swap | `regions:highlight` | Always-on flash UX when applying presets |
