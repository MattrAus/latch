export type SnapMode = "soft" | "forceBorderless" | "none"

export type WindowResizeEdge =
  | "left"
  | "right"
  | "top"
  | "bottom"
  | "topLeft"
  | "topRight"
  | "bottomLeft"
  | "bottomRight"

export interface ZoneDto {
  index: number
  x: number
  y: number
  width: number
  height: number
  aspect: string
}

export interface MonitorDto {
  key: string
  label: string
  deviceName: string
  isPrimary: boolean
  /** Desktop origin (full bounds), used for Windows-style multi-mon layout. */
  x?: number
  y?: number
  /** Work-area size — zone coordinates are relative to this. */
  width: number
  height: number
  /** Full monitor bounds size for spatial arrangement (falls back to width/height). */
  boundsWidth?: number
  boundsHeight?: number
  activeLayoutName: string
  defaultLayoutName?: string | null
  zones: ZoneDto[]
}

export interface PresetBoxDto {
  x: number
  y: number
  width: number
  height: number
}

export interface PresetItemDto {
  name: string
  isCustom: boolean
  zoneCount: number
  boxes: PresetBoxDto[]
  monitorZones?: Record<string, ZoneDto[]>
}

export interface OpenWindowDto {
  hwnd: string
  title: string
  exeName: string
  exePath?: string | null
  appName?: string
  iconDataUrl?: string | null
  monitorKey: string | null
  isPinned: boolean
  isRecentTarget: boolean
  snappedZoneIndex?: number | null
  hasPreLatch?: boolean
  isLatched?: boolean
}

export interface KnownAppDto {
  exeName: string
  appName: string
  exePath?: string | null
  iconDataUrl?: string | null
  isRunning: boolean
  source?: string
}

export interface PickedExeDto {
  exeName: string
  exePath: string
  appName: string
  iconDataUrl: string | null
}

export type AppRuleTrigger = "shown" | "focus" | "restore"

export interface AppRuleItemDto {
  /** When false, rule is kept but never fires. Defaults true. */
  enabled?: boolean
  exeName: string
  exePath?: string | null
  appName?: string
  iconDataUrl?: string | null
  presetName: string
  monitorKey: string | null
  targetZoneIndex: number | null
  forceSeconds: number | null
  snapMode: SnapMode
  flash: boolean
  restoreOnClose: boolean
  trigger?: AppRuleTrigger
  delayMs?: number
  stealFocus?: boolean
  excludeExeNames?: string[]
}

export interface WorkspacePlacementDto {
  exeName: string
  monitorKey: string | null
  zoneIndex: number
  presetName?: string | null
}

export interface WorkspaceProfileDto {
  name: string
  placements: WorkspacePlacementDto[]
}

export interface UpdatesDto {
  checkOnStartup: boolean
  receiveBetaUpdates: boolean
  checkInProgress: boolean
  downloadInProgress: boolean
  downloadProgress: number | null
  pendingVersion: string | null
  pendingIsDowngrade: boolean
  readyToRestartVersion: string | null
  pendingSizeBytes: number | null
  releaseNotes: string | null
  lastCheckMessage: string
}

export interface PublisherDto {
  name: string
  copyright: string
}

export interface TelemetryDto {
  enabled: boolean
  previewJson: string
}

export interface GeneralDto {
  firstRunCompleted?: boolean
  startWithWindows?: boolean
  alwaysRunAsAdmin?: boolean
  /** When false, dragging never engages zone snap. */
  dragSnapEnabled: boolean
  /** Ctrl/Alt/Shift/Win bits; 0 = snap on plain drag. */
  dragSnapModifiers: number
  /** @deprecated Migrated to dragSnapEnabled + dragSnapModifiers. */
  dragSnapMode?: "disabled" | "drag" | "shiftDrag"
  /** @deprecated Migrated to dragSnapEnabled + dragSnapModifiers. */
  shiftDragSnap?: boolean
  snapOnMaximize: boolean
  captionSnapFlyout: boolean
  animateWindowSnap?: boolean
  winArrowSnap?: boolean
  preferEmptyZones?: boolean
  packOnVacate?: boolean
  softSpatialMemory?: boolean
  zoneGapPx: number
}

