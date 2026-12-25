interface EdgeRateLimiter {
  limit(options: { key: string }): Promise<{ success: boolean }>
}

export interface ExtraEnv {
  STATS_BEARER_TOKEN?: string
  INGEST_TOKEN?: string
  INGEST_LIMITER?: EdgeRateLimiter
  STATS_LIMITER?: EdgeRateLimiter
}

type AppEnv = Env & ExtraEnv

type TelemetryEventType = "install" | "update" | "heartbeat"

interface SettingsSnapshot {
  dragSnapEnabled: boolean
  dragSnapModifiers: number
  snapOnMaximize: boolean
  captionSnapFlyout: boolean
  animateWindowSnap: boolean
  winArrowSnap: boolean
  zoneGapPx: number
  startWithWindows: boolean
  alwaysRunAsAdmin: boolean
  ruleCount: number
  customPresetCount: number
}

interface TelemetryPayload {
  event: TelemetryEventType
  installId: string
  appVersion: string
  previousVersion?: string | null
  osBuild: number
  arch: string
  isElevated: boolean
  monitorCount: number
  primaryAspect: string
  settings: SettingsSnapshot
}

const UUID_RE =
  /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i
const SEMVER_SAFE_RE = /^[0-9A-Za-z.+_-]{1,32}$/
const MAX_BODY_BYTES = 4096

function jsonResponse(body: unknown, status = 200): Response {
  return new Response(JSON.stringify(body), {
    status,
    headers: {
      "content-type": "application/json; charset=utf-8",
      "cache-control": "no-store",
      "x-content-type-options": "nosniff",
      "referrer-policy": "no-referrer",
    },
  })
}

async function readBoundedText(
  request: Request,
  maxBytes: number
): Promise<{ ok: true; text: string } | { ok: false; status: number; error: string }> {
  const contentLengthHeader = request.headers.get("content-length")
  if (contentLengthHeader !== null) {
    const contentLength = Number(contentLengthHeader)
    if (!Number.isFinite(contentLength) || contentLength < 0) {
      return { ok: false, status: 400, error: "invalid_content_length" }
    }
    if (contentLength > maxBytes) {
      return { ok: false, status: 413, error: "payload_too_large" }
    }
  }

  if (!request.body) {
    return { ok: false, status: 400, error: "empty_body" }
  }

  const reader = request.body.getReader()
  const chunks: Uint8Array[] = []
  let total = 0

  try {
    while (true) {
      const { done, value } = await reader.read()
      if (done) break
      if (value) {
        total += value.byteLength
        if (total > maxBytes) {
          await reader.cancel()
          return { ok: false, status: 413, error: "payload_too_large" }
        }
        chunks.push(value)
      }
    }
  } catch {
    return { ok: false, status: 400, error: "invalid_body" }
  }

  if (total === 0) {
    return { ok: false, status: 400, error: "empty_body" }
  }

  const merged = new Uint8Array(total)
  let offset = 0
  for (const chunk of chunks) {
    merged.set(chunk, offset)
    offset += chunk.byteLength
  }

  return { ok: true, text: new TextDecoder().decode(merged) }
}

async function verifyBearerTokenConstantTime(
  authHeader: string,
  expectedToken: string
): Promise<boolean> {
  return verifySecretConstantTime(authHeader, `Bearer ${expectedToken}`)
}

async function verifySecretConstantTime(presented: string, expected: string): Promise<boolean> {
  const enc = new TextEncoder()
  const [actualDigest, expectedDigest] = await Promise.all([
    crypto.subtle.digest("SHA-256", enc.encode(presented)),
    crypto.subtle.digest("SHA-256", enc.encode(expected)),
  ])
  return crypto.subtle.timingSafeEqual(actualDigest, expectedDigest)
}

function logJson(
  level: "info" | "warn" | "error",
  msg: string,
  fields: Record<string, unknown> = {}
): void {
  console.log(
    JSON.stringify({
      level,
      msg,
      ts: new Date().toISOString(),
      ...fields,
    })
  )
}

function clampInt(value: unknown, min: number, max: number, fallback: number): number {
  if (typeof value !== "number" || !Number.isFinite(value)) {
    return fallback
  }
  return Math.max(min, Math.min(max, Math.trunc(value)))
}

function toBoolInt(value: unknown, fallback = false): number {
  return (typeof value === "boolean" ? value : fallback) ? 1 : 0
}

