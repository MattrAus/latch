# Latch Anonymous Telemetry Worker (Cloudflare Workers + D1)

First-party, zero-PII anonymous telemetry receiver for **Latch**.

- **Zero personal data**: Never reads or stores IP addresses, usernames, machine names, window titles, `.exe` names, or file paths.
- **Endpoints**:
  - `POST /v1/event` — receives anonymous `install`, `update`, and `heartbeat` snapshots from opted-in Latch clients (`https://.../v1/event`). Requires header `X-Latch-Ingest-Token` matching the `INGEST_TOKEN` secret.
  - `POST /v1/forget` — deletes the stored install and event rows for one `installId` when the user turns telemetry off. Same ingest token and rate limits as `/v1/event`.
  - `GET /v1/stats` — returns live aggregate counts (total installs, 30-day active, version distribution, update events, setting adoption %, display aspect ratios). Protected by `Authorization: Bearer <STATS_BEARER_TOKEN>`.
  - `GET /health` — liveness probe.

## 1. Deploy to Cloudflare (one-time, free tier)

```powershell
cd workers/latch-telemetry
pnpm install

# 1) Create the D1 SQLite database and paste the returned database_id into wrangler.jsonc
pnpm dlx wrangler d1 create latch-telemetry-db

# 2) Apply the schema remotely
pnpm dlx wrangler d1 execute latch-telemetry-db --remote --file=./schema.sql

# 3) Set a private bearer token so you can query GET /v1/stats
pnpm dlx wrangler secret put STATS_BEARER_TOKEN

# 4) Set the ingest token. POST /v1/event rejects every caller until this is set.
#    Pack Latch with the same value in LATCH_TELEMETRY_INGEST_TOKEN (not committed).
pnpm dlx wrangler secret put INGEST_TOKEN

# 5) Generate binding types & deploy
pnpm run cf-typegen
pnpm run deploy
```

## 2. Wire the Worker URL into Latch

Once deployed (e.g. `https://latch-telemetry.<your-subdomain>.workers.dev/v1/event`):

- **GitHub Actions**: Set repository variable `LATCH_TELEMETRY_URL` (`gh variable set LATCH_TELEMETRY_URL --body "https://latch-telemetry.<your-subdomain>.workers.dev/v1/event"`).
- **Local builds**: Set `<LatchTelemetryUrl>` in `src/Latch.App/Latch.App.csproj` or pass `-p:LatchTelemetryUrl=...`.

## 3. Query your stats anytime

With `.dev.vars` containing `STATS_BEARER_TOKEN=...` locally (gitignored):

```powershell
cd workers/latch-telemetry
pnpm run stats
```

Or via `curl`:

```powershell
curl -H "Authorization: Bearer <YOUR_STATS_BEARER_TOKEN>" `
  https://latch-telemetry.mtr.gg/v1/stats
```
