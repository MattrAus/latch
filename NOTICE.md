# Third-party notices

Latch itself is MIT-licensed. See [`LICENSE`](LICENSE).

Installed builds also ship or depend on the components below. This file lists the main runtime pieces, not every transitive build tool.

## Bundled with the Windows installer

| Component | Role | License |
| --- | --- | --- |
| [.NET 10](https://github.com/dotnet/runtime) runtime and Windows Desktop / WPF | Self-contained app runtime | MIT |
| [Velopack](https://github.com/velopack/velopack) | Installer and updater | MIT |
| [Microsoft.Web.WebView2](https://www.nuget.org/packages/Microsoft.Web.WebView2) | Studio UI host | Microsoft software license terms for the WebView2 SDK |
| Microsoft Edge WebView2 Runtime | Required on the PC to render the studio UI | Microsoft Edge WebView2 Runtime terms |

## Studio UI (bundled web assets)

The React studio is built into `Latch.App` and served locally. Direct production packages:

| Package | License |
| --- | --- |
| React, React DOM, Scheduler | MIT |
| `@base-ui/react` | MIT |
| `class-variance-authority`, `clsx`, `cn` | MIT / Apache-2.0 as published by each package |
| `lucide-react` | ISC |
| `motion` / Framer Motion | MIT |
| `next-themes` | MIT |
| `sonner` | MIT |
| Tailwind CSS | MIT |
| `tw-animate-css` | MIT |
| `@fontsource-variable/inter` (Inter) | SIL Open Font License 1.1 |

Inter is redistributed under the [SIL Open Font License 1.1](https://scripts.sil.org/OFL). The font files remain under OFL even though Latch is MIT.

## Telemetry Worker

[`workers/latch-telemetry`](workers/latch-telemetry) runs on Cloudflare Workers and D1. Those services are operated separately from the desktop installer.

License texts for NuGet and npm packages remain with those packages. If a notice here is incomplete, the upstream license still applies.