/** Matches HotkeyCatalog Mod* bit flags. */
export const DRAG_SNAP_MOD_ALT = 0x0001
export const DRAG_SNAP_MOD_CONTROL = 0x0002
export const DRAG_SNAP_MOD_SHIFT = 0x0004
export const DRAG_SNAP_MOD_WIN = 0x0008
const DRAG_SNAP_MOD_MASK =
  DRAG_SNAP_MOD_ALT |
  DRAG_SNAP_MOD_CONTROL |
  DRAG_SNAP_MOD_SHIFT |
  DRAG_SNAP_MOD_WIN

export function dragSnapModifierLabels(modifiers: number): string[] {
  const base = modifiers & DRAG_SNAP_MOD_MASK
  const parts: string[] = []
  if ((base & DRAG_SNAP_MOD_CONTROL) !== 0) parts.push("Ctrl")
  if ((base & DRAG_SNAP_MOD_SHIFT) !== 0) parts.push("Shift")
  if ((base & DRAG_SNAP_MOD_ALT) !== 0) parts.push("Alt")
  if ((base & DRAG_SNAP_MOD_WIN) !== 0) parts.push("Win")
  return parts
}

/** Keycaps for the Bind + Drag chord (or ["Disabled"]). */
export function dragSnapKeycaps(
  enabled: boolean,
  modifiers: number
): string[] {
  if (!enabled) return ["Disabled"]
  return [...dragSnapModifierLabels(modifiers), "Drag"]
}

/** Normalize host/legacy general payloads into enabled + modifier bits. */
export function normalizeGeneralDto(
  raw: Partial<GeneralDto> & {
    dragSnapMode?: string
    shiftDragSnap?: boolean
  }
): GeneralDto {
  const base: GeneralDto = {
    firstRunCompleted: raw.firstRunCompleted,
    startWithWindows: raw.startWithWindows ?? true,
    alwaysRunAsAdmin: raw.alwaysRunAsAdmin ?? true,
    dragSnapEnabled: true,
    dragSnapModifiers: DRAG_SNAP_MOD_SHIFT,
    snapOnMaximize: raw.snapOnMaximize ?? true,
    captionSnapFlyout: raw.captionSnapFlyout ?? true,
    animateWindowSnap: raw.animateWindowSnap ?? true,
    winArrowSnap: raw.winArrowSnap ?? true,
    preferEmptyZones: raw.preferEmptyZones ?? true,
    packOnVacate: raw.packOnVacate ?? false,
    softSpatialMemory: raw.softSpatialMemory ?? true,
    zoneGapPx: raw.zoneGapPx ?? 0,
  }

  if (typeof raw.dragSnapEnabled === "boolean") {
    base.dragSnapEnabled = raw.dragSnapEnabled
    base.dragSnapModifiers =
      typeof raw.dragSnapModifiers === "number"
        ? raw.dragSnapModifiers & DRAG_SNAP_MOD_MASK
        : DRAG_SNAP_MOD_SHIFT
    return base
  }

  const mode =
    typeof raw.dragSnapMode === "string"
      ? raw.dragSnapMode.trim().toLowerCase()
      : null
  if (mode === "disabled" || mode === "off" || mode === "none" || mode === "false") {
    base.dragSnapEnabled = false
    base.dragSnapModifiers = DRAG_SNAP_MOD_SHIFT
    return base
  }
  if (mode === "drag" || mode === "always" || mode === "on") {
    base.dragSnapEnabled = true
    base.dragSnapModifiers = 0
    return base
  }
  if (
    mode === "shiftdrag" ||
    mode === "shift" ||
    mode === "shift-drag" ||
    mode === "true"
  ) {
    base.dragSnapEnabled = true
    base.dragSnapModifiers = DRAG_SNAP_MOD_SHIFT
    return base
  }

  if (typeof raw.shiftDragSnap === "boolean") {
    base.dragSnapEnabled = raw.shiftDragSnap
    base.dragSnapModifiers = DRAG_SNAP_MOD_SHIFT
    return base
  }

  if (typeof raw.dragSnapModifiers === "number") {
    base.dragSnapEnabled = true
    base.dragSnapModifiers = raw.dragSnapModifiers & DRAG_SNAP_MOD_MASK
  }

  return base
}

