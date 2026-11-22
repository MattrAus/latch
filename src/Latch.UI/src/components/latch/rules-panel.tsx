import { useEffect, useMemo, useState } from "react"
import {
  Gamepad2Icon,
  LayersIcon,
  LayoutGridIcon,
  PencilIcon,
  PlusIcon,
  SparklesIcon,
  Trash2Icon,
} from "lucide-react"
import { motion } from "motion/react"
import { toast } from "sonner"
import {
  AppIconBadge,
  formatFriendlyAppName,
  isLatchSelfExecutable,
  normalizeExeFilename,
} from "@/components/latch/app-icon"
import {
  AppPicker,
  type AppPickerSelection,
} from "@/components/latch/app-picker"
import {
  clampDisplayAspect,
  LayoutMiniThumbnail,
  monitorZonesToBoxes,
  RuleDisplayStage,
} from "@/components/latch/layout-preview"
import {
  AlertDialog,
  AlertDialogAction,
  AlertDialogCancel,
  AlertDialogContent,
  AlertDialogDescription,
  AlertDialogFooter,
  AlertDialogHeader,
  AlertDialogTitle,
} from "@/components/ui/alert-dialog"
import { Button } from "@/components/ui/button"
import {
  Dialog,
  DialogBody,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle,
} from "@/components/ui/dialog"
import { FieldLabel } from "@/components/ui/field"
import {
  SegmentedTabs,
  type SegmentedTabItem,
} from "@/components/ui/segmented-tabs"
import { Switch } from "@/components/ui/switch"
import { ToggleGroup, ToggleGroupItem } from "@/components/ui/toggle-group"
import {
  sendCommand,
  subscribeHostEvents,
  type AppRuleItemDto,
  type KnownAppDto,
  type MonitorDto,
  type OpenWindowDto,
  type PresetItemDto,
  type SnapMode,
} from "@/lib/bridge"
import { cn } from "@/lib/utils"

interface RulesPanelProps {
  rules: AppRuleItemDto[]
  presets: PresetItemDto[]
  monitors: MonitorDto[]
  windows: OpenWindowDto[]
  knownApps: KnownAppDto[]
  draftExeName: string | null
  onClearDraftExe: () => void
  onSaveRule: (rule: AppRuleItemDto, originalExeName?: string) => void
  onRemoveRule: (exeName: string) => void
}

function ruleWithSnapMode(rule: AppRuleItemDto, nextMode: SnapMode): AppRuleItemDto {
  return {
    ...rule,
    snapMode: nextMode,
    targetZoneIndex:
      nextMode === "none" ? null : rule.targetZoneIndex,
    forceSeconds:
      nextMode === "forceBorderless"
        ? (rule.forceSeconds ?? 0)
        : null,
  }
}

const SNAP_MODE_TABS: readonly SegmentedTabItem<SnapMode>[] = [
  {
    value: "soft",
    label: "Snap to Zone",
    icon: <LayoutGridIcon />,
  },
  {
    value: "forceBorderless",
    label: "Borderless Game",
    icon: <Gamepad2Icon />,
  },
  {
    value: "none",
    label: "Layout Only",
    icon: <LayersIcon />,
  },
]

