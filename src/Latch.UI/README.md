# Latch.UI

React 19 studio UI for Latch. The WPF host loads the production build from WebView2.

## Scripts

```powershell
pnpm install
pnpm lint
pnpm build
pnpm dev
```

`pnpm build` writes `dist/`, which `Latch.App` copies into `WebUi` at build time.

## Layout

- `src/App.tsx` — title bar, Workspace / Rules / Shortcuts tabs, Preferences, and About
- `src/components/latch/` — studio panels and dialogs
- `src/components/ui/` — shared controls
- `src/lib/bridge.ts` — WebView2 host messages

Host commands and events are defined by `Latch.App` (`WebUiBridge`). Keep UI types aligned with that bridge.