export interface ShortcutBindingDto {
  id: string
  label: string
  group: "snap" | "layouts" | "force"
  keys: string[]
  display: string
  unavailable: boolean
  isCustom?: boolean
  isDisabled?: boolean
}

export interface SystemThemeDto {
  isDark: boolean
  accentHex: string
}

export interface AppState {
  monitors: MonitorDto[]
  presets: PresetItemDto[]
  windows: OpenWindowDto[]
  knownApps: KnownAppDto[]
  rules: AppRuleItemDto[]
  workspaceProfiles?: WorkspaceProfileDto[]
  ruleExcludeExeNames?: string[]
  general: GeneralDto
  systemTheme: SystemThemeDto
  isMaximized?: boolean
  /** Host window activation; inactive title bar fades per Win11 title-bar guidance. */
  isWindowActive?: boolean
  /** False when Windows transparency effects are off — page uses solid background. */
  micaEnabled?: boolean
  pinnedHwnd: string | null
  isElevated: boolean
  hotkeyRegistrationIssueCount: number
  shortcutBindings: ShortcutBindingDto[]
  statusText: string
  appVersion: string
  configPath: string
  updates: UpdatesDto
  publisher: PublisherDto
  telemetry: TelemetryDto
}

export type HostEvent =
  | { type: "state"; data: AppState }
  | {
      type: "toast"
      level: "success" | "info" | "warning" | "error"
      message: string
    }
  | ({ type: "exePicked" } & PickedExeDto)
  | { type: "layoutExport"; json: string }
  | {
      type: "shortcutCapture"
      actionId: string | null
      heldModifiers: string[]
      hint?: string | null
    }
  | {
      type: "updateAvailable"
      version: string
    }
  | {
      type: "updateReadyToRestart"
      version: string
    }
  | {
      type: "monitorPreview"
      frames: Array<{ monitorKey: string; dataUrl: string }>
    }
  | {
      type: "monitorPreviewCleared"
    }

export type SupportLinkTarget =
  | "sponsor"
  | "bugReport"
  | "featureRequest"
  | "supportGuide"
  | "license"
  | "privacy"
  | "releasePage"
  | "repoUrl"

