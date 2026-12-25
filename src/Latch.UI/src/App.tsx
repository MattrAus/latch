import {
  useCallback,
  useEffect,
  useMemo,
  useRef,
  useState,
  type MouseEvent,
  type PointerEvent,
} from "react"
import {
  CircleHelpIcon,
  KeyboardIcon,
  MonitorIcon,
  OctagonXIcon,
  SlidersHorizontalIcon,
  WandSparklesIcon,
} from "lucide-react"
import { toast } from "sonner"
import { AboutDialog } from "@/components/latch/about-dialog"
import { MonitorStudio } from "@/components/latch/monitor-studio"
import { PreferencesDialog } from "@/components/latch/preferences-dialog"
import { PresetGallery } from "@/components/latch/preset-gallery"
import { ReleaseNotesDialog } from "@/components/latch/release-notes-dialog"
import { RulesPanel } from "@/components/latch/rules-panel"
import { ShortcutsSettingsPanel } from "@/components/latch/shortcuts-settings-panel"
import {
  resolveUpdateBannerState,
  TitlebarUpdatePill,
  UpdateBanner,
} from "@/components/latch/update-banner"
import { UpdateRestartDialog } from "@/components/latch/update-restart-dialog"
import { WelcomeDialog } from "@/components/latch/welcome-dialog"
import { Button } from "@/components/ui/button"
import { Kbd, KbdGroup } from "@/components/ui/kbd"
import {
  SegmentedTabs,
  type SegmentedTabItem,
} from "@/components/ui/segmented-tabs"
import {
  Tooltip,
  TooltipContent,
  TooltipTrigger,
} from "@/components/ui/tooltip"
import {
  FALLBACK_STATE,
  normalizeGeneralDto,
  resolvePresetZonesForMonitor,
  sendCommand,
  subscribeHostEvents,
  type AppRuleItemDto,
  type AppState,
  type WindowResizeEdge,
} from "@/lib/bridge"
type AppTab = "workspace" | "rules" | "shortcuts"

function isTitlebarInteractiveTarget(target: EventTarget | null): boolean {
  if (!(target instanceof Element)) {
    return false
  }

  return Boolean(
    target.closest(
      '.app-region-no-drag, button, a, input, select, textarea, [role="button"], [role="tab"], [role="menuitem"]'
    )
  )
}