function parsePayload(raw: unknown): TelemetryPayload | null {
  if (!raw || typeof raw !== "object") {
    return null
  }
  const obj = raw as Record<string, unknown>

  const event = obj.event
  if (event !== "install" && event !== "update" && event !== "heartbeat") {
    return null
  }

  if (typeof obj.installId !== "string" || !UUID_RE.test(obj.installId)) {
    return null
  }

  if (typeof obj.appVersion !== "string" || !SEMVER_SAFE_RE.test(obj.appVersion)) {
    return null
  }

  const prev =
    typeof obj.previousVersion === "string" && SEMVER_SAFE_RE.test(obj.previousVersion)
      ? obj.previousVersion
      : null

  const arch =
    typeof obj.arch === "string" && /^[A-Za-z0-9_-]{1,16}$/.test(obj.arch)
      ? obj.arch
      : "X64"

  const primaryAspect =
    typeof obj.primaryAspect === "string" && /^[0-9A-Za-z:._-]{1,16}$/.test(obj.primaryAspect)
      ? obj.primaryAspect
      : "unknown"

  const s =
    obj.settings && typeof obj.settings === "object"
      ? (obj.settings as Record<string, unknown>)
      : {}

  return {
    event,
    installId: obj.installId.toLowerCase(),
    appVersion: obj.appVersion,
    previousVersion: prev,
    osBuild: clampInt(obj.osBuild, 0, 999999, 0),
    arch,
    isElevated: Boolean(obj.isElevated),
    monitorCount: clampInt(obj.monitorCount, 1, 32, 1),
    primaryAspect,
    settings: {
      dragSnapEnabled:
        typeof s.dragSnapEnabled === "boolean"
          ? s.dragSnapEnabled
          : typeof s.shiftDragSnap === "boolean"
            ? s.shiftDragSnap
            : true,
      dragSnapModifiers: clampInt(s.dragSnapModifiers, 0, 0x000f, 0x0004),
      snapOnMaximize: typeof s.snapOnMaximize === "boolean" ? s.snapOnMaximize : true,
      captionSnapFlyout:
        typeof s.captionSnapFlyout === "boolean" ? s.captionSnapFlyout : true,
      animateWindowSnap:
        typeof s.animateWindowSnap === "boolean" ? s.animateWindowSnap : true,
      winArrowSnap: typeof s.winArrowSnap === "boolean" ? s.winArrowSnap : true,
      zoneGapPx: clampInt(s.zoneGapPx, 0, 96, 0),
      startWithWindows: Boolean(s.startWithWindows),
      alwaysRunAsAdmin: Boolean(s.alwaysRunAsAdmin),
      ruleCount: clampInt(s.ruleCount, 0, 500, 0),
      customPresetCount: clampInt(s.customPresetCount, 0, 500, 0),
    },
  }
}

interface ClientWindowEntry {
  windowStartMs: number
  minuteCount: number
  hourStartMs: number
  distinctInstallIds: Set<string>
}

const MAX_TRACKED_CLIENTS = 4096
const MAX_REQUESTS_PER_MINUTE = 6
const MAX_DISTINCT_INSTALLS_PER_HOUR = 3
const clientBuckets = new Map<string, ClientWindowEntry>()
let isolateFallbackSeed: Uint8Array | null = null
let cachedHmacKeySource: string | null = null
let cachedHmacKeyPromise: Promise<CryptoKey> | null = null

function resolveRateLimitSecretMaterial(env: AppEnv): string {
  const configured = env.INGEST_TOKEN || env.STATS_BEARER_TOKEN
  if (configured) {
    return `latch-telemetry-ratelimit-v1:${configured}`
  }
  if (!isolateFallbackSeed) {
    isolateFallbackSeed = new Uint8Array(32)
    crypto.getRandomValues(isolateFallbackSeed)
  }
  return `latch-telemetry-ratelimit-v1:${[...isolateFallbackSeed]
    .map((b) => b.toString(16).padStart(2, "0"))
    .join("")}`
}

function getRateLimitHmacKey(env: AppEnv): Promise<CryptoKey> {
  const material = resolveRateLimitSecretMaterial(env)
  if (!cachedHmacKeyPromise || cachedHmacKeySource !== material) {
    cachedHmacKeySource = material
    cachedHmacKeyPromise = crypto.subtle.importKey(
      "raw",
      new TextEncoder().encode(material),
      { name: "HMAC", hash: "SHA-256" },
      false,
      ["sign"]
    )
  }
  return cachedHmacKeyPromise
}