export type UiCommand =
  | { type: "getState" }
  | {
      type: "snapWindowToZone"
      hwnd: string
      monitorKey: string
      zoneIndex: number
      forceBorderless: boolean
    }
  | { type: "unlatchWindow"; hwnd: string }
  | { type: "forceWindow"; hwnd: string; monitorKey: string; pinned: boolean }
  | { type: "stopForcing" }
  | { type: "applyPreset"; monitorKey: string; presetName: string }
  | {
      type: "setDefaultLayout"
      monitorKey: string
      presetName: string | null
    }
  | { type: "previewPreset"; monitorKey: string; presetName: string }
  | { type: "clearPresetPreview" }
  | {
      type: "createPreset"
      monitorKey: string
      name: string
      templatePresetName: string
      openEditor: boolean
    }
  | {
      type: "duplicatePreset"
      monitorKey: string
      presetName: string
      openEditor: boolean
    }
  | { type: "renamePreset"; oldName: string; newName: string }
  | { type: "editPreset"; monitorKey: string; presetName: string }
  | { type: "deletePreset"; presetName: string }
  | { type: "cyclePreset"; monitorKey: string }
  | { type: "autoColumns"; monitorKey: string }
  | { type: "flashMonitor"; monitorKey: string }
  | { type: "openZoneEditor"; monitorKey: string }
  | {
      type: "completeOnboarding"
      alwaysRunAsAdmin: boolean
      startWithWindows: boolean
      telemetryEnabled: boolean
    }
  | { type: "relaunchAsAdmin" }
  | {
      type: "updateGeneral"
      dragSnapEnabled: boolean
      dragSnapModifiers: number
      snapOnMaximize: boolean
      captionSnapFlyout: boolean
      animateWindowSnap?: boolean
      winArrowSnap?: boolean
      preferEmptyZones?: boolean
      packOnVacate?: boolean
      softSpatialMemory?: boolean
      startWithWindows?: boolean
      alwaysRunAsAdmin?: boolean
      telemetryEnabled?: boolean
      zoneGapPx: number
    }
  | { type: "clearSpatialMemory" }
  | { type: "openDonate" }
  | { type: "openSupportLink"; target: SupportLinkTarget; url?: string }
  | { type: "openConfigFolder" }
  | { type: "openLogsFolder" }
  | { type: "checkForUpdates" }
  | { type: "applyPendingUpdate" }
  | { type: "confirmRestartForUpdate" }
  | {
      type: "saveUpdateSettings"
      checkOnStartup: boolean
      receiveBetaUpdates: boolean
    }
  | {
      type: "saveRule"
      originalExeName?: string
      enabled?: boolean
      exeName: string
      exePath?: string | null
      presetName: string
      monitorKey: string | null
      targetZoneIndex: number | null
      forceSeconds: number | null
      snapMode: SnapMode
      flash: boolean
      restoreOnClose: boolean
      trigger?: AppRuleTrigger
      delayMs?: number
      stealFocus?: boolean
      excludeExeNames?: string[]
    }
  | { type: "exportLayouts" }
  | { type: "importLayouts"; json: string }
  | { type: "importFancyZones"; json: string }
  | { type: "removeRule"; exeName: string }
  | { type: "browseExecutable" }
  | { type: "refreshWindows" }
  | { type: "tileAllWindows" }
  | { type: "saveWorkspaceProfile"; name: string }
  | { type: "restoreWorkspaceProfile"; name: string }
  | { type: "deleteWorkspaceProfile"; name: string }
  | {
      type: "syncWindowTheme"
      mode: "system" | "light" | "dark"
      isDark: boolean
    }
  | { type: "windowMinimize" }
  | { type: "windowToggleMaximize" }
  | { type: "windowClose" }
  | { type: "windowStartDrag" }
  | { type: "windowStartResize"; edge: WindowResizeEdge }
  | { type: "beginShortcutCapture"; actionId: string }
  | { type: "cancelShortcutCapture" }
  | { type: "resetShortcut"; actionId: string }
  | { type: "setShortcut"; actionId: string; modifiers: number; virtualKey: number }
  | { type: "clearShortcut"; actionId: string }
  | { type: "setLiveMonitorPreview"; enabled: boolean }
  | {
      type: "reportPreviewStageBounds"
      left: number
      top: number
      width: number
      height: number
    }
  | {
      type: "reportPreviewBezels"
      bezels: Array<{
        monitorKey: string
        left: number
        top: number
        width: number
        height: number
      }>
    }

interface WebView2Bridge {
  postMessage: (message: string) => void
  addEventListener: (
    type: "message",
    listener: (event: { data: unknown }) => void
  ) => void
  removeEventListener: (
    type: "message",
    listener: (event: { data: unknown }) => void
  ) => void
}

declare global {
  interface Window {
    chrome?: {
      webview?: WebView2Bridge
    }
  }
}

/** Showcase-only SVG icons for browser-preview / README screenshots (never shipped to real WindowHost events). */
const SHOWCASE_ICON_DISCORD =
  "data:image/svg+xml," +
  encodeURIComponent(
    `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 32 32"><rect width="32" height="32" rx="7" fill="#5865F2"/><path fill="#fff" d="M22.4 9.7a15.6 15.6 0 0 0-3.7-1.1c-.2.3-.3.7-.5 1a14.5 14.5 0 0 0-4.4 0c-.1-.3-.3-.7-.5-1a15.4 15.4 0 0 0-3.7 1.1c-2.3 3.5-3 6.9-2.6 10.2a15.7 15.7 0 0 0 4.7 2.4c.4-.5.7-1.1 1-1.7-.6-.2-1.1-.5-1.6-.8.1-.1.3-.2.4-.3a11.1 11.1 0 0 0 9.5 0c.1.1.3.2.4.3-.5.3-1 .6-1.6.8.3.6.6 1.2 1 1.7a15.5 15.5 0 0 0 4.7-2.4c.4-3.9-.7-7.2-2.5-10.2ZM13.3 17.6c-.7 0-1.3-.7-1.3-1.5s.6-1.5 1.3-1.5 1.3.7 1.3 1.5-.6 1.5-1.3 1.5Zm5.4 0c-.7 0-1.3-.7-1.3-1.5s.6-1.5 1.3-1.5 1.3.7 1.3 1.5-.6 1.5-1.3 1.5Z"/></svg>`
  )