export function App() {
  const [state, setState] = useState<AppState>(FALLBACK_STATE)
  const [activeTab, setActiveTab] = useState<AppTab>(() => {
    const tab = new URLSearchParams(window.location.search).get("tab")
    if (tab === "workspace" || tab === "rules" || tab === "shortcuts") {
      return tab
    }
    return "workspace"
  })
  const [selectedMonitorKey, setSelectedMonitorKey] = useState<string | null>(
    null
  )
  const [highlightedZoneIndex, setHighlightedZoneIndex] = useState<
    number | null
  >(null)
  const [previewTarget, setPreviewTarget] = useState<{
    monitorKey: string
    presetName: string
  } | null>(null)
  const [draftRuleExe, setDraftRuleExe] = useState<string | null>(null)
  const [prefsOpen, setPrefsOpen] = useState(false)
  const [aboutOpen, setAboutOpen] = useState(false)
  const [releaseNotesOpen, setReleaseNotesOpen] = useState(false)
  const [bannerDismissedKey, setBannerDismissedKey] = useState<string | null>(
    null
  )
  const [restartDialogVersion, setRestartDialogVersion] = useState<
    string | null
  >(null)
  const [monitorPreviews, setMonitorPreviews] = useState<
    Record<string, string>
  >({})

  const headerDragOriginRef = useRef<{
    pointerId: number
    x: number
    y: number
  } | null>(null)

  const isMaximized = Boolean(state.isMaximized)
  const isWindowActive = state.isWindowActive !== false
  const micaEnabled = state.micaEnabled !== false

  useEffect(() => {
    document.documentElement.dataset.mica = micaEnabled ? "true" : "false"
  }, [micaEnabled])

  const clearPresetPreview = useCallback(() => {
    setPreviewTarget((prev) => {
      if (prev !== null) {
        sendCommand({ type: "clearPresetPreview" })
      }
      return null
    })
  }, [])

  useEffect(() => {
    const onKeyDown = (e: KeyboardEvent) => {
      if ((e.ctrlKey || e.metaKey) && !e.altKey && !e.shiftKey && e.key === ",") {
        e.preventDefault()
        clearPresetPreview()
        setPrefsOpen((prev) => !prev)
      }
    }
    window.addEventListener("keydown", onKeyDown)
    return () => window.removeEventListener("keydown", onKeyDown)
  }, [clearPresetPreview])

  const handleTitlebarPointerDown = useCallback(
    (e: PointerEvent<HTMLElement>) => {
      if (e.button !== 0 || isTitlebarInteractiveTarget(e.target)) {
        headerDragOriginRef.current = null
        return
      }

      headerDragOriginRef.current = {
        pointerId: e.pointerId,
        x: e.clientX,
        y: e.clientY,
      }
    },
    []
  )

  const handleTitlebarPointerMove = useCallback(
    (e: PointerEvent<HTMLElement>) => {
      const origin = headerDragOriginRef.current
      if (!origin || origin.pointerId !== e.pointerId) {
        return
      }

      if ((e.buttons & 1) === 0) {
        headerDragOriginRef.current = null
        return
      }

      if (Math.hypot(e.clientX - origin.x, e.clientY - origin.y) > 4) {
        headerDragOriginRef.current = null
        sendCommand({ type: "windowStartDrag" })
      }
    },
    []
  )

  const clearTitlebarDragOrigin = useCallback(() => {
    headerDragOriginRef.current = null
  }, [])

  const handleTitlebarDoubleClick = useCallback(
    (e: MouseEvent<HTMLElement>) => {
      if (isTitlebarInteractiveTarget(e.target)) {
        return
      }

      headerDragOriginRef.current = null
      sendCommand({ type: "windowToggleMaximize" })
    },
    []
  )

  const updateMode = resolveUpdateBannerState(state.updates)
  const updateTargetVersion =
    state.updates.readyToRestartVersion ?? state.updates.pendingVersion ?? ""
  const activeUpdateKey =
    updateMode === "none" ? null : `${updateMode}:${updateTargetVersion}`
  const showUpdateBanner =
    updateMode !== "none" && bannerDismissedKey !== activeUpdateKey
  // Keep bottom/corner resize grips above the update strip (~40px) when the banner is visible.
  const bottomResizeClearance = showUpdateBanner && !isMaximized ? "bottom-10" : "bottom-0"
  const rightEdgeBottom = showUpdateBanner && !isMaximized ? "bottom-10" : "bottom-2.5"

  const requestUpdateRestart = useCallback((version: string) => {
    setAboutOpen(false)
    setRestartDialogVersion(version)
  }, [])

  useEffect(() => {
    const unsubscribe = subscribeHostEvents((evt) => {
      switch (evt.type) {
        case "state":
          setState((prev) => ({
            ...FALLBACK_STATE,
            ...evt.data,
            windows: mergeWindowIcons(prev.windows, evt.data.windows),
            knownApps: mergeKnownAppIcons(prev.knownApps, evt.data.knownApps),
            rules: mergeRuleIcons(prev.rules, evt.data.rules),
            general: normalizeGeneralDto({
              ...FALLBACK_STATE.general,
              ...evt.data.general,
            }),
            updates: { ...FALLBACK_STATE.updates, ...evt.data.updates },
            telemetry: {
              ...FALLBACK_STATE.telemetry,
              ...(evt.data.telemetry ?? {}),
            },
          }))
          break
        case "toast":
          switch (evt.level) {
            case "success":
              toast.success(evt.message)
              break
            case "warning":
              toast.warning(evt.message)
              break
            case "error":
              toast.error(evt.message)
              break
            case "info":
              toast.info(evt.message)
              break
            default: {
              const _exhaustiveLevel: never = evt.level
              void _exhaustiveLevel
            }
          }
          break
        case "updateAvailable":
          setBannerDismissedKey(null)
          break
        case "updateReadyToRestart":
          setBannerDismissedKey(null)
          setAboutOpen(false)
          setReleaseNotesOpen(false)
          setRestartDialogVersion(evt.version)
          break
        case "monitorPreview":
          setMonitorPreviews((prev) => {
            let changed = false
            const next = { ...prev }
            for (const frame of evt.frames) {
              if (
                frame.monitorKey &&
                frame.dataUrl &&
                next[frame.monitorKey] !== frame.dataUrl
              ) {
                next[frame.monitorKey] = frame.dataUrl
                changed = true
              }
            }
            return changed ? next : prev
          })
          break
        case "monitorPreviewCleared":
          setMonitorPreviews((prev) =>
            Object.keys(prev).length === 0 ? prev : {}
          )
          break
        case "exePicked":
        case "layoutExport":
        case "shortcutCapture":
          break
        default: {
          const _exhaustive: never = evt
          void _exhaustive
        }
      }
    })

    sendCommand({ type: "getState" })
    return unsubscribe
  }, [])

  useEffect(() => {
    const enabled = activeTab === "workspace"
    sendCommand({ type: "setLiveMonitorPreview", enabled })
    return () => {
      sendCommand({ type: "setLiveMonitorPreview", enabled: false })
    }
  }, [activeTab])

  // Default automatically to the Primary Display unless user explicitly picks another
  const selectedMonitor = useMemo(() => {
    if (selectedMonitorKey) {
      const found = state.monitors.find((m) => m.key === selectedMonitorKey)
      if (found) return found
    }
    return (
      state.monitors.find((m) => m.isPrimary) ??
      state.monitors[0] ??
      FALLBACK_STATE.monitors[0]
    )
  }, [state.monitors, selectedMonitorKey])

  const activePreviewPreset = useMemo(() => {
    if (
      activeTab !== "workspace" ||
      !previewTarget ||
      previewTarget.monitorKey !== selectedMonitor.key ||
      previewTarget.presetName.trim().toLowerCase() ===
        selectedMonitor.activeLayoutName.trim().toLowerCase()
    ) {
      return null
    }

    return (
      state.presets.find(
        (p) =>
          p.name.trim().toLowerCase() ===
          previewTarget.presetName.trim().toLowerCase()
      ) ?? null
    )
  }, [activeTab, previewTarget, selectedMonitor, state.presets])

  const previewZones = useMemo(
    () =>
      activePreviewPreset
        ? resolvePresetZonesForMonitor(activePreviewPreset, selectedMonitor)
        : null,
    [activePreviewPreset, selectedMonitor]
  )

  const handleStartPresetPreview = useCallback(
    (presetName: string) => {
      setPreviewTarget({ monitorKey: selectedMonitor.key, presetName })
      sendCommand({
        type: "previewPreset",
        monitorKey: selectedMonitor.key,
        presetName,
      })
    },
    [selectedMonitor.key]
  )

  const handleTabChange = useCallback(
    (nextTab: AppTab) => {
      clearPresetPreview()
      setActiveTab(nextTab)
    },
    [clearPresetPreview]
  )

  const handleSelectMonitor = useCallback(
    (monitorKey: string) => {
      clearPresetPreview()
      setSelectedMonitorKey(monitorKey)
    },
    [clearPresetPreview]
  )

  const navItems = useMemo<readonly SegmentedTabItem<AppTab>[]>(
    () => [
      {
        value: "workspace",
        label: "Workspace",
        icon: <MonitorIcon />,
      },
      {
        value: "rules",
        label: "Rules",
        icon: <WandSparklesIcon />,
        count: state.rules.length,
      },
      {
        value: "shortcuts",
        label: "Shortcuts",
        icon: <KeyboardIcon />,
      },
    ],
    [state.rules.length]
  )

  const handleUpdateGeneral = useCallback(
    (
      patch: Partial<AppState["general"]> & { telemetryEnabled?: boolean }
    ) => {
      const { telemetryEnabled, ...generalPatch } = patch
      const next = { ...state.general, ...generalPatch }
      setState((prev) => ({
        ...prev,
        general: next,
        telemetry:
          telemetryEnabled !== undefined
            ? { ...prev.telemetry, enabled: telemetryEnabled }
            : prev.telemetry,
      }))
      sendCommand({
        type: "updateGeneral",
        dragSnapEnabled: next.dragSnapEnabled ?? true,
        dragSnapModifiers: next.dragSnapModifiers ?? 0x0004,
        snapOnMaximize: next.snapOnMaximize,
        captionSnapFlyout: next.captionSnapFlyout,
        animateWindowSnap: next.animateWindowSnap,
        winArrowSnap: next.winArrowSnap,
        preferEmptyZones: next.preferEmptyZones,
        packOnVacate: next.packOnVacate,
        softSpatialMemory: next.softSpatialMemory,
        startWithWindows: next.startWithWindows,
        alwaysRunAsAdmin: next.alwaysRunAsAdmin,
        telemetryEnabled:
          telemetryEnabled !== undefined
            ? telemetryEnabled
            : state.telemetry.enabled,
        zoneGapPx: next.zoneGapPx,
      })
    },
    [state.general, state.telemetry.enabled]
  )

  const handleClearSpatialMemory = useCallback(() => {
    sendCommand({ type: "clearSpatialMemory" })
  }, [])

  const handleSnapWindowToZone = useCallback(
    (hwnd: string, zoneIndex: number, forceBorderless = false) => {
      sendCommand({
        type: "snapWindowToZone",
        hwnd,
        monitorKey: selectedMonitor.key,
        zoneIndex,
        forceBorderless,
      })
    },
    [selectedMonitor.key]
  )

  const handleOpenRuleFromStage = useCallback((exeName: string) => {
    clearPresetPreview()
    setDraftRuleExe(exeName)
    setActiveTab("rules")
  }, [clearPresetPreview])

  const clearDraftRuleExe = useCallback(() => setDraftRuleExe(null), [])

  const handleSaveRule = useCallback(
    (rule: AppRuleItemDto, originalExeName?: string) => {
      sendCommand({
        type: "saveRule",
        originalExeName,
        enabled: rule.enabled !== false,
        exeName: rule.exeName,
        exePath: rule.exePath ?? null,
        presetName: rule.presetName,
        monitorKey: rule.monitorKey,
        targetZoneIndex: rule.targetZoneIndex,
        forceSeconds: rule.forceSeconds,
        snapMode: rule.snapMode,
        flash: rule.flash,
        restoreOnClose: rule.restoreOnClose,
        trigger: rule.trigger ?? "shown",
        delayMs: rule.delayMs ?? 0,
        stealFocus: rule.stealFocus ?? true,
        excludeExeNames: rule.excludeExeNames ?? [],
      })
    },
    []
  )

  const handleResizePointerDown = useCallback(
    (edge: WindowResizeEdge) => (e: PointerEvent<HTMLDivElement>) => {
      if (e.button !== 0) {
        return
      }

      e.preventDefault()
      e.stopPropagation()
      sendCommand({ type: "windowStartResize", edge })
    },
    []
  )

  const renderMainView = () => {
    switch (activeTab) {
      case "workspace":
        return (
          <div className="flex min-h-0 flex-1 flex-col overflow-y-auto">
            <MonitorStudio
              monitors={state.monitors}
              selectedMonitor={selectedMonitor}
              windows={state.windows}
              livePreviews={monitorPreviews}
              highlightedZoneIndex={highlightedZoneIndex}
              previewPresetName={activePreviewPreset?.name ?? null}
              previewZones={previewZones}
              onSelectMonitor={handleSelectMonitor}
              onSnapWindowToZone={handleSnapWindowToZone}
              onStopForcing={() => sendCommand({ type: "stopForcing" })}
              onCreateRuleForExe={handleOpenRuleFromStage}
              onHoverZone={setHighlightedZoneIndex}
              onFlash={() => {
                clearPresetPreview()
                sendCommand({
                  type: "flashMonitor",
                  monitorKey: selectedMonitor.key,
                })
              }}
              onEditZones={() => {
                clearPresetPreview()
                sendCommand({
                  type: "openZoneEditor",
                  monitorKey: selectedMonitor.key,
                })
              }}
            />

            <PresetGallery
              presets={state.presets}
              activePresetName={selectedMonitor.activeLayoutName}
              previewPresetName={activePreviewPreset?.name ?? null}
              activeZones={selectedMonitor.zones}
              monitorWidth={selectedMonitor.width}
              monitorHeight={selectedMonitor.height}
              className="min-h-0 flex-1 overflow-y-auto"
              onApplyPreset={(presetName) => {
                setPreviewTarget(null)
                sendCommand({ type: "clearPresetPreview" })
                sendCommand({
                  type: "applyPreset",
                  monitorKey: selectedMonitor.key,
                  presetName,
                })
              }}
              onPreviewPreset={handleStartPresetPreview}
              onClearPreviewPreset={() => {
                setPreviewTarget(null)
                sendCommand({ type: "clearPresetPreview" })
              }}
              onCreatePreset={(name, templatePresetName, openEditor) => {
                clearPresetPreview()
                sendCommand({
                  type: "createPreset",
                  monitorKey: selectedMonitor.key,
                  name,
                  templatePresetName,
                  openEditor,
                })
              }}
              onDuplicatePreset={(presetName, openEditor) => {
                clearPresetPreview()
                sendCommand({
                  type: "duplicatePreset",
                  monitorKey: selectedMonitor.key,
                  presetName,
                  openEditor,
                })
              }}
              onRenamePreset={(oldName, newName) =>
                sendCommand({ type: "renamePreset", oldName, newName })
              }
              onEditPresetZones={(presetName) => {
                clearPresetPreview()
                sendCommand({
                  type: "editPreset",
                  monitorKey: selectedMonitor.key,
                  presetName,
                })
              }}
              onEditActiveZones={() => {
                clearPresetPreview()
                sendCommand({
                  type: "openZoneEditor",
                  monitorKey: selectedMonitor.key,
                })
              }}
              onDeletePreset={(presetName) =>
                sendCommand({ type: "deletePreset", presetName })
              }
              rules={state.rules}
              knownApps={state.knownApps}
              windows={state.windows}
              monitorKey={selectedMonitor.key}
              defaultLayoutName={selectedMonitor.defaultLayoutName ?? null}
              onSetDefaultLayout={(presetName) =>
                sendCommand({
                  type: "setDefaultLayout",
                  monitorKey: selectedMonitor.key,
                  presetName,
                })
              }
              onSaveRule={handleSaveRule}
              onRemoveRule={(exeName) =>
                sendCommand({ type: "removeRule", exeName })
              }
              workspaceProfiles={state.workspaceProfiles}
            />
          </div>
        )
      case "rules":
        return (
          <div className="min-h-0 flex-1 overflow-y-auto px-4 py-4 sm:px-5">
            <RulesPanel
              rules={state.rules}
              presets={state.presets}
              monitors={state.monitors}
              windows={state.windows}
              knownApps={state.knownApps}
              draftExeName={draftRuleExe}
              onClearDraftExe={clearDraftRuleExe}
              onSaveRule={handleSaveRule}
              onRemoveRule={(exeName) =>
                sendCommand({ type: "removeRule", exeName })
              }
            />
          </div>
        )
      case "shortcuts":
        return (
          <div className="min-h-0 flex-1 overflow-y-auto px-4 py-4 sm:px-5">
            <ShortcutsSettingsPanel
              bindings={state.shortcutBindings}
              hotkeyRegistrationIssueCount={state.hotkeyRegistrationIssueCount}
              winArrowSnap={state.general.winArrowSnap}
              dragSnapEnabled={state.general.dragSnapEnabled}
              dragSnapModifiers={state.general.dragSnapModifiers}
              activeZoneCount={selectedMonitor.zones.length}
              onOpenPreferences={() => {
                clearPresetPreview()
                setPrefsOpen(true)
              }}
            />
          </div>
        )
      default: {
        const _exhaustive: never = activeTab
        return _exhaustive
      }
    }
  }

  const captionTone = isWindowActive
    ? "text-foreground/75"
    : "text-foreground/35"

  return (
    <div className="relative flex h-screen w-screen flex-col overflow-hidden bg-background text-foreground">
      {/* Unmaximized 8-edge Win32 native resize handles */}
      {!isMaximized ? (
        <>
          <div
            aria-hidden="true"
            onPointerDown={handleResizePointerDown("top")}
            className="app-region-no-drag fixed inset-x-2 top-0 z-50 h-1 cursor-ns-resize"
          />
          <div
            aria-hidden="true"
            onPointerDown={handleResizePointerDown("bottom")}
            className={`app-region-no-drag fixed inset-x-2.5 z-50 h-1 cursor-ns-resize ${bottomResizeClearance}`}
          />
          <div
            aria-hidden="true"
            onPointerDown={handleResizePointerDown("left")}
            className="app-region-no-drag fixed inset-y-2 left-0 z-50 w-1.5 cursor-ew-resize"
          />
          <div
            aria-hidden="true"
            onPointerDown={handleResizePointerDown("right")}
            className={`app-region-no-drag fixed top-10 right-0 z-50 w-1 cursor-ew-resize ${rightEdgeBottom}`}
          />
          <div
            aria-hidden="true"
            onPointerDown={handleResizePointerDown("topLeft")}
            className="app-region-no-drag fixed top-0 left-0 z-50 size-2.5 cursor-nwse-resize"
          />
          <div
            aria-hidden="true"
            onPointerDown={handleResizePointerDown("topRight")}
            className="app-region-no-drag fixed top-0 right-0 z-50 size-1.5 cursor-nesw-resize"
          />
          <div
            aria-hidden="true"
            onPointerDown={handleResizePointerDown("bottomLeft")}
            className={`app-region-no-drag fixed left-0 z-50 size-2.5 cursor-nesw-resize ${bottomResizeClearance}`}
          />
          <div
            aria-hidden="true"
            onPointerDown={handleResizePointerDown("bottomRight")}
            className={`app-region-no-drag fixed right-0 z-50 size-2.5 cursor-nwse-resize ${bottomResizeClearance}`}
          />
        </>
      ) : null}

      {/* Unified 40px Win11 title bar — brand left, segmented nav center, utility actions + caption buttons right */}
      <header
        onPointerDown={handleTitlebarPointerDown}
        onPointerMove={handleTitlebarPointerMove}
        onPointerUp={clearTitlebarDragOrigin}
        onPointerCancel={clearTitlebarDragOrigin}
        onDoubleClick={handleTitlebarDoubleClick}
        className="app-region-drag grid h-10 shrink-0 grid-cols-[1fr_auto_1fr] items-center border-b border-border/60 pr-0 pl-3.5"
      >
        <div
          className={`flex min-w-0 items-center gap-2 justify-self-start transition-opacity duration-150 ${
            isWindowActive ? "opacity-100" : "opacity-55"
          }`}
        >
          <div
            aria-hidden="true"
            className="grid size-4 shrink-0 grid-cols-[1.2fr_1fr] gap-[1.5px] rounded-[3px] border border-border bg-muted/70 p-[2px]"
          >
            <div className="rounded-[1px] bg-primary" />
            <div className="grid grid-rows-2 gap-[1.5px]">
              <div className="rounded-[1px] bg-foreground/70" />
              <div className="rounded-[1px] bg-foreground/35" />
            </div>
          </div>
          <span className="text-sm font-semibold leading-none tracking-tight">
            Latch
          </span>
        </div>

        <nav
          aria-label="Latch sections"
          className="app-region-no-drag flex items-center justify-self-center"
        >
          <SegmentedTabs
            items={navItems}
            value={activeTab}
            onValueChange={handleTabChange}
            layoutGroupId="latch-main-nav"
            aria-label="Latch sections"
          />
        </nav>

        <div
          className={`flex h-full items-center justify-self-end transition-opacity duration-150 ${
            isWindowActive ? "opacity-100" : "opacity-55"
          }`}
        >
          <div className="app-region-no-drag flex shrink-0 items-center gap-1 pr-1.5">
            {state.pinnedHwnd ? (
              <Tooltip>
                <TooltipTrigger
                  render={
                    <Button
                      variant="destructive"
                      size="xs"
                      className="mr-0.5 h-6 px-2"
                      onClick={() => sendCommand({ type: "stopForcing" })}
                    />
                  }
                >
                  <OctagonXIcon data-icon="inline-start" />
                  <span className="hidden min-[860px]:inline">
                    Stop Forcing
                  </span>
                  <span className="min-[860px]:hidden">Stop</span>
                </TooltipTrigger>
                <TooltipContent side="bottom">
                  Stop forcing borderless window (Alt+Win+U)
                </TooltipContent>
              </Tooltip>
            ) : null}

            {updateMode !== "none" && !showUpdateBanner ? (
              <TitlebarUpdatePill
                updates={state.updates}
                className="mr-0.5"
                onClick={() => {
                  if (
                    updateMode === "ready" &&
                    state.updates.readyToRestartVersion
                  ) {
                    requestUpdateRestart(state.updates.readyToRestartVersion)
                  } else {
                    setBannerDismissedKey(null)
                  }
                }}
              />
            ) : null}

            <Tooltip>
              <TooltipTrigger
                render={
                  <Button
                    variant="ghost"
                    size="icon-sm"
                    aria-label="Preferences"
                    onClick={() => {
                      clearPresetPreview()
                      setPrefsOpen(true)
                    }}
                    className="size-7 text-muted-foreground hover:text-foreground"
                  />
                }
              >
                <SlidersHorizontalIcon className="size-3.5" />
              </TooltipTrigger>
              <TooltipContent side="bottom">
                <div className="flex items-center gap-2">
                  <span>Preferences</span>
                  <KbdGroup>
                    <Kbd>Ctrl</Kbd>
                    <Kbd>,</Kbd>
                  </KbdGroup>
                </div>
              </TooltipContent>
            </Tooltip>

            <Tooltip>
              <TooltipTrigger
                render={
                  <Button
                    variant="ghost"
                    size="icon-sm"
                    aria-label="About Latch"
                    onClick={() => {
                      clearPresetPreview()
                      setAboutOpen(true)
                    }}
                    className="relative size-7 text-muted-foreground hover:text-foreground"
                  />
                }
              >
                <CircleHelpIcon className="size-3.5" />
                {updateMode !== "none" ? (
                  <span
                    aria-hidden="true"
                    className="pointer-events-none absolute top-1 right-1 size-1.5 rounded-full bg-primary ring-2 ring-background"
                  />
                ) : null}
              </TooltipTrigger>
              <TooltipContent side="bottom">About Latch</TooltipContent>
            </Tooltip>
          </div>

          <div
            aria-hidden="true"
            className="mr-0.5 h-3.5 w-px shrink-0 bg-border/70"
          />

          <div
            role="group"
            aria-label="Window controls"
            className="app-region-no-drag flex h-full items-stretch"
          >
            <button
              type="button"
              aria-label="Minimize"
              title="Minimize"
              onClick={() => sendCommand({ type: "windowMinimize" })}
              className={`inline-flex h-full w-[46px] items-center justify-center transition-colors duration-100 hover:bg-foreground/[0.06] hover:text-foreground active:bg-foreground/[0.1] focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-ring ${captionTone}`}
            >
              <span aria-hidden="true" className="font-caption text-[10px] leading-none">
                {"\uE921"}
              </span>
            </button>

            <button
              type="button"
              aria-label={isMaximized ? "Restore" : "Maximize"}
              title={isMaximized ? "Restore Down" : "Maximize"}
              onClick={() => sendCommand({ type: "windowToggleMaximize" })}
              className={`inline-flex h-full w-[46px] items-center justify-center transition-colors duration-100 hover:bg-foreground/[0.06] hover:text-foreground active:bg-foreground/[0.1] focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-ring ${captionTone}`}
            >
              <span aria-hidden="true" className="font-caption text-[10px] leading-none">
                {isMaximized ? "\uE923" : "\uE922"}
              </span>
            </button>

            <button
              type="button"
              aria-label="Close"
              title="Close"
              onClick={() => sendCommand({ type: "windowClose" })}
              className={`inline-flex h-full w-[46px] items-center justify-center transition-colors duration-100 hover:bg-[#c42b1c] hover:text-white active:bg-[#b22222] active:text-white focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-ring ${captionTone}`}
            >
              <span aria-hidden="true" className="font-caption text-[10px] leading-none">
                {"\uE8BB"}
              </span>
            </button>
          </div>
        </div>
      </header>

      <main className="layer-fill flex min-h-0 flex-1 flex-col overflow-hidden">
        {renderMainView()}
      </main>

      {showUpdateBanner ? (
        <UpdateBanner
          updates={state.updates}
          isMaximized={isMaximized}
          onInstallUpdate={() => sendCommand({ type: "applyPendingUpdate" })}
          onRequestRestart={requestUpdateRestart}
          onOpenDetails={() => {
            clearPresetPreview()
            setReleaseNotesOpen(true)
          }}
          onDismiss={() => {
            if (activeUpdateKey) {
              setBannerDismissedKey(activeUpdateKey)
            }
          }}
        />
      ) : null}

      <WelcomeDialog
        open={state.general.firstRunCompleted === false}
        appVersion={state.appVersion}
        isElevated={state.isElevated}
        telemetryPreviewJson={state.telemetry.previewJson}
        onComplete={({
          alwaysRunAsAdmin,
          startWithWindows,
          telemetryEnabled,
        }) => {
          setState((prev) => ({
            ...prev,
            general: {
              ...prev.general,
              firstRunCompleted: true,
              alwaysRunAsAdmin,
              startWithWindows,
            },
            telemetry: {
              ...prev.telemetry,
              enabled: telemetryEnabled,
            },
          }))
          sendCommand({
            type: "completeOnboarding",
            alwaysRunAsAdmin,
            startWithWindows,
            telemetryEnabled,
          })
        }}
      />

      <PreferencesDialog
        open={prefsOpen}
        onOpenChange={setPrefsOpen}
        general={state.general}
        telemetry={state.telemetry}
        configPath={state.configPath}
        isElevated={state.isElevated}
        onUpdateGeneral={handleUpdateGeneral}
        onClearSpatialMemory={handleClearSpatialMemory}
        onOpenConfigFolder={() => sendCommand({ type: "openConfigFolder" })}
        onOpenLogsFolder={() => sendCommand({ type: "openLogsFolder" })}
      />

      <AboutDialog
        open={aboutOpen}
        onOpenChange={setAboutOpen}
        appVersion={state.appVersion}
        isElevated={state.isElevated}
        updates={state.updates}
        publisher={state.publisher}
        onOpenSupportLink={(target, url) =>
          sendCommand({ type: "openSupportLink", target, url })
        }
        onOpenReleaseNotes={() => {
          setAboutOpen(false)
          setReleaseNotesOpen(true)
        }}
        onCheckForUpdates={() => sendCommand({ type: "checkForUpdates" })}
        onApplyPendingUpdate={() =>
          sendCommand({ type: "applyPendingUpdate" })
        }
        onRequestRestart={requestUpdateRestart}
        onSaveUpdateSettings={(checkOnStartup, receiveBetaUpdates) => {
          setState((prev) => ({
            ...prev,
            updates: { ...prev.updates, checkOnStartup, receiveBetaUpdates },
          }))
          sendCommand({
            type: "saveUpdateSettings",
            checkOnStartup,
            receiveBetaUpdates,
          })
        }}
      />

      <ReleaseNotesDialog
        open={releaseNotesOpen}
        onOpenChange={setReleaseNotesOpen}
        updates={state.updates}
        onOpenSupportLink={(target, url) =>
          sendCommand({ type: "openSupportLink", target, url })
        }
        onApplyPendingUpdate={() =>
          sendCommand({ type: "applyPendingUpdate" })
        }
        onRequestRestart={requestUpdateRestart}
      />

      <UpdateRestartDialog
        version={restartDialogVersion}
        isDowngrade={state.updates.pendingIsDowngrade}
        onOpenChange={(open) => {
          if (!open) {
            setRestartDialogVersion(null)
          }
        }}
        onConfirmRestart={() =>
          sendCommand({ type: "confirmRestartForUpdate" })
        }
      />
    </div>
  )
}