async function deriveEphemeralClientHash(request: Request, env: AppEnv): Promise<string> {
  const ip = request.headers.get("cf-connecting-ip") ?? "local"
  const utcDay = new Date().toISOString().slice(0, 10)
  const key = await getRateLimitHmacKey(env)
  const mac = await crypto.subtle.sign(
    "HMAC",
    key,
    new TextEncoder().encode(`${utcDay}:${ip}`)
  )
  const bytes = new Uint8Array(mac, 0, 16)
  let hex = ""
  for (const b of bytes) {
    hex += b.toString(16).padStart(2, "0")
  }
  return hex
}

function checkInMemoryPreParseRateLimit(clientHash: string, nowMs: number): boolean {
  let entry = clientBuckets.get(clientHash)
  if (!entry) {
    if (clientBuckets.size >= MAX_TRACKED_CLIENTS) {
      const oldestKey = clientBuckets.keys().next().value
      if (oldestKey !== undefined) {
        clientBuckets.delete(oldestKey)
      }
    }
    entry = {
      windowStartMs: nowMs,
      minuteCount: 0,
      hourStartMs: nowMs,
      distinctInstallIds: new Set<string>(),
    }
  } else {
    // Refresh insertion order for LRU eviction
    clientBuckets.delete(clientHash)
  }

  if (nowMs - entry.windowStartMs >= 60_000) {
    entry.windowStartMs = nowMs
    entry.minuteCount = 0
  }

  if (nowMs - entry.hourStartMs >= 3_600_000) {
    entry.hourStartMs = nowMs
    entry.distinctInstallIds.clear()
  }

  entry.minuteCount += 1
  clientBuckets.set(clientHash, entry)
  return entry.minuteCount <= MAX_REQUESTS_PER_MINUTE
}

function checkDistinctInstallBudget(clientHash: string, installId: string): boolean {
  const entry = clientBuckets.get(clientHash)
  if (!entry) {
    return true
  }
  if (entry.distinctInstallIds.has(installId)) {
    return true
  }
  if (entry.distinctInstallIds.size >= MAX_DISTINCT_INSTALLS_PER_HOUR) {
    return false
  }
  entry.distinctInstallIds.add(installId)
  return true
}

function hasExpectedLatchHeaders(request: Request): { ok: true } | { ok: false; status: number; error: string } {
  const contentType = request.headers.get("content-type") ?? ""
  if (!contentType.toLowerCase().startsWith("application/json")) {
    return { ok: false, status: 415, error: "unsupported_media_type" }
  }
  const clientMarker = request.headers.get("x-latch-client")
  const userAgent = request.headers.get("user-agent") ?? ""
  if (clientMarker !== "1" || !userAgent.startsWith("Latch/")) {
    return { ok: false, status: 400, error: "invalid_client_headers" }
  }
  return { ok: true }
}