const SHOWCASE_ICON_CYBERPUNK =
  "data:image/svg+xml," +
  encodeURIComponent(
    `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 32 32"><rect width="32" height="32" rx="7" fill="#1A1A1A"/><path fill="#FCEE0A" d="M6 22.5 10.2 8h3.4l2.1 7.4L17.9 8h3.4l4.2 14.5h-3.5l-2.4-8.5-2.4 8.5h-3.2l-2.4-8.5-2.4 8.5H6Z"/><path fill="#00F0FF" d="M8.2 24.2h15.6v1.6H8.2z"/></svg>`
  )
const SHOWCASE_ICON_FIREFOX =
  "data:image/svg+xml," +
  encodeURIComponent(
    `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 32 32"><rect width="32" height="32" rx="7" fill="#20123A"/><circle cx="16" cy="16" r="9.5" fill="#FF7139"/><path fill="#FFA537" d="M16 7.2c4.9 0 8.8 3.7 8.8 8.3 0 1.4-.4 2.8-1.1 3.9 1.3-1.6 1.8-3.7 1.3-5.8-.8-3.4-3.8-5.9-7.3-6.3-.5-.1-1.1-.1-1.7-.1Z"/><circle cx="16.2" cy="16.4" r="5.2" fill="#226DAA"/></svg>`
  )