function mergeWindowIcons(
  previous: AppState["windows"],
  incoming: AppState["windows"] | undefined
): AppState["windows"] {
  if (!incoming) {
    return previous
  }

  const previousByHwnd = new Map(previous.map((window) => [window.hwnd, window]))
  return incoming.map((window) => {
    if (window.iconDataUrl) {
      return window
    }

    const prior = previousByHwnd.get(window.hwnd)
    return prior?.iconDataUrl && prior.exeName === window.exeName
      ? { ...window, iconDataUrl: prior.iconDataUrl }
      : window
  })
}

function mergeKnownAppIcons(
  previous: AppState["knownApps"],
  incoming: AppState["knownApps"] | undefined
): AppState["knownApps"] {
  if (!incoming) {
    return previous
  }

  const previousByExe = new Map(
    previous.map((app) => [app.exeName.toLowerCase(), app])
  )
  return incoming.map((app) => {
    if (app.iconDataUrl) {
      return app
    }

    const prior = previousByExe.get(app.exeName.toLowerCase())
    return prior?.iconDataUrl ? { ...app, iconDataUrl: prior.iconDataUrl } : app
  })
}

function mergeRuleIcons(
  previous: AppState["rules"],
  incoming: AppState["rules"] | undefined
): AppState["rules"] {
  if (!incoming) {
    return previous
  }

  const previousByExe = new Map(
    previous.map((rule) => [rule.exeName.toLowerCase(), rule])
  )
  return incoming.map((rule) => {
    if (rule.iconDataUrl) {
      return rule
    }

    const prior = previousByExe.get(rule.exeName.toLowerCase())
    return prior?.iconDataUrl ? { ...rule, iconDataUrl: prior.iconDataUrl } : rule
  })
}

export default App