async function handleIngest(request: Request, env: AppEnv): Promise<Response> {
  const headerCheck = hasExpectedLatchHeaders(request)
  if (!headerCheck.ok) {
    return jsonResponse({ error: headerCheck.error }, headerCheck.status)
  }

  if (!env.INGEST_TOKEN) {
    return jsonResponse({ error: "ingest_token_not_configured" }, 503)
  }

  const presented = request.headers.get("x-latch-ingest-token") ?? ""
  if (!(await verifySecretConstantTime(presented, env.INGEST_TOKEN))) {
    return jsonResponse({ error: "unauthorized" }, 401)
  }

  const clientHash = await deriveEphemeralClientHash(request, env)
  if (env.INGEST_LIMITER) {
    const edgeDecision = await env.INGEST_LIMITER.limit({ key: clientHash })
    if (!edgeDecision.success) {
      return jsonResponse({ error: "rate_limited" }, 429)
    }
  }

  if (!checkInMemoryPreParseRateLimit(clientHash, Date.now())) {
    return jsonResponse({ error: "rate_limited" }, 429)
  }

  const bodyResult = await readBoundedText(request, MAX_BODY_BYTES)
  if (!bodyResult.ok) {
    return jsonResponse({ error: bodyResult.error }, bodyResult.status)
  }

  let parsedJson: unknown
  try {
    parsedJson = JSON.parse(bodyResult.text)
  } catch {
    return jsonResponse({ error: "invalid_json" }, 400)
  }

  const payload = parsePayload(parsedJson)
  if (!payload) {
    logJson("warn", "telemetry_rejected_schema")
    return jsonResponse({ error: "invalid_payload" }, 400)
  }

  if (!checkDistinctInstallBudget(clientHash, payload.installId)) {
    logJson("warn", "telemetry_distinct_install_budget_exceeded")
    return jsonResponse({ error: "rate_limited" }, 429)
  }

  const now = new Date().toISOString()
  const s = payload.settings

  const statements: D1PreparedStatement[] = [
    env.DB.prepare(
      `INSERT INTO installs (
        install_id, first_seen_at, last_seen_at, app_version, os_build, arch,
        is_elevated, monitor_count, primary_aspect,
        shift_drag_snap, snap_on_maximize, caption_snap_flyout, animate_window_snap,
        win_arrow_snap, zone_gap_px, start_with_windows, always_run_as_admin,
        rule_count, custom_preset_count
      ) VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?)
      ON CONFLICT(install_id) DO UPDATE SET
        last_seen_at = excluded.last_seen_at,
        app_version = excluded.app_version,
        os_build = excluded.os_build,
        arch = excluded.arch,
        is_elevated = excluded.is_elevated,
        monitor_count = excluded.monitor_count,
        primary_aspect = excluded.primary_aspect,
        shift_drag_snap = excluded.shift_drag_snap,
        snap_on_maximize = excluded.snap_on_maximize,
        caption_snap_flyout = excluded.caption_snap_flyout,
        animate_window_snap = excluded.animate_window_snap,
        win_arrow_snap = excluded.win_arrow_snap,
        zone_gap_px = excluded.zone_gap_px,
        start_with_windows = excluded.start_with_windows,
        always_run_as_admin = excluded.always_run_as_admin,
        rule_count = excluded.rule_count,
        custom_preset_count = excluded.custom_preset_count`
    ).bind(
      payload.installId,
      now,
      now,
      payload.appVersion,
      payload.osBuild,
      payload.arch,
      toBoolInt(payload.isElevated),
      payload.monitorCount,
      payload.primaryAspect,
      toBoolInt(s.dragSnapEnabled, true),
      toBoolInt(s.snapOnMaximize, true),
      toBoolInt(s.captionSnapFlyout, true),
      toBoolInt(s.animateWindowSnap, true),
      toBoolInt(s.winArrowSnap, true),
      s.zoneGapPx,
      toBoolInt(s.startWithWindows),
      toBoolInt(s.alwaysRunAsAdmin),
      s.ruleCount,
      s.customPresetCount
    ),
  ]

  // Record discrete install & update lifecycle transitions idempotently (unique indexes prevent replay inflation)
  if (payload.event === "install" || payload.event === "update") {
    statements.push(
      env.DB.prepare(
        `INSERT OR IGNORE INTO events (created_at, event_type, install_id, app_version, previous_version)
         VALUES (?, ?, ?, ?, ?)`
      ).bind(
        now,
        payload.event,
        payload.installId,
        payload.appVersion,
        payload.previousVersion ?? null
      )
    )
  }

  await env.DB.batch(statements)

  logJson("info", "telemetry_recorded", {
    event: payload.event,
    appVersion: payload.appVersion,
    primaryAspect: payload.primaryAspect,
  })

  return jsonResponse({ ok: true }, 202)
}

async function handleForget(request: Request, env: AppEnv): Promise<Response> {
  const headerCheck = hasExpectedLatchHeaders(request)
  if (!headerCheck.ok) {
    return jsonResponse({ error: headerCheck.error }, headerCheck.status)
  }

  if (!env.INGEST_TOKEN) {
    return jsonResponse({ error: "ingest_token_not_configured" }, 503)
  }

  const presented = request.headers.get("x-latch-ingest-token") ?? ""
  if (!(await verifySecretConstantTime(presented, env.INGEST_TOKEN))) {
    return jsonResponse({ error: "unauthorized" }, 401)
  }

  const clientHash = await deriveEphemeralClientHash(request, env)
  if (env.INGEST_LIMITER) {
    const edgeDecision = await env.INGEST_LIMITER.limit({ key: clientHash })
    if (!edgeDecision.success) {
      return jsonResponse({ error: "rate_limited" }, 429)
    }
  }

  if (!checkInMemoryPreParseRateLimit(clientHash, Date.now())) {
    return jsonResponse({ error: "rate_limited" }, 429)
  }

  const bodyResult = await readBoundedText(request, MAX_BODY_BYTES)
  if (!bodyResult.ok) {
    return jsonResponse({ error: bodyResult.error }, bodyResult.status)
  }

  let parsedJson: unknown
  try {
    parsedJson = JSON.parse(bodyResult.text)
  } catch {
    return jsonResponse({ error: "invalid_json" }, 400)
  }

  const installId =
    parsedJson && typeof parsedJson === "object" && "installId" in parsedJson
      ? (parsedJson as { installId?: unknown }).installId
      : null
  if (typeof installId !== "string" || !UUID_RE.test(installId)) {
    return jsonResponse({ error: "invalid_payload" }, 400)
  }

  const normalizedId = installId.toLowerCase()
  await env.DB.batch([
    env.DB.prepare(`DELETE FROM events WHERE install_id = ?`).bind(normalizedId),
    env.DB.prepare(`DELETE FROM installs WHERE install_id = ?`).bind(normalizedId),
  ])

  logJson("info", "telemetry_forgotten")
  return jsonResponse({ ok: true }, 202)
}