export const FALLBACK_STATE: AppState = {
  monitors: [
    {
      key: "\\\\.\\DISPLAY1",
      label: "Odyssey G9 (Primary)",
      deviceName: "\\\\.\\DISPLAY1",
      isPrimary: true,
      width: 5120,
      height: 1440,
      activeLayoutName: "16:9 Center + Wings",
      zones: [
        { index: 0, x: 0, y: 0, width: 1280, height: 1400, aspect: "8:9" },
        { index: 1, x: 1280, y: 0, width: 2560, height: 1400, aspect: "16:9" },
        { index: 2, x: 3840, y: 0, width: 1280, height: 1400, aspect: "8:9" },
      ],
    },
  ],
  presets: [
    {
      name: "16:9 Center + Wings",
      isCustom: true,
      zoneCount: 3,
      boxes: [
        { x: 0, y: 0, width: 25, height: 100 },
        { x: 25, y: 0, width: 50, height: 100 },
        { x: 75, y: 0, width: 25, height: 100 },
      ],
    },
    {
      name: "Game + Discord (21:9 + Side)",
      isCustom: true,
      zoneCount: 2,
      boxes: [
        { x: 0, y: 0, width: 67.2, height: 100 },
        { x: 67.2, y: 0, width: 32.8, height: 100 },
      ],
    },
    {
      name: "Two-way horizontal",
      isCustom: false,
      zoneCount: 2,
      boxes: [
        { x: 0, y: 0, width: 50, height: 100 },
        { x: 50, y: 0, width: 50, height: 100 },
      ],
    },
    {
      name: "Ultra-wide three-way",
      isCustom: false,
      zoneCount: 3,
      boxes: [
        { x: 0, y: 0, width: 25, height: 100 },
        { x: 25, y: 0, width: 50, height: 100 },
        { x: 75, y: 0, width: 25, height: 100 },
      ],
    },
    {
      name: "Quarters",
      isCustom: false,
      zoneCount: 4,
      boxes: [
        { x: 0, y: 0, width: 50, height: 50 },
        { x: 0, y: 50, width: 50, height: 50 },
        { x: 50, y: 0, width: 50, height: 50 },
        { x: 50, y: 50, width: 50, height: 50 },
      ],
    },
  ],
  windows: [
    {
      hwnd: "1001",
      title: "Cyberpunk 2077",
      exeName: "Cyberpunk2077.exe",
      appName: "Cyberpunk 2077",
      iconDataUrl: SHOWCASE_ICON_CYBERPUNK,
      monitorKey: "\\\\.\\DISPLAY1",
      isPinned: true,
      isRecentTarget: true,
      snappedZoneIndex: 1,
      hasPreLatch: true,
      isLatched: true,
    },
    {
      hwnd: "1002",
      title: "Discord — #squad-comms",
      exeName: "Discord.exe",
      appName: "Discord",
      iconDataUrl: SHOWCASE_ICON_DISCORD,
      monitorKey: "\\\\.\\DISPLAY1",
      isPinned: false,
      isRecentTarget: false,
      snappedZoneIndex: 0,
      hasPreLatch: true,
      isLatched: true,
    },
    {
      hwnd: "1003",
      title: "Mozilla Firefox",
      exeName: "firefox.exe",
      appName: "Firefox",
      iconDataUrl: SHOWCASE_ICON_FIREFOX,
      monitorKey: "\\\\.\\DISPLAY1",
      isPinned: false,
      isRecentTarget: false,
      snappedZoneIndex: 2,
      hasPreLatch: true,
      isLatched: true,
    },
  ],
  knownApps: [
    {
      exeName: "Cyberpunk2077.exe",
      appName: "Cyberpunk 2077",
      iconDataUrl: SHOWCASE_ICON_CYBERPUNK,
      isRunning: true,
      source: "running",
    },
    {
      exeName: "Discord.exe",
      appName: "Discord",
      iconDataUrl: SHOWCASE_ICON_DISCORD,
      isRunning: true,
      source: "running",
    },
    {
      exeName: "firefox.exe",
      appName: "Firefox",
      iconDataUrl: SHOWCASE_ICON_FIREFOX,
      isRunning: true,
      source: "running",
    },
    {
      exeName: "obs64.exe",
      appName: "OBS Studio",
      isRunning: false,
      source: "installed",
    },
  ],
  rules: [
    {
      enabled: true,
      exeName: "Cyberpunk2077.exe",
      appName: "Cyberpunk 2077",
      iconDataUrl: SHOWCASE_ICON_CYBERPUNK,
      presetName: "16:9 Center + Wings",
      monitorKey: "\\\\.\\DISPLAY1",
      targetZoneIndex: 1,
      forceSeconds: 0,
      snapMode: "forceBorderless",
      flash: true,
      restoreOnClose: true,
      trigger: "shown",
      delayMs: 0,
      stealFocus: true,
    },
    {
      enabled: true,
      exeName: "Discord.exe",
      appName: "Discord",
      iconDataUrl: SHOWCASE_ICON_DISCORD,
      presetName: "16:9 Center + Wings",
      monitorKey: "\\\\.\\DISPLAY1",
      targetZoneIndex: 0,
      forceSeconds: null,
      snapMode: "soft",
      flash: false,
      restoreOnClose: false,
      trigger: "shown",
      delayMs: 0,
      stealFocus: true,
    },
  ],
  workspaceProfiles: [],
  ruleExcludeExeNames: [],
  general: {
    firstRunCompleted: true,
    startWithWindows: true,
    alwaysRunAsAdmin: true,
    dragSnapEnabled: true,
    dragSnapModifiers: 0x0004, // Shift
    snapOnMaximize: true,
    captionSnapFlyout: true,
    animateWindowSnap: true,
    winArrowSnap: true,
    preferEmptyZones: true,
    packOnVacate: false,
    softSpatialMemory: true,
    zoneGapPx: 0,
  },
  systemTheme: {
    isDark: true,
    accentHex: "#0078D4",
  },
  isMaximized: false,
  isWindowActive: true,
  micaEnabled: true,
  pinnedHwnd: "1001",
  isElevated: true,
  hotkeyRegistrationIssueCount: 0,
  shortcutBindings: [],
  statusText: "Drag windows with your bind chord to snap into a zone.",
  appVersion: __LATCH_VERSION__,
  configPath: "%AppData%\\Latch\\config.json",
  updates: {
    checkOnStartup: false,
    receiveBetaUpdates: false,
    checkInProgress: false,
    downloadInProgress: false,
    downloadProgress: null,
    pendingVersion: null,
    pendingIsDowngrade: false,
    readyToRestartVersion: null,
    pendingSizeBytes: null,
    releaseNotes: null,
    lastCheckMessage: "",
  },
  publisher: {
    name: "MattrAus",
    copyright: "Copyright © 2026 MattrAus",
  },
  telemetry: {
    enabled: false,
    previewJson: `{\n  "event": "install",\n  "appVersion": "${__LATCH_VERSION__}"\n}`,
  },
}

