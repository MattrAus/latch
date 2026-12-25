# Contributing to Latch

Thank you for your interest in contributing to Latch.

## Before Opening a Pull Request

- **Bug fixes and small improvements:** Feel free to open a pull request directly, or file a [bug report](https://github.com/MattrAus/latch/issues/new?template=bug_report.yml) first if behavior is unclear.
- **New features or UI changes:** Open a [feature request](https://github.com/MattrAus/latch/issues/new?template=feature_request.yml) first so we can align on scope and UX before you spend time implementing it.
- **Security vulnerabilities:** Do not open a public issue or pull request. Report vulnerabilities privately via [GitHub Security Advisories](https://github.com/MattrAus/latch/security/advisories/new) as described in [`SECURITY.md`](SECURITY.md).

## Core Guardrails

1. **Out-of-process Win32 only:** Latch never injects DLLs, creates remote threads, or reads or writes another process's memory. Keep all window tracking and placement strictly out-of-process (`SetWinEventHook` with `WINEVENT_OUTOFCONTEXT`, `SetWindowPos`, and standard Win32 window styles).
2. **Lightweight background footprint:** Avoid polling loops or heavy per-tick allocations in background window hooks, overlays, and live previews.
3. **Privacy by design:** Never log or transmit personal data, usernames, machine names, window titles, executable names, or file paths. Review [`docs/PRIVACY.md`](docs/PRIVACY.md) before touching telemetry or diagnostics.
4. **Clean-room implementation:** Contribute only original work or appropriately licensed open-source code compatible with the [MIT License](LICENSE).

## Local Development

### Prerequisites

- Windows 10 or Windows 11 (`x64`)
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
- [Node.js 24 LTS](https://nodejs.org/) and [pnpm 10+](https://pnpm.io/)
- Microsoft Edge WebView2 Runtime (preinstalled on Windows 11)

### Build and Verify

```powershell
# 1. Install, lint, and build the React studio UI
pnpm --dir src/Latch.UI install --frozen-lockfile
pnpm --dir src/Latch.UI lint
pnpm --dir src/Latch.UI build

# 2. Typecheck the telemetry Worker (when touching workers/latch-telemetry)
pnpm --dir workers/latch-telemetry install --frozen-lockfile
pnpm --dir workers/latch-telemetry typecheck

# 3. Build and run the .NET solution and unit tests
dotnet build Latch.slnx -c Release --nologo
dotnet test Latch.slnx -c Release --no-build --nologo
```

## License

By contributing to Latch, you agree that your contributions will be licensed under the [MIT License](LICENSE).
