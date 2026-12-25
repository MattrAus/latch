## Summary

Describe what changed and why. Link any related issue.

## Verification

- [ ] `pnpm --dir src/Latch.UI lint && pnpm --dir src/Latch.UI build` passes
- [ ] `dotnet test Latch.slnx -c Release --nologo` passes
- [ ] `pnpm --dir workers/latch-telemetry typecheck` passes (if telemetry worker files changed)
- [ ] Tested relevant window behavior on Windows 10/11 (DPI scaling, multi-monitor, or elevation if applicable)

## Architecture and Privacy Check

- [ ] Keeps window management 100% out-of-process (no DLL injection, remote threads, or game memory access)
- [ ] Collects zero personal data, window titles, executable names, or local paths in logs or telemetry