export function sendCommand(command: UiCommand): void {
  const wv = window.chrome?.webview
  if (!wv) {
    return
  }

  wv.postMessage(JSON.stringify(command))
}

const COMMON_ASPECTS: ReadonlyArray<{ label: string; ratio: number }> = [
  { label: "1:1", ratio: 1 },
  { label: "5:4", ratio: 5 / 4 },
  { label: "4:3", ratio: 4 / 3 },
  { label: "3:2", ratio: 3 / 2 },
  { label: "16:10", ratio: 16 / 10 },
  { label: "16:9", ratio: 16 / 9 },
  { label: "2:1", ratio: 2 },
  { label: "21:9", ratio: 21 / 9 },
  { label: "32:9", ratio: 32 / 9 },
  { label: "9:16", ratio: 9 / 16 },
  { label: "10:16", ratio: 10 / 16 },
  { label: "3:4", ratio: 3 / 4 },
  { label: "2:3", ratio: 2 / 3 },
  { label: "9:21", ratio: 9 / 21 },
]

function formatFallbackAspect(width: number, height: number): string {
  if (width <= 0 || height <= 0) return ""
  const actual = width / height
  let best = COMMON_ASPECTS[0]
  let bestDiff = Math.abs(actual - best.ratio)
  for (const candidate of COMMON_ASPECTS) {
    const diff = Math.abs(actual - candidate.ratio)
    if (diff < bestDiff) {
      best = candidate
      bestDiff = diff
    }
  }
  if (bestDiff <= 0.04) {
    return best.label
  }
  return `${actual.toFixed(2).replace(/\.?0+$/, "")}:1`
}

export function resolvePresetZonesForMonitor(
  preset: PresetItemDto,
  monitor: Pick<MonitorDto, "key" | "width" | "height">
): ZoneDto[] {
  const exact = preset.monitorZones?.[monitor.key]
  if (exact && exact.length > 0) {
    return exact
  }

  const safeW = Math.max(1, monitor.width)
  const safeH = Math.max(1, monitor.height)

  return preset.boxes.map((box, index) => {
    const x = Math.round((box.x / 100) * safeW)
    const y = Math.round((box.y / 100) * safeH)
    const right = Math.round(((box.x + box.width) / 100) * safeW)
    const bottom = Math.round(((box.y + box.height) / 100) * safeH)
    const width = Math.max(1, right - x)
    const height = Math.max(1, bottom - y)
    return {
      index,
      x,
      y,
      width,
      height,
      aspect: formatFallbackAspect(width, height),
    }
  })
}

export function subscribeHostEvents(
  onEvent: (event: HostEvent) => void
): () => void {
  const wv = window.chrome?.webview
  if (!wv) {
    return () => {}
  }

  const handler = (raw: { data: unknown }) => {
    try {
      const parsed =
        typeof raw.data === "string"
          ? (JSON.parse(raw.data) as HostEvent)
          : (raw.data as HostEvent)
      if (parsed && typeof parsed === "object" && "type" in parsed) {
        onEvent(parsed)
      }
    } catch {
      // Ignore malformed host payloads.
    }
  }

  wv.addEventListener("message", handler)
  return () => wv.removeEventListener("message", handler)
}
