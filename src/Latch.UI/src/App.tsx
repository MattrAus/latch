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
  BugIcon,
  CircleHelpIcon,
  FolderOpenIcon,
  HeartIcon,
  InfoIcon,
  KeyboardIcon,
  LifeBuoyIcon,
  LightbulbIcon,
  MonitorIcon,
  MoonIcon,
  OctagonXIcon,
  SlidersHorizontalIcon,
  SunIcon,
  WandSparklesIcon,
} from "lucide-react"
import { toast } from "sonner"
import { AboutDialog } from "@/components/latch/about-dialog"
import { MonitorStudio } from "@/components/latch/monitor-studio"
import { PresetGallery } from "@/components/latch/preset-gallery"
import { RulesPanel } from "@/components/latch/rules-panel"
import { ShortcutsSettingsPanel } from "@/components/latch/shortcuts-settings-panel"
import {
  resolveUpdateBannerState,
  TitlebarUpdatePill,
  UpdateBanner,
} from "@/components/latch/update-banner"
import { UpdateRestartDialog } from "@/components/latch/update-restart-dialog"
import { WelcomeDialog } from "@/components/latch/welcome-dialog"
import { useTheme, type Theme } from "@/components/theme-provider"
import { Button } from "@/components/ui/button"
import {
  DropdownMenu,
  DropdownMenuContent,
  DropdownMenuGroup,
  DropdownMenuItem,
  DropdownMenuSeparator,
  DropdownMenuTrigger,
} from "@/components/ui/dropdown-menu"
import {
  Field,
  FieldContent,
  FieldDescription,
  FieldGroup,
  FieldLabel,
} from "@/components/ui/field"
import {
  Popover,
  PopoverContent,
  PopoverDescription,
  PopoverHeader,
  PopoverTitle,
  PopoverTrigger,
} from "@/components/ui/popover"
import {
  SegmentedTabs,
  type SegmentedTabItem,
} from "@/components/ui/segmented-tabs"
import { Separator } from "@/components/ui/separator"
import { Switch } from "@/components/ui/switch"
import { ToggleGroup, ToggleGroupItem } from "@/components/ui/toggle-group"
import {
  Tooltip,
  TooltipContent,
  TooltipTrigger,
} from "@/components/ui/tooltip"
import {
  FALLBACK_STATE,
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
  const { theme, setTheme } = useTheme()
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
  const [helpOpen, setHelpOpen] = useState(false)
  const [aboutOpen, setAboutOpen] = useState(false)
  const [bannerDismissedKey, setBannerDismissedKey] = useState<string | null>(
    null
  )
  const [restartDialogVersion, setRestartDialogVersion] = useState<
    string | null
  >(null)

  const headerDragOriginRef = useRef<{
    pointerId: number
    x: number
    y: number
  } | null>(null)

  const isMaximized = Boolean(state.isMaximized)

  const clearPresetPreview = useCallback(() => {
    setPreviewTarget((prev) => {
      if (prev !== null) {
        sendCommand({ type: "clearPresetPreview" })
      }
      return null
    })
  }, [])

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

  const requestUpdateRestart = useCallback((version: string) => {
    setAboutOpen(false)
    setRestartDialogVersion(version)
  }, [])

  useEffect(() => {
    const unsubscribe = subscribeHostEvents((evt) => {
      switch (evt.type) {
        case "state":
          setState({
            ...FALLBACK_STATE,
            ...evt.data,
            general: { ...FALLBACK_STATE.general, ...evt.data.general },
            updates: { ...FALLBACK_STATE.updates, ...evt.data.updates },
            telemetry: {
              ...FALLBACK_STATE.telemetry,
              ...(evt.data.telemetry ?? {}),
            },
          })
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
          setRestartDialogVersion(evt.version)
          break
        case "exePicked":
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
        shiftDragSnap: next.shiftDragSnap,
        snapOnMaximize: next.snapOnMaximize,
        captionSnapFlyout: next.captionSnapFlyout,
        animateWindowSnap: next.animateWindowSnap,
        winArrowSnap: next.winArrowSnap,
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

  const handleSnapWindowToZone = useCallback(
    (hwnd: string, zoneIndex: number) => {
      sendCommand({
        type: "snapWindowToZone",
        hwnd,
        monitorKey: selectedMonitor.key,
        zoneIndex,
        forceBorderless: false,
      })
    },
    [selectedMonitor.key]
  )

  const clearDraftRuleExe = useCallback(() => setDraftRuleExe(null), [])

  const handleSaveRule = useCallback(
    (rule: AppRuleItemDto, originalExeName?: string) => {
      sendCommand({
        type: "saveRule",
        originalExeName,
        exeName: rule.exeName,
        exePath: rule.exePath ?? null,
        presetName: rule.presetName,
        monitorKey: rule.monitorKey,
        targetZoneIndex: rule.targetZoneIndex,
        forceSeconds: rule.forceSeconds,
        snapMode: rule.snapMode,
        flash: rule.flash,
        restoreOnClose: rule.restoreOnClose,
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
              highlightedZoneIndex={highlightedZoneIndex}
              previewPresetName={activePreviewPreset?.name ?? null}
              previewZones={previewZones}
              onSelectMonitor={handleSelectMonitor}
              onSnapWindowToZone={handleSnapWindowToZone}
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
            />
          </div>
        )
      default: {
        const _exhaustive: never = activeTab
        return _exhaustive
      }
    }
  }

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
            className="app-region-no-drag fixed inset-x-2.5 bottom-0 z-50 h-1.5 cursor-ns-resize"
          />
          <div
            aria-hidden="true"
            onPointerDown={handleResizePointerDown("left")}
            className="app-region-no-drag fixed inset-y-2 left-0 z-50 w-1.5 cursor-ew-resize"
          />
          <div
            aria-hidden="true"
            onPointerDown={handleResizePointerDown("right")}
            className="app-region-no-drag fixed top-11 right-0 bottom-2.5 z-50 w-1 cursor-ew-resize"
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
            className="app-region-no-drag fixed bottom-0 left-0 z-50 size-2.5 cursor-nesw-resize"
          />
          <div
            aria-hidden="true"
            onPointerDown={handleResizePointerDown("bottomRight")}
            className="app-region-no-drag fixed right-0 bottom-0 z-50 size-2.5 cursor-nwse-resize"
          />
        </>
      ) : null}

      {/* Unified Frameless Windows 11 Titlebar: 3-column balanced grid so navigation tabs stay dead-center */}
      <header
        onPointerDown={handleTitlebarPointerDown}
        onPointerMove={handleTitlebarPointerMove}
        onPointerUp={clearTitlebarDragOrigin}
        onPointerCancel={clearTitlebarDragOrigin}
        onDoubleClick={handleTitlebarDoubleClick}
        className="app-region-drag grid h-11 shrink-0 grid-cols-[1fr_auto_1fr] items-center gap-2 border-b bg-card/80 pr-0 pl-3 backdrop-blur-sm sm:pl-3.5"
      >
        {/* Left Cluster: Brand mark + Preferences & Help icon buttons (+ Stop Forcing pill when active) */}
        <div className="flex min-w-0 items-center gap-1.5 justify-self-start">
          <div className="flex shrink-0 items-center gap-2">
            <div
              aria-hidden="true"
              className="grid size-6 shrink-0 grid-cols-[1.2fr_1fr] gap-[2px] rounded-[5px] border border-border bg-muted/70 p-1"
            >
              <div className="rounded-[1.5px] bg-primary" />
              <div className="grid grid-rows-2 gap-[2px]">
                <div className="rounded-[1.5px] bg-foreground/70" />
                <div className="rounded-[1.5px] bg-foreground/35" />
              </div>
            </div>
            <span className="text-sm font-semibold tracking-tight">Latch</span>
          </div>

          <div
            aria-hidden="true"
            className="mx-1 h-3.5 w-px shrink-0 bg-border/80"
          />

          <div className="app-region-no-drag flex shrink-0 items-center gap-0.5">
            <Popover
              open={prefsOpen}
              onOpenChange={(nextOpen) => {
                if (nextOpen) clearPresetPreview()
                setPrefsOpen(nextOpen)
              }}
            >
              <Tooltip open={prefsOpen ? false : undefined}>
                <TooltipTrigger
                  render={
                    <PopoverTrigger
                      render={
                        <Button
                          variant="ghost"
                          size="icon-sm"
                          aria-label="Preferences"
                          className="size-7 text-muted-foreground hover:text-foreground data-popup-open:bg-muted data-popup-open:text-foreground"
                        />
                      }
                    />
                  }
                >
                  <SlidersHorizontalIcon className="size-3.5" />
                </TooltipTrigger>
                <TooltipContent side="bottom">Preferences</TooltipContent>
              </Tooltip>

              <PopoverContent
                align="start"
                className="max-h-[min(84dvh,calc(100vh-4rem))] w-80 overflow-y-auto"
              >
                <PopoverHeader>
                  <PopoverTitle>Preferences</PopoverTitle>
                  <PopoverDescription>
                    Window snapping and zone behavior.
                  </PopoverDescription>
                </PopoverHeader>

                <FieldGroup className="gap-3.5">
                  <Field orientation="horizontal">
                    <FieldContent>
                      <FieldLabel htmlFor="pref-shift-drag">
                        Shift + Drag to snap
                      </FieldLabel>
                      <FieldDescription>
                        Hold Shift while dragging a window
                      </FieldDescription>
                    </FieldContent>
                    <Switch
                      id="pref-shift-drag"
                      size="sm"
                      checked={state.general.shiftDragSnap}
                      onCheckedChange={(checked) =>
                        handleUpdateGeneral({ shiftDragSnap: checked })
                      }
                    />
                  </Field>

                  <Field orientation="horizontal">
                    <FieldContent>
                      <FieldLabel htmlFor="pref-max-snap">
                        Maximize into zone
                      </FieldLabel>
                      <FieldDescription>
                        Hold Shift while maximizing for full screen
                      </FieldDescription>
                    </FieldContent>
                    <Switch
                      id="pref-max-snap"
                      size="sm"
                      checked={state.general.snapOnMaximize}
                      onCheckedChange={(checked) =>
                        handleUpdateGeneral({ snapOnMaximize: checked })
                      }
                    />
                  </Field>

                  <Field orientation="horizontal">
                    <FieldContent>
                      <FieldLabel htmlFor="pref-caption-flyout">
                        Caption snap flyout
                      </FieldLabel>
                      <FieldDescription>
                        Hover maximize to pick a Latch zone
                      </FieldDescription>
                    </FieldContent>
                    <Switch
                      id="pref-caption-flyout"
                      size="sm"
                      checked={state.general.captionSnapFlyout ?? true}
                      onCheckedChange={(checked) =>
                        handleUpdateGeneral({ captionSnapFlyout: checked })
                      }
                    />
                  </Field>

                  <Field orientation="horizontal">
                    <FieldContent>
                      <FieldLabel htmlFor="pref-smooth-snap">
                        Smooth snap motion
                      </FieldLabel>
                      <FieldDescription>
                        Glide windows and zone previews smoothly
                      </FieldDescription>
                    </FieldContent>
                    <Switch
                      id="pref-smooth-snap"
                      size="sm"
                      checked={state.general.animateWindowSnap ?? true}
                      onCheckedChange={(checked) =>
                        handleUpdateGeneral({ animateWindowSnap: checked })
                      }
                    />
                  </Field>

                  <Field orientation="horizontal">
                    <FieldContent>
                      <FieldLabel htmlFor="pref-win-arrow">
                        Win + Arrow zone move
                      </FieldLabel>
                      <FieldDescription>
                        Move the focused window across Latch zones
                      </FieldDescription>
                    </FieldContent>
                    <Switch
                      id="pref-win-arrow"
                      size="sm"
                      checked={state.general.winArrowSnap ?? true}
                      onCheckedChange={(checked) =>
                        handleUpdateGeneral({ winArrowSnap: checked })
                      }
                    />
                  </Field>

                  <Separator />

                  <Field orientation="horizontal">
                    <FieldLabel>Zone gap</FieldLabel>
                    <ToggleGroup
                      variant="outline"
                      size="sm"
                      spacing={0}
                      value={[String(state.general.zoneGapPx)]}
                      onValueChange={(vals) => {
                        if (vals[0] !== undefined) {
                          handleUpdateGeneral({ zoneGapPx: Number(vals[0]) })
                        }
                      }}
                    >
                      <ToggleGroupItem value="0" className="px-2.5 text-xs">
                        0px
                      </ToggleGroupItem>
                      <ToggleGroupItem value="6" className="px-2.5 text-xs">
                        6px
                      </ToggleGroupItem>
                      <ToggleGroupItem value="12" className="px-2.5 text-xs">
                        12px
                      </ToggleGroupItem>
                    </ToggleGroup>
                  </Field>

                  <Field orientation="horizontal">
                    <FieldLabel>Appearance</FieldLabel>
                    <ToggleGroup
                      variant="outline"
                      size="sm"
                      spacing={0}
                      value={[theme]}
                      onValueChange={(vals) => {
                        const next = vals[0] as Theme | undefined
                        if (
                          next === "system" ||
                          next === "light" ||
                          next === "dark"
                        ) {
                          setTheme(next)
                        }
                      }}
                    >
                      <ToggleGroupItem value="system" className="px-2 text-xs">
                        System
                      </ToggleGroupItem>
                      <ToggleGroupItem
                        value="light"
                        className="gap-1 px-2 text-xs"
                      >
                        <SunIcon className="size-3" />
                        Light
                      </ToggleGroupItem>
                      <ToggleGroupItem
                        value="dark"
                        className="gap-1 px-2 text-xs"
                      >
                        <MoonIcon className="size-3" />
                        Dark
                      </ToggleGroupItem>
                    </ToggleGroup>
                  </Field>

                  <Separator />

                  <Field orientation="horizontal">
                    <FieldContent>
                      <FieldLabel htmlFor="pref-start-windows">
                        Start with Windows
                      </FieldLabel>
                      <FieldDescription>
                        Launch quietly in tray at sign-in
                      </FieldDescription>
                    </FieldContent>
                    <Switch
                      id="pref-start-windows"
                      size="sm"
                      checked={state.general.startWithWindows ?? false}
                      onCheckedChange={(checked) =>
                        handleUpdateGeneral({ startWithWindows: checked })
                      }
                    />
                  </Field>

                  <Field orientation="horizontal">
                    <FieldContent>
                      <div className="flex items-center gap-1.5">
                        <FieldLabel htmlFor="pref-always-admin">
                          Always run as Admin
                        </FieldLabel>
                        {state.isElevated ? (
                          <span className="rounded-full border border-primary/25 bg-primary/10 px-1.5 py-px text-[10px] font-medium text-primary">
                            Active
                          </span>
                        ) : null}
                      </div>
                      <FieldDescription>
                        Snap & force borderless on elevated games
                      </FieldDescription>
                    </FieldContent>
                    <Switch
                      id="pref-always-admin"
                      size="sm"
                      checked={state.general.alwaysRunAsAdmin ?? false}
                      onCheckedChange={(checked) =>
                        handleUpdateGeneral({ alwaysRunAsAdmin: checked })
                      }
                    />
                  </Field>

                  <Field orientation="horizontal">
                    <FieldContent>
                      <FieldLabel htmlFor="pref-telemetry">
                        Anonymous usage stats
                      </FieldLabel>
                      <FieldDescription>
                        Zero PII — turning off deletes install ID
                      </FieldDescription>
                    </FieldContent>
                    <Switch
                      id="pref-telemetry"
                      size="sm"
                      checked={state.telemetry.enabled}
                      onCheckedChange={(checked) =>
                        handleUpdateGeneral({ telemetryEnabled: checked })
                      }
                    />
                  </Field>
                </FieldGroup>
              </PopoverContent>
            </Popover>

            <DropdownMenu
              open={helpOpen}
              onOpenChange={(nextOpen) => {
                if (nextOpen) clearPresetPreview()
                setHelpOpen(nextOpen)
              }}
            >
              <Tooltip open={helpOpen ? false : undefined}>
                <TooltipTrigger
                  render={
                    <DropdownMenuTrigger
                      render={
                        <Button
                          variant="ghost"
                          size="icon-sm"
                          aria-label="Help"
                          className="relative size-7 text-muted-foreground hover:text-foreground data-popup-open:bg-muted data-popup-open:text-foreground"
                        />
                      }
                    />
                  }
                >
                  <CircleHelpIcon className="size-3.5" />
                  {updateMode !== "none" ? (
                    <span
                      aria-hidden="true"
                      className="pointer-events-none absolute top-1 right-1 size-1.5 rounded-full bg-primary ring-2 ring-card"
                    />
                  ) : null}
                </TooltipTrigger>
                <TooltipContent side="bottom">Help</TooltipContent>
              </Tooltip>

              <DropdownMenuContent align="start" className="min-w-52">
                <DropdownMenuGroup>
                  <DropdownMenuItem
                    onClick={() => {
                      clearPresetPreview()
                      setAboutOpen(true)
                    }}
                  >
                    <InfoIcon />
                    <span className="flex-1">About Latch</span>
                    {updateTargetVersion ? (
                      <span className="rounded-[4px] border border-primary/35 bg-primary/15 px-1.5 py-px font-mono text-[10px] font-semibold text-primary">
                        v{updateTargetVersion}
                      </span>
                    ) : null}
                  </DropdownMenuItem>
                  <DropdownMenuItem
                    onClick={() => sendCommand({ type: "openConfigFolder" })}
                  >
                    <FolderOpenIcon />
                    Open config folder
                  </DropdownMenuItem>
                </DropdownMenuGroup>
                <DropdownMenuSeparator />
                <DropdownMenuGroup>
                  <DropdownMenuItem
                    onClick={() =>
                      sendCommand({
                        type: "openSupportLink",
                        target: "supportGuide",
                      })
                    }
                  >
                    <LifeBuoyIcon />
                    Support guide
                  </DropdownMenuItem>
                  <DropdownMenuItem
                    onClick={() =>
                      sendCommand({
                        type: "openSupportLink",
                        target: "bugReport",
                      })
                    }
                  >
                    <BugIcon />
                    Report a bug…
                  </DropdownMenuItem>
                  <DropdownMenuItem
                    onClick={() =>
                      sendCommand({
                        type: "openSupportLink",
                        target: "featureRequest",
                      })
                    }
                  >
                    <LightbulbIcon />
                    Request a feature…
                  </DropdownMenuItem>
                </DropdownMenuGroup>
                <DropdownMenuSeparator />
                <DropdownMenuGroup>
                  <DropdownMenuItem
                    onClick={() =>
                      sendCommand({
                        type: "openSupportLink",
                        target: "sponsor",
                      })
                    }
                  >
                    <HeartIcon className="text-primary" />
                    {state.general.donateLabel || "Sponsor Latch"}
                  </DropdownMenuItem>
                </DropdownMenuGroup>
              </DropdownMenuContent>
            </DropdownMenu>

            {updateMode !== "none" && !showUpdateBanner ? (
              <TitlebarUpdatePill
                updates={state.updates}
                className="ml-1"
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

            {state.pinnedHwnd ? (
              <Tooltip>
                <TooltipTrigger
                  render={
                    <Button
                      variant="destructive"
                      size="xs"
                      className="ml-1 h-7 px-2"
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
          </div>
        </div>

        {/* Center Cluster: Segmented navigation tabs truly horizontally centered */}
        <div className="app-region-no-drag flex items-center justify-self-center">
          <SegmentedTabs
            items={navItems}
            value={activeTab}
            onValueChange={handleTabChange}
            layoutGroupId="latch-main-nav"
            aria-label="Latch sections"
          />
        </div>

        {/* Right Cluster: Strictly native-spec Win11 caption controls flush to top-right */}
        <div
          role="group"
          aria-label="Window controls"
          className="app-region-no-drag flex h-full items-stretch justify-self-end"
        >
          <button
            type="button"
            aria-label="Minimize"
            title="Minimize"
            onClick={() => sendCommand({ type: "windowMinimize" })}
            className="inline-flex h-full w-11 items-center justify-center text-foreground/75 transition-colors duration-100 hover:bg-foreground/[0.07] hover:text-foreground active:bg-foreground/[0.11] focus-visible:outline-none focus-visible:ring-1 focus-visible:ring-inset focus-visible:ring-ring"
          >
            <svg
              aria-hidden="true"
              width="10"
              height="10"
              viewBox="0 0 10 10"
              fill="none"
            >
              <path
                d="M 0,5 H 10"
                stroke="currentColor"
                strokeWidth="1"
                shapeRendering="crispEdges"
              />
            </svg>
          </button>

          <button
            type="button"
            aria-label={isMaximized ? "Restore" : "Maximize"}
            title={isMaximized ? "Restore Down" : "Maximize"}
            onClick={() => sendCommand({ type: "windowToggleMaximize" })}
            className="inline-flex h-full w-11 items-center justify-center text-foreground/75 transition-colors duration-100 hover:bg-foreground/[0.07] hover:text-foreground active:bg-foreground/[0.11] focus-visible:outline-none focus-visible:ring-1 focus-visible:ring-inset focus-visible:ring-ring"
          >
            {isMaximized ? (
              <svg
                aria-hidden="true"
                width="10"
                height="10"
                viewBox="0 0 10 10"
                fill="none"
              >
                <rect
                  x="0.5"
                  y="2.5"
                  width="7"
                  height="7"
                  rx="1"
                  stroke="currentColor"
                  strokeWidth="1"
                />
                <path
                  d="M 2.5,2.5 V 1.5 A 1,1 0 0 1 3.5,0.5 H 8.5 A 1,1 0 0 1 9.5,1.5 V 6.5 A 1,1 0 0 1 8.5,7.5 H 7.5"
                  stroke="currentColor"
                  strokeWidth="1"
                />
              </svg>
            ) : (
              <svg
                aria-hidden="true"
                width="10"
                height="10"
                viewBox="0 0 10 10"
                fill="none"
              >
                <rect
                  x="0.5"
                  y="0.5"
                  width="9"
                  height="9"
                  rx="1"
                  stroke="currentColor"
                  strokeWidth="1"
                />
              </svg>
            )}
          </button>

          <button
            type="button"
            aria-label="Close"
            title="Close"
            onClick={() => sendCommand({ type: "windowClose" })}
            className="inline-flex h-full w-11 items-center justify-center text-foreground/75 transition-colors duration-100 hover:bg-[#e81123] hover:text-white active:bg-[#c42b1c] active:text-white focus-visible:outline-none focus-visible:ring-1 focus-visible:ring-inset focus-visible:ring-ring"
          >
            <svg
              aria-hidden="true"
              width="10"
              height="10"
              viewBox="0 0 10 10"
              fill="none"
            >
              <path
                d="M 0.5,0.5 L 9.5,9.5 M 9.5,0.5 L 0.5,9.5"
                stroke="currentColor"
                strokeWidth="1.1"
                strokeLinecap="round"
              />
            </svg>
          </button>
        </div>
      </header>

      {showUpdateBanner ? (
        <UpdateBanner
          updates={state.updates}
          onInstallUpdate={() => sendCommand({ type: "applyPendingUpdate" })}
          onRequestRestart={requestUpdateRestart}
          onOpenDetails={() => {
            clearPresetPreview()
            setAboutOpen(true)
          }}
          onDismiss={() => {
            if (activeUpdateKey) {
              setBannerDismissedKey(activeUpdateKey)
            }
          }}
        />
      ) : null}

      <main className="flex min-h-0 flex-1 flex-col overflow-hidden">
        {renderMainView()}
      </main>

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

      <AboutDialog
        open={aboutOpen}
        onOpenChange={setAboutOpen}
        appVersion={state.appVersion}
        configPath={state.configPath}
        isElevated={state.isElevated}
        general={state.general}
        updates={state.updates}
        publisher={state.publisher}
        onOpenConfigFolder={() => sendCommand({ type: "openConfigFolder" })}
        onOpenSupportLink={(target) =>
          sendCommand({ type: "openSupportLink", target })
        }
        onCheckForUpdates={() => sendCommand({ type: "checkForUpdates" })}
        onApplyPendingUpdate={() =>
          sendCommand({ type: "applyPendingUpdate" })
        }
        onRequestRestart={requestUpdateRestart}
        onSaveUpdateSettings={(githubRepoUrl, checkOnStartup) =>
          sendCommand({
            type: "saveUpdateSettings",
            githubRepoUrl,
            checkOnStartup,
          })
        }
      />

      <UpdateRestartDialog
        version={restartDialogVersion}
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

export default App