async function handleStats(request: Request, env: AppEnv): Promise<Response> {
  if (env.STATS_LIMITER) {
    const clientHash = await deriveEphemeralClientHash(request, env)
    const edgeDecision = await env.STATS_LIMITER.limit({ key: `stats:${clientHash}` })
    if (!edgeDecision.success) {
      return jsonResponse({ error: "rate_limited" }, 429)
    }
  }

  if (!env.STATS_BEARER_TOKEN) {
    return jsonResponse({ error: "stats_token_not_configured" }, 503)
  }

  const auth = request.headers.get("authorization") ?? ""
  if (!(await verifyBearerTokenConstantTime(auth, env.STATS_BEARER_TOKEN))) {
    return jsonResponse({ error: "unauthorized" }, 401)
  }

  const thirtyDaysAgo = new Date(Date.now() - 30 * 24 * 60 * 60 * 1000).toISOString()

  const [totalsRow, byVersion, eventCounts, aspectCounts] = await env.DB.batch([
    env.DB.prepare(
      `SELECT
        COUNT(*) AS total_installs,
        SUM(CASE WHEN last_seen_at >= ? THEN 1 ELSE 0 END) AS active_30d,
        ROUND(AVG(shift_drag_snap) * 100, 1) AS pct_shift_drag,
        ROUND(AVG(snap_on_maximize) * 100, 1) AS pct_snap_maximize,
        ROUND(AVG(caption_snap_flyout) * 100, 1) AS pct_caption_flyout,
        ROUND(AVG(animate_window_snap) * 100, 1) AS pct_animate_snap,
        ROUND(AVG(win_arrow_snap) * 100, 1) AS pct_win_arrow,
        ROUND(AVG(start_with_windows) * 100, 1) AS pct_start_with_windows,
        ROUND(AVG(always_run_as_admin) * 100, 1) AS pct_always_admin,
        ROUND(AVG(is_elevated) * 100, 1) AS pct_currently_elevated,
        ROUND(AVG(rule_count), 2) AS avg_rules
      FROM installs`
    ).bind(thirtyDaysAgo),
    env.DB.prepare(
      `SELECT app_version, COUNT(*) AS installs
       FROM installs
       GROUP BY app_version
       ORDER BY installs DESC`
    ),
    env.DB.prepare(
      `SELECT event_type, COUNT(*) AS total
       FROM events
       GROUP BY event_type`
    ),
    env.DB.prepare(
      `SELECT primary_aspect, COUNT(*) AS installs
       FROM installs
       GROUP BY primary_aspect
       ORDER BY installs DESC`
    ),
  ])

  return jsonResponse({
    summary: totalsRow.results[0] ?? {},
    versions: byVersion.results,
    lifecycleEvents: eventCounts.results,
    displayAspects: aspectCounts.results,
  })
}

export default {
  async fetch(request: Request, env: AppEnv): Promise<Response> {
    const url = new URL(request.url)

    try {
      switch (`${request.method} ${url.pathname}`) {
        case "GET /health":
          return jsonResponse({ ok: true })
        case "POST /v1/event":
          return await handleIngest(request, env)
        case "POST /v1/forget":
          return await handleForget(request, env)
        case "GET /v1/stats":
          return await handleStats(request, env)
        default:
          return jsonResponse({ error: "not_found" }, 404)
      }
    } catch (err) {
      logJson("error", "unhandled_worker_error", {
        path: url.pathname,
        error: err instanceof Error ? err.message : String(err),
      })
      return jsonResponse({ error: "internal_error" }, 500)
    }
  },
} satisfies ExportedHandler<AppEnv>