export function RulesPanel({
  rules,
  presets,
  monitors,
  windows,
  knownApps,
  draftExeName,
  onClearDraftExe,
  onSaveRule,
  onRemoveRule,
}: RulesPanelProps) {
  const [dialogOpen, setDialogOpen] = useState(false)
  const [editingOriginalExe, setEditingOriginalExe] = useState<
    string | undefined
  >(undefined)
  const [exeName, setExeName] = useState("")
  const [exePath, setExePath] = useState<string | null>(null)
  const [customMeta, setCustomMeta] = useState<{
    exeName: string
    appName: string
    iconDataUrl: string | null
  } | null>(null)

  const [presetName, setPresetName] = useState(
    presets[0]?.name ?? "Two-way horizontal"
  )
  const [monitorValue, setMonitorValue] = useState<string>("auto")
  const [targetZoneValue, setTargetZoneValue] = useState<string>("0")
  const [forceDurationValue, setForceDurationValue] = useState<string>("0")
  const [snapMode, setSnapMode] = useState<SnapMode>("soft")
  const [flash, setFlash] = useState(true)
  const [restoreOnClose, setRestoreOnClose] = useState(true)
  const [hoveredExe, setHoveredExe] = useState<string | null>(null)
  const [prevDraftExe, setPrevDraftExe] = useState<string | null>(null)

  const [deleteTarget, setDeleteTarget] = useState<AppRuleItemDto | null>(null)

  // Merge host-discovered apps with currently open windows so every running app is always selectable
  const mergedKnownApps = useMemo<KnownAppDto[]>(() => {
    const byExe = new Map<string, KnownAppDto>()

    for (const w of windows) {
      if (!w.exeName || isLatchSelfExecutable(w.exeName)) continue
      const key = w.exeName.toLowerCase()
      if (!byExe.has(key)) {
        byExe.set(key, {
          exeName: w.exeName,
          appName: formatFriendlyAppName(w.exeName, w.appName || w.title),
          exePath: w.exePath ?? null,
          iconDataUrl: w.iconDataUrl ?? null,
          isRunning: true,
          source: "running",
        })
      }
    }

    for (const app of knownApps) {
      if (!app.exeName || isLatchSelfExecutable(app.exeName)) continue
      const key = app.exeName.toLowerCase()
      const existing = byExe.get(key)
      if (existing) {
        byExe.set(key, {
          ...existing,
          appName: app.appName || existing.appName,
          exePath: app.exePath ?? existing.exePath,
          iconDataUrl: app.iconDataUrl ?? existing.iconDataUrl,
          isRunning: existing.isRunning || app.isRunning,
        })
      } else {
        byExe.set(key, app)
      }
    }

    return Array.from(byExe.values()).sort((a, b) => {
      if (a.isRunning !== b.isRunning) return a.isRunning ? -1 : 1
      return a.appName.localeCompare(b.appName)
    })
  }, [knownApps, windows])

  // Listen for native "Browse .exe…" file picker results from WebUiBridge
  useEffect(() => {
    return subscribeHostEvents((evt) => {
      if (evt.type === "exePicked") {
        if (isLatchSelfExecutable(evt.exeName)) {
          toast.error("Latch cannot target itself with a launch rule")
          return
        }
        setExeName(evt.exeName)
        setExePath(evt.exePath)
        setCustomMeta({
          exeName: evt.exeName,
          appName: evt.appName,
          iconDataUrl: evt.iconDataUrl,
        })
        setDialogOpen(true)
      }
    })
  }, [])

  const loadRuleIntoForm = (rule: AppRuleItemDto) => {
    setEditingOriginalExe(rule.exeName)
    setExeName(rule.exeName)
    setExePath(rule.exePath ?? null)
    setCustomMeta(
      rule.appName || rule.iconDataUrl
        ? {
            exeName: rule.exeName,
            appName: formatFriendlyAppName(rule.exeName, rule.appName),
            iconDataUrl: rule.iconDataUrl ?? null,
          }
        : null
    )
    setPresetName(rule.presetName ? rule.presetName : "__keep__")
    setMonitorValue(rule.monitorKey ?? "auto")
    setTargetZoneValue(
      rule.targetZoneIndex === null ? "auto" : String(rule.targetZoneIndex)
    )
    setForceDurationValue(
      rule.forceSeconds === null ? "0" : String(rule.forceSeconds)
    )
    setSnapMode(rule.snapMode)
    setFlash(rule.flash)
    setRestoreOnClose(rule.restoreOnClose)
  }

  if (draftExeName !== prevDraftExe) {
    setPrevDraftExe(draftExeName)
    if (draftExeName) {
      const existing = rules.find(
        (r) => r.exeName.toLowerCase() === draftExeName.toLowerCase()
      )
      if (existing) {
        loadRuleIntoForm(existing)
      } else {
        const winMatch = windows.find(
          (w) => w.exeName.toLowerCase() === draftExeName.toLowerCase()
        )
        const primaryMon =
          (winMatch?.monitorKey
            ? monitors.find((m) => m.key === winMatch.monitorKey)
            : null) ??
          monitors.find((m) => m.isPrimary) ??
          monitors[0]

        setEditingOriginalExe(undefined)
        setExeName(draftExeName)
        setExePath(winMatch?.exePath ?? null)
        setCustomMeta(
          winMatch
            ? {
                exeName: winMatch.exeName,
                appName: formatFriendlyAppName(
                  winMatch.exeName,
                  winMatch.appName
                ),
                iconDataUrl: winMatch.iconDataUrl ?? null,
              }
            : null
        )
        setPresetName(
          primaryMon?.activeLayoutName ||
            (presets[0]?.name ?? "Two-way horizontal")
        )
        setMonitorValue("auto")
        setTargetZoneValue(
          typeof winMatch?.snappedZoneIndex === "number"
            ? String(winMatch.snappedZoneIndex)
            : "0"
        )
        setForceDurationValue("0")
        setSnapMode("soft")
        setFlash(true)
        setRestoreOnClose(true)
      }
      setDialogOpen(true)
    }
  }

  const selectedKnownApp = useMemo(() => {
    const key = exeName.trim().toLowerCase()
    if (!key) return null
    return (
      mergedKnownApps.find((a) => a.exeName.toLowerCase() === key) ?? null
    )
  }, [exeName, mergedKnownApps])

  const selectedAppName = useMemo(() => {
    if (
      customMeta &&
      customMeta.exeName.toLowerCase() === exeName.trim().toLowerCase()
    ) {
      return customMeta.appName
    }
    if (selectedKnownApp) {
      return selectedKnownApp.appName
    }
    return formatFriendlyAppName(exeName)
  }, [customMeta, exeName, selectedKnownApp])

  const selectedAppIconUrl = useMemo(() => {
    if (
      customMeta &&
      customMeta.exeName.toLowerCase() === exeName.trim().toLowerCase() &&
      customMeta.iconDataUrl
    ) {
      return customMeta.iconDataUrl
    }
    return selectedKnownApp?.iconDataUrl ?? null
  }, [customMeta, exeName, selectedKnownApp])

  const openBlankRuleDialog = () => {
    const primaryMon = monitors.find((m) => m.isPrimary) ?? monitors[0]
    setEditingOriginalExe(undefined)
    setExeName("")
    setExePath(null)
    setCustomMeta(null)
    setPresetName(
      primaryMon?.activeLayoutName ||
        (presets[0]?.name ?? "Two-way horizontal")
    )
    setMonitorValue("auto")
    setTargetZoneValue("0")
    setForceDurationValue("0")
    setSnapMode("soft")
    setFlash(true)
    setRestoreOnClose(true)
    setDialogOpen(true)
  }

  const openEditRuleDialog = (rule: AppRuleItemDto) => {
    loadRuleIntoForm(rule)
    setDialogOpen(true)
  }

  const handleSelectApp = (selection: AppPickerSelection) => {
    const cleanExe = normalizeExeFilename(selection.exeName)
    setExeName(cleanExe)
    setExePath(selection.exePath ?? null)
    setCustomMeta({
      exeName: cleanExe,
      appName: formatFriendlyAppName(cleanExe, selection.appName),
      iconDataUrl: selection.iconDataUrl ?? null,
    })
  }

  const handleSubmit = () => {
    const normalizedExe = normalizeExeFilename(exeName)
    if (!normalizedExe) return

    onSaveRule(
      {
        exeName: normalizedExe,
        exePath: exePath ?? selectedKnownApp?.exePath ?? null,
        appName: selectedAppName,
        iconDataUrl: selectedAppIconUrl,
        presetName: presetName === "__keep__" ? "" : presetName,
        monitorKey: monitorValue === "auto" ? null : monitorValue,
        targetZoneIndex:
          snapMode === "none" || targetZoneValue === "auto"
            ? null
            : Number(targetZoneValue),
        forceSeconds:
          snapMode === "forceBorderless" ? Number(forceDurationValue) : null,
        snapMode,
        flash,
        restoreOnClose: presetName === "__keep__" ? false : restoreOnClose,
      },
      editingOriginalExe
    )
    setDialogOpen(false)
    onClearDraftExe()
  }

  const handleListSnapModeChange = (
    rule: AppRuleItemDto,
    nextMode: SnapMode
  ) => {
    if (nextMode === rule.snapMode) return
    onSaveRule(ruleWithSnapMode(rule, nextMode))
  }

  const confirmDeleteRule = (rule: AppRuleItemDto) => {
    const friendly = formatFriendlyAppName(rule.exeName, rule.appName)
    onRemoveRule(rule.exeName)
    setDeleteTarget(null)
    toast(`Removed rule for ${friendly}`, {
      action: {
        label: "Undo",
        onClick: () => onSaveRule(rule),
      },
    })
  }

  const primaryMonitor =
    monitors.find((m) => m.isPrimary) ??
    monitors[0] ?? {
      key: "\\\\.\\DISPLAY1",
      label: "Primary Display",
      deviceName: "\\\\.\\DISPLAY1",
      isPrimary: true,
      width: 2560,
      height: 1440,
      activeLayoutName: "Two-way horizontal",
      zones: [
        { index: 0, x: 0, y: 0, width: 1280, height: 1440, aspect: "8:9" },
        { index: 1, x: 1280, y: 0, width: 1280, height: 1440, aspect: "8:9" },
      ],
    }

  return (
    <div className="mx-auto flex w-full max-w-4xl flex-col gap-4">
      <div className="flex items-center justify-between gap-4">
        <div className="space-y-0.5">
          <h2 className="text-sm font-semibold tracking-tight text-foreground">
            App &amp; Game Rules
          </h2>
          <p className="text-xs text-muted-foreground">
            Automatically switch layouts or snap windows into a target zone when
            an app launches.
          </p>
        </div>

        <Button size="xs" className="h-7 px-2.5" onClick={openBlankRuleDialog}>
          <PlusIcon data-icon="inline-start" />
          Add Rule
        </Button>
      </div>

      {rules.length === 0 ? (
        <div className="flex flex-col items-center justify-center gap-2 rounded-lg border bg-card px-6 py-14 text-center">
          <SparklesIcon className="size-5 text-muted-foreground/60" />
          <p className="text-sm font-medium text-foreground">
            No launch rules configured
          </p>
          <p className="max-w-sm text-xs text-muted-foreground">
            Create a rule for Discord, your browser, or a game so Latch prepares
            the right layout and zone automatically.
          </p>
          <Button
            variant="outline"
            size="sm"
            className="mt-2"
            onClick={openBlankRuleDialog}
          >
            <PlusIcon data-icon="inline-start" />
            Add First Rule
          </Button>
        </div>
      ) : (
        <div
          onMouseLeave={() => setHoveredExe(null)}
          className="divide-y divide-border/70 overflow-hidden rounded-lg border bg-card"
        >
          {rules.map((rule) => {
            const isHovered = hoveredExe === rule.exeName
            const knownMatch = mergedKnownApps.find(
              (a) => a.exeName.toLowerCase() === rule.exeName.toLowerCase()
            )
            const displayAppName = formatFriendlyAppName(
              rule.exeName,
              rule.appName ?? knownMatch?.appName
            )
            const iconUrl = rule.iconDataUrl ?? knownMatch?.iconDataUrl ?? null

            const ruleMonitor = rule.monitorKey
              ? (monitors.find((m) => m.key === rule.monitorKey) ??
                primaryMonitor)
              : primaryMonitor

            const matchedPreset = rule.presetName
              ? presets.find(
                  (p) => p.name.toLowerCase() === rule.presetName.toLowerCase()
                )
              : null

            const ruleBoxes =
              matchedPreset && matchedPreset.boxes.length > 0
                ? matchedPreset.boxes
                : monitorZonesToBoxes(ruleMonitor)

            const highlightedZone =
              rule.snapMode !== "none" &&
              rule.targetZoneIndex !== null &&
              rule.targetZoneIndex >= 0 &&
              rule.targetZoneIndex < ruleBoxes.length
                ? rule.targetZoneIndex
                : null

            const monitorBadgeLabel = rule.monitorKey
              ? ruleMonitor.isPrimary
                ? "Primary"
                : ruleMonitor.label
              : null

            return (
              <div
                key={rule.exeName}
                onClick={() => openEditRuleDialog(rule)}
                onMouseEnter={() => setHoveredExe(rule.exeName)}
                className="group/rule relative flex min-w-0 cursor-pointer items-center justify-between gap-4 overflow-hidden px-4 py-3 transition-colors"
              >
                {isHovered ? (
                  <motion.div
                    layoutId="rules-list-hover"
                    transition={{ type: "spring", stiffness: 520, damping: 42 }}
                    className="pointer-events-none absolute inset-0 bg-foreground/[0.03]"
                  />
                ) : null}

                {/* Left: App Icon + Friendly Name + .exe */}
                <div className="relative z-10 flex min-w-0 flex-1 items-center gap-3">
                  <AppIconBadge
                    iconDataUrl={iconUrl}
                    appName={displayAppName}
                    exeName={rule.exeName}
                    size="md"
                    active={knownMatch?.isRunning}
                  />

                  <div className="flex min-w-0 flex-col">
                    <div className="flex min-w-0 items-center gap-2 overflow-hidden">
                      <span className="min-w-0 truncate text-[13px] font-semibold text-foreground">
                        {displayAppName}
                      </span>
                      <span
                        className="min-w-0 max-w-[45%] shrink truncate font-mono text-[11px] text-muted-foreground"
                        title={rule.exeName}
                      >
                        {rule.exeName}
                      </span>
                    </div>

                    <div className="flex flex-wrap items-center gap-x-1.5 gap-y-0.5 text-xs text-muted-foreground">
                      <span className="truncate">
                        {rule.presetName
                          ? rule.presetName
                          : "Keep active layout"}
                      </span>

                      {rule.snapMode !== "none" ? (
                        <>
                          <span className="text-border">·</span>
                          <span
                            className={cn(
                              "font-medium",
                              highlightedZone !== null
                                ? "text-primary"
                                : "text-muted-foreground"
                            )}
                          >
                            {highlightedZone === null
                              ? "Auto zone"
                              : `Zone ${highlightedZone + 1}`}
                          </span>
                        </>
                      ) : null}

                      {monitorBadgeLabel ? (
                        <>
                          <span className="text-border">·</span>
                          <span>{monitorBadgeLabel}</span>
                        </>
                      ) : null}

                      {rule.snapMode === "forceBorderless" ? (
                        <>
                          <span className="text-border">·</span>
                          <span>
                            {rule.forceSeconds === null || rule.forceSeconds === 0
                              ? "Pinned while open"
                              : `Hold ${rule.forceSeconds}s`}
                          </span>
                        </>
                      ) : null}

                      {rule.restoreOnClose && rule.presetName ? (
                        <>
                          <span className="text-border">·</span>
                          <span>Restores on exit</span>
                        </>
                      ) : null}
                    </div>
                  </div>
                </div>

                {/* Right: Snap mode control + zone thumbnail + hover actions */}
                <div className="relative z-10 flex shrink-0 items-center gap-2.5">
                  <ToggleGroup
                    variant="outline"
                    size="sm"
                    spacing={0}
                    value={[rule.snapMode]}
                    onValueChange={(vals) => {
                      const next = vals[0]
                      if (
                        next === "soft" ||
                        next === "forceBorderless" ||
                        next === "none"
                      ) {
                        handleListSnapModeChange(rule, next)
                      }
                    }}
                    aria-label={`Window action for ${displayAppName}`}
                    className="shrink-0"
                    onClick={(e) => e.stopPropagation()}
                  >
                    <ToggleGroupItem
                      value="soft"
                      title="Soft snap to zone"
                      className="h-6 px-1.5 text-[10px] font-medium sm:px-2"
                    >
                      Soft
                    </ToggleGroupItem>
                    <ToggleGroupItem
                      value="forceBorderless"
                      title="Force borderless into zone"
                      className="h-6 px-1.5 text-[10px] font-medium sm:px-2"
                    >
                      Force
                    </ToggleGroupItem>
                    <ToggleGroupItem
                      value="none"
                      title="Switch layout only"
                      className="h-6 px-1.5 text-[10px] font-medium sm:px-2"
                    >
                      <span className="hidden min-[900px]:inline">Layout only</span>
                      <span className="min-[900px]:hidden">Layout</span>
                    </ToggleGroupItem>
                  </ToggleGroup>

                  <LayoutMiniThumbnail
                    size="md"
                    aspectRatio={clampDisplayAspect(
                      ruleMonitor.width,
                      ruleMonitor.height
                    )}
                    boxes={ruleBoxes}
                    highlightedZoneIndex={highlightedZone}
                    highlightAll={
                      rule.snapMode === "none" || highlightedZone === null
                    }
                    dashed={!rule.presetName}
                  />

                  <div
                    className="flex shrink-0 items-center gap-0.5 opacity-0 transition-opacity focus-within:opacity-100 group-hover/rule:opacity-100"
                    onClick={(e) => e.stopPropagation()}
                  >
                    <Button
                      variant="ghost"
                      size="icon-xs"
                      onClick={() => openEditRuleDialog(rule)}
                    >
                      <PencilIcon />
                      <span className="sr-only">Edit rule</span>
                    </Button>
                    <Button
                      variant="ghost"
                      size="icon-xs"
                      className="text-muted-foreground hover:text-destructive"
                      onClick={() => setDeleteTarget(rule)}
                    >
                      <Trash2Icon />
                      <span className="sr-only">Delete rule</span>
                    </Button>
                  </div>
                </div>
              </div>
            )
          })}
        </div>
      )}

      {/* Visual, Spatial New / Edit Launch Rule Dialog */}
      <Dialog
        open={dialogOpen}
        onOpenChange={(nextOpen) => {
          setDialogOpen(nextOpen)
          if (!nextOpen) {
            onClearDraftExe()
          }
        }}
      >
        <DialogContent className="gap-2.5 px-5 py-4 sm:max-w-[620px]">
          <DialogHeader className="gap-1">
            <DialogTitle className="text-base font-semibold">
              {editingOriginalExe
                ? `Edit Launch Rule · ${selectedAppName}`
                : "New Launch Rule"}
            </DialogTitle>
            <DialogDescription className="text-xs">
              Pick an application or game, then click a zone on the display to
              choose how Latch places it.
            </DialogDescription>
          </DialogHeader>

          <DialogBody className="-mr-1.5 flex flex-col gap-2.5 pr-1.5">
            {/* 1. Compact App Selector Trigger + Quick Running Strip */}
            <div className="flex shrink-0 flex-col gap-1.5">
              <FieldLabel className="text-xs">Application or Game</FieldLabel>
              <AppPicker
                exeName={exeName}
                exePath={exePath}
                resolvedAppName={selectedAppName}
                resolvedIconUrl={selectedAppIconUrl}
                isRunning={Boolean(selectedKnownApp?.isRunning)}
                knownApps={mergedKnownApps}
                onSelectApp={handleSelectApp}
                onBrowseExecutable={() =>
                  sendCommand({ type: "browseExecutable" })
                }
              />
            </div>

            {/* 2. Window Action Segmented Control (+ Progressive Borderless Hold) */}
            <div className="flex shrink-0 flex-col gap-2">
              <div className="flex flex-wrap items-center justify-between gap-2">
                <FieldLabel className="text-xs">Window Action</FieldLabel>
                <SegmentedTabs
                  items={SNAP_MODE_TABS}
                  value={snapMode}
                  onValueChange={setSnapMode}
                  layoutGroupId="rule-snap-mode"
                  aria-label="Window action when opened"
                />
              </div>

              {snapMode === "forceBorderless" ? (
                <div className="flex flex-wrap items-center justify-between gap-2 rounded-md border border-primary/25 bg-primary/[0.05] px-3 py-1.5">
                  <div className="flex flex-col">
                    <span className="text-xs font-medium text-foreground">
                      Borderless Hold Duration
                    </span>
                    <span className="text-[11px] text-muted-foreground">
                      {forceDurationValue === "0"
                        ? "Snaps the game back automatically anytime it resets to fullscreen"
                        : "Re-applies zone bounds only during initial launch"}
                    </span>
                  </div>

                  <ToggleGroup
                    variant="outline"
                    size="sm"
                    spacing={0}
                    value={[forceDurationValue]}
                    onValueChange={(vals) => {
                      if (vals[0] !== undefined) setForceDurationValue(vals[0])
                    }}
                  >
                    <ToggleGroupItem value="0" className="h-7 px-2.5 text-xs">
                      Pin while open
                    </ToggleGroupItem>
                    <ToggleGroupItem value="15" className="h-7 px-2.5 text-xs">
                      15s
                    </ToggleGroupItem>
                    <ToggleGroupItem value="30" className="h-7 px-2.5 text-xs">
                      30s
                    </ToggleGroupItem>
                  </ToggleGroup>
                </div>
              ) : null}
            </div>

            {/* 3. Spatial Display, Interactive Zone Map & Attached Layout Strip */}
            <RuleDisplayStage
              monitors={monitors}
              monitorValue={monitorValue}
              onMonitorValueChange={setMonitorValue}
              presets={presets}
              presetName={presetName}
              onPresetNameChange={setPresetName}
              snapMode={snapMode}
              targetZoneValue={targetZoneValue}
              onTargetZoneChange={setTargetZoneValue}
              selectedAppName={selectedAppName}
              selectedAppIconUrl={selectedAppIconUrl}
              selectedExeName={exeName}
            />

            {/* 4. Compact Trigger Behavior Toggles */}
            <div className="grid shrink-0 grid-cols-1 gap-2 sm:grid-cols-2">
              <label
                htmlFor="rule-restore-switch"
                className={cn(
                  "flex cursor-pointer items-center justify-between gap-2.5 rounded-md border bg-muted/20 px-3 py-1.5 transition-colors hover:bg-muted/35",
                  presetName === "__keep__" && "cursor-not-allowed opacity-55"
                )}
              >
                <div className="flex min-w-0 flex-col">
                  <span className="text-xs font-medium text-foreground">
                    Restore layout on exit
                  </span>
                  <span className="truncate text-[11px] text-muted-foreground">
                    {presetName === "__keep__"
                      ? "Select a layout above to enable"
                      : "Reverts when app closes"}
                  </span>
                </div>
                <Switch
                  id="rule-restore-switch"
                  size="sm"
                  disabled={presetName === "__keep__"}
                  checked={presetName !== "__keep__" && restoreOnClose}
                  onCheckedChange={setRestoreOnClose}
                />
              </label>

              <label
                htmlFor="rule-flash-switch"
                className="flex cursor-pointer items-center justify-between gap-2.5 rounded-md border bg-muted/20 px-3 py-1.5 transition-colors hover:bg-muted/35"
              >
                <div className="flex min-w-0 flex-col">
                  <span className="text-xs font-medium text-foreground">
                    Flash zones on trigger
                  </span>
                  <span className="truncate text-[11px] text-muted-foreground">
                    Briefly previews active zones
                  </span>
                </div>
                <Switch
                  id="rule-flash-switch"
                  size="sm"
                  checked={flash}
                  onCheckedChange={setFlash}
                />
              </label>
            </div>
          </DialogBody>

          <DialogFooter className="border-t border-border/40 pt-2.5">
            <Button
              onClick={handleSubmit}
              disabled={!normalizeExeFilename(exeName)}
            >
              {editingOriginalExe ? "Save Changes" : "Add Rule"}
            </Button>
          </DialogFooter>
        </DialogContent>
      </Dialog>

      {/* Safe Delete Rule Confirmation */}
      <AlertDialog
        open={deleteTarget !== null}
        onOpenChange={(open) => {
          if (!open) setDeleteTarget(null)
        }}
      >
        <AlertDialogContent size="sm">
          <AlertDialogHeader>
            <AlertDialogTitle>
              Remove rule for{" "}
              {formatFriendlyAppName(
                deleteTarget?.exeName,
                deleteTarget?.appName
              )}
              ?
            </AlertDialogTitle>
            <AlertDialogDescription>
              Latch will stop switching layouts automatically when{" "}
              <span className="font-mono">{deleteTarget?.exeName}</span> opens.
            </AlertDialogDescription>
          </AlertDialogHeader>
          <AlertDialogFooter>
            <AlertDialogCancel>Cancel</AlertDialogCancel>
            <AlertDialogAction
              variant="destructive"
              onClick={() => {
                if (deleteTarget) confirmDeleteRule(deleteTarget)
              }}
            >
              Remove Rule
            </AlertDialogAction>
          </AlertDialogFooter>
        </AlertDialogContent>
      </AlertDialog>
    </div>
  )
}
