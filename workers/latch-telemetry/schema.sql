-- Anonymous Latch desktop telemetry schema (zero PII, zero IP addresses)

CREATE TABLE IF NOT EXISTS installs (
  install_id TEXT PRIMARY KEY,
  first_seen_at TEXT NOT NULL,
  last_seen_at TEXT NOT NULL,
  app_version TEXT NOT NULL,
  os_build INTEGER NOT NULL DEFAULT 0,
  arch TEXT NOT NULL DEFAULT 'X64',
  is_elevated INTEGER NOT NULL DEFAULT 0,
  monitor_count INTEGER NOT NULL DEFAULT 1,
  primary_aspect TEXT NOT NULL DEFAULT 'unknown',
  shift_drag_snap INTEGER NOT NULL DEFAULT 1,
  snap_on_maximize INTEGER NOT NULL DEFAULT 1,
  caption_snap_flyout INTEGER NOT NULL DEFAULT 1,
  animate_window_snap INTEGER NOT NULL DEFAULT 1,
  win_arrow_snap INTEGER NOT NULL DEFAULT 1,
  zone_gap_px INTEGER NOT NULL DEFAULT 0,
  start_with_windows INTEGER NOT NULL DEFAULT 0,
  always_run_as_admin INTEGER NOT NULL DEFAULT 0,
  rule_count INTEGER NOT NULL DEFAULT 0,
  custom_preset_count INTEGER NOT NULL DEFAULT 0
);

CREATE INDEX IF NOT EXISTS idx_installs_last_seen ON installs(last_seen_at);
CREATE INDEX IF NOT EXISTS idx_installs_version ON installs(app_version);

CREATE TABLE IF NOT EXISTS events (
  id INTEGER PRIMARY KEY AUTOINCREMENT,
  created_at TEXT NOT NULL,
  event_type TEXT NOT NULL,
  install_id TEXT NOT NULL,
  app_version TEXT NOT NULL,
  previous_version TEXT
);

CREATE INDEX IF NOT EXISTS idx_events_type_created ON events(event_type, created_at);
CREATE UNIQUE INDEX IF NOT EXISTS idx_events_single_install ON events(install_id) WHERE event_type = 'install';
CREATE UNIQUE INDEX IF NOT EXISTS idx_events_unique_version_transition ON events(install_id, event_type, app_version);
