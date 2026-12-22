import { useEffect, useMemo, useState, type ReactNode } from "react"
import {
  ChevronDownIcon,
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
  Collapsible,
  CollapsibleContent,
  CollapsibleTrigger,
} from "@/components/ui/collapsible"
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
import { Switch } from "@/components/ui/switch"
import { ToggleGroup, ToggleGroupItem } from "@/components/ui/toggle-group"
import {
  sendCommand,
  subscribeHostEvents,
  type AppRuleItemDto,
  type AppRuleTrigger,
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

function snapModeLabel(mode: SnapMode): string {
  switch (mode) {
    case "forceBorderless":
      return "Borderless"
    case "none":
      return "Layout only"
    case "soft":
      return "Snap"
    default: {
      const _exhaustive: never = mode
      return _exhaustive
    }
  }
}

function zoneTargetLabel(
  rule: AppRuleItemDto,
  highlightedZone: number | null
): string | null {
  if (rule.snapMode === "none") return null
  if (highlightedZone !== null) return `Zone ${highlightedZone + 1}`
  return "Auto zone"
}

const SNAP_MODE_OPTIONS: readonly {
  value: SnapMode
  label: string
  description: string
  icon: ReactNode
}[] = [
  {
    value: "soft",
    label: "Snap to Zone",
    description: "Place the window into a zone",
    icon: <LayoutGridIcon className="size-3.5" />,
  },
  {
    value: "forceBorderless",
    label: "Borderless Game",
    description: "Needs Borderless Windowed. Elevated games need Latch as Admin.",
    icon: <Gamepad2Icon className="size-3.5" />,
  },
  {
    value: "none",
    label: "Layout Only",
    description: "Switch layout without moving the window",
    icon: <LayersIcon className="size-3.5" />,
  },
]

const TRIGGER_OPTIONS: readonly {
  value: AppRuleTrigger
  label: string
  description: string
}[] = [
  {
    value: "shown",
    label: "On launch",
    description: "When the window first appears",
  },
  {
    value: "focus",
    label: "On focus",
    description: "Each time the window is focused",
  },
  {
    value: "restore",
    label: "On restore",
    description: "When restored from minimize",
  },
]

function hasAdvancedOverrides(opts: {
  trigger: AppRuleTrigger
  delayMs: number
  flash: boolean
  stealFocus: boolean
}): boolean {
  return (
    opts.trigger !== "shown" ||
    opts.delayMs !== 0 ||
    !opts.flash ||
    !opts.stealFocus
  )
}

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
  const [editingEnabled, setEditingEnabled] = useState(true)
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
  const [snapMode, setSnapMode] = useState<SnapMode>("soft")
  const [flash, setFlash] = useState(true)
  const [restoreOnClose, setRestoreOnClose] = useState(true)
  const [trigger, setTrigger] = useState<AppRuleTrigger>("shown")
  const [delayMs, setDelayMs] = useState(0)
  const [stealFocus, setStealFocus] = useState(true)
  const [advancedOpen, setAdvancedOpen] = useState(false)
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
    setEditingEnabled(rule.enabled !== false)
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
    setSnapMode(rule.snapMode)
    setFlash(rule.flash)
    setRestoreOnClose(rule.restoreOnClose)
    setTrigger(rule.trigger ?? "shown")
    setDelayMs(rule.delayMs ?? 0)
    setStealFocus(rule.stealFocus ?? true)
    setAdvancedOpen(
      hasAdvancedOverrides({
        trigger: rule.trigger ?? "shown",
        delayMs: rule.delayMs ?? 0,
        flash: rule.flash,
        stealFocus: rule.stealFocus ?? true,
      })
    )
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
        setSnapMode("soft")
        setFlash(true)
        setRestoreOnClose(true)
        setTrigger("shown")
        setDelayMs(0)
        setStealFocus(true)
        setAdvancedOpen(false)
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
    setEditingEnabled(true)
    setExeName("")
    setExePath(null)
    setCustomMeta(null)
    setPresetName(
      primaryMon?.activeLayoutName ||
        (presets[0]?.name ?? "Two-way horizontal")
    )
    setMonitorValue("auto")
    setTargetZoneValue("0")
    setSnapMode("soft")
    setFlash(true)
    setRestoreOnClose(true)
    setTrigger("shown")
    setDelayMs(0)
    setStealFocus(true)
    setAdvancedOpen(false)
    setDialogOpen(true)
  }

  const openSuggestedAppRuleDialog = (app: KnownAppDto) => {
    const winMatch = windows.find(
      (w) => w.exeName.toLowerCase() === app.exeName.toLowerCase()
    )
    const targetMon =
      (winMatch?.monitorKey
        ? monitors.find((m) => m.key === winMatch.monitorKey)
        : null) ??
      monitors.find((m) => m.isPrimary) ??
      monitors[0]

    setEditingOriginalExe(undefined)
    setEditingEnabled(true)
    setExeName(app.exeName)
    setExePath(app.exePath ?? winMatch?.exePath ?? null)
    setCustomMeta({
      exeName: app.exeName,
      appName: formatFriendlyAppName(app.exeName, app.appName),
      iconDataUrl: app.iconDataUrl ?? winMatch?.iconDataUrl ?? null,
    })
    setPresetName(
      targetMon?.activeLayoutName ||
        (presets[0]?.name ?? "Two-way horizontal")
    )
    setMonitorValue("auto")
    setTargetZoneValue(
      typeof winMatch?.snappedZoneIndex === "number"
        ? String(winMatch.snappedZoneIndex)
        : "0"
    )
    setSnapMode("soft")
    setFlash(true)
    setRestoreOnClose(true)
    setTrigger("shown")
    setDelayMs(0)
    setStealFocus(true)
    setAdvancedOpen(false)
    setDialogOpen(true)
  }

  const suggestedRunningApps = useMemo(() => {
    const configuredExes = new Set(rules.map((r) => r.exeName.toLowerCase()))
    return mergedKnownApps
      .filter((a) => a.isRunning && !configuredExes.has(a.exeName.toLowerCase()))
      .slice(0, 6)
  }, [mergedKnownApps, rules])

  const openEditRuleDialog = (rule: AppRuleItemDto) => {
    loadRuleIntoForm(rule)
    setDialogOpen(true)
  }

  const dialogHint =
    snapMode === "none"
      ? "Choose an app and the layout Latch should switch to when it opens."
      : snapMode === "forceBorderless"
        ? "Choose a game in Borderless Windowed, then click a zone. Exclusive fullscreen cannot be snapped. Elevated games need Latch as Admin."
        : "Choose an app, then click a zone on the display to place it."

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
        enabled: editingEnabled,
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
        forceSeconds: snapMode === "forceBorderless" ? 0 : null,
        snapMode,
        flash,
        restoreOnClose: presetName === "__keep__" ? false : restoreOnClose,
        trigger,
        delayMs,
        stealFocus,
        excludeExeNames: [],
      },
      editingOriginalExe
    )
    setDialogOpen(false)
    onClearDraftExe()
  }

  const handleToggleRuleEnabled = (rule: AppRuleItemDto, enabled: boolean) => {
    if ((rule.enabled !== false) === enabled) return
    onSaveRule({ ...rule, enabled })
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

        <div className="flex shrink-0 flex-wrap items-center justify-end gap-1.5">
          <Button size="xs" className="h-7 px-2.5" onClick={openBlankRuleDialog}>
            <PlusIcon data-icon="inline-start" />
            Add Rule
          </Button>
        </div>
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
            const zoneLabel = zoneTargetLabel(rule, highlightedZone)
            const modeLabel = snapModeLabel(rule.snapMode)
            const isEnabled = rule.enabled !== false
            const metaChips = [
              modeLabel,
              zoneLabel,
              monitorBadgeLabel,
              rule.restoreOnClose && rule.presetName ? "Restores" : null,
            ].filter((chip): chip is string => Boolean(chip))

            return (
              <div
                key={rule.exeName}
                onClick={() => openEditRuleDialog(rule)}
                onMouseEnter={() => setHoveredExe(rule.exeName)}
                className={cn(
                  "group/rule relative flex min-w-0 cursor-pointer items-center justify-between gap-4 overflow-hidden px-4 py-3 transition-colors",
                  !isEnabled && "opacity-60"
                )}
              >
                {isHovered ? (
                  <motion.div
                    layoutId="rules-list-hover"
                    transition={{ type: "spring", stiffness: 520, damping: 42 }}
                    className="pointer-events-none absolute inset-0 bg-foreground/[0.03]"
                  />
                ) : null}

                <div className="relative z-10 flex min-w-0 flex-1 items-center gap-3">
                  <AppIconBadge
                    iconDataUrl={iconUrl}
                    appName={displayAppName}
                    exeName={rule.exeName}
                    size="md"
                    active={knownMatch?.isRunning}
                  />

                  <div className="flex min-w-0 flex-col gap-1">
                    <div className="flex min-w-0 items-baseline gap-2 overflow-hidden">
                      <span className="min-w-0 truncate text-[13px] font-semibold text-foreground">
                        {displayAppName}
                      </span>
                      <span
                        className="min-w-0 max-w-[40%] shrink truncate font-mono text-[11px] text-muted-foreground/80"
                        title={rule.exeName}
                      >
                        {rule.exeName}
                      </span>
                      {!isEnabled ? (
                        <span className="shrink-0 rounded px-1 py-px text-[10px] font-medium tracking-wide text-muted-foreground uppercase">
                          Off
                        </span>
                      ) : null}
                    </div>

                    <div className="flex min-w-0 flex-wrap items-center gap-1.5">
                      <span className="truncate text-xs font-medium text-foreground/80">
                        {rule.presetName
                          ? rule.presetName
                          : "Keep active layout"}
                      </span>
                      {metaChips.map((chip) => (
                        <span
                          key={chip}
                          className={cn(
                            "inline-flex shrink-0 items-center rounded-md border px-1.5 py-0.5 text-[10px] font-medium",
                            chip.startsWith("Zone") ||
                              chip === "Pocket" ||
                              chip === "Left dock" ||
                              chip === "Right dock" ||
                              chip === "Auto zone"
                              ? "border-primary/25 bg-primary/10 text-primary"
                              : "border-border/70 bg-muted/40 text-muted-foreground"
                          )}
                        >
                          {chip}
                        </span>
                      ))}
                    </div>
                  </div>
                </div>

                <div
                  className="relative z-10 flex shrink-0 items-center gap-2"
                  onClick={(e) => e.stopPropagation()}
                >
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

                  <Switch
                    size="sm"
                    checked={isEnabled}
                    onCheckedChange={(checked) =>
                      handleToggleRuleEnabled(rule, checked)
                    }
                    aria-label={
                      isEnabled
                        ? `Disable rule for ${displayAppName}`
                        : `Enable rule for ${displayAppName}`
                    }
                  />

                  <div className="flex shrink-0 items-center gap-0.5">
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

      {suggestedRunningApps.length > 0 ? (
        <section className="flex flex-col gap-2 rounded-lg border border-dashed border-border/80 bg-muted/15 px-3.5 py-3">
          <div className="flex items-center justify-between gap-2">
            <span className="text-[11px] font-medium text-muted-foreground">
              Running now — click to create a launch rule
            </span>
          </div>
          <div className="flex flex-wrap items-center gap-1.5">
            {suggestedRunningApps.map((app) => (
              <button
                key={app.exeName}
                type="button"
                onClick={() => openSuggestedAppRuleDialog(app)}
                className="inline-flex max-w-[220px] items-center gap-2 rounded-md border border-border/80 bg-card px-2.5 py-1.5 text-xs font-medium text-foreground shadow-2xs transition-colors hover:border-primary/45 hover:bg-primary/[0.06] focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring/60"
              >
                <AppIconBadge
                  iconDataUrl={app.iconDataUrl}
                  appName={app.appName}
                  exeName={app.exeName}
                  size="xs"
                  active
                />
                <span className="truncate">{app.appName}</span>
                <PlusIcon className="size-3 shrink-0 text-primary" />
              </button>
            ))}
          </div>
        </section>
      ) : null}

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
        <DialogContent className="gap-0 overflow-hidden p-0 sm:max-w-[640px]">
          <DialogHeader className="gap-1 border-b border-border/60 px-5 py-4">
            <DialogTitle className="text-base font-semibold tracking-tight">
              {editingOriginalExe
                ? `Edit Launch Rule · ${selectedAppName}`
                : "New Launch Rule"}
            </DialogTitle>
            <DialogDescription className="text-xs text-muted-foreground">
              {dialogHint}
            </DialogDescription>
          </DialogHeader>

          <DialogBody className="-mr-0.5 flex max-h-[min(70vh,640px)] flex-col gap-3 overflow-y-auto px-5 py-4 pr-4">
            {/* App */}
            <section className="flex shrink-0 flex-col gap-1.5">
              <FieldLabel className="text-[11px] font-medium tracking-wide text-muted-foreground uppercase">
                Application
              </FieldLabel>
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
            </section>

            {/* Placement mode + progressive force hold */}
            <section className="flex shrink-0 flex-col gap-2">
              <FieldLabel className="text-[11px] font-medium tracking-wide text-muted-foreground uppercase">
                Placement
              </FieldLabel>
              <div
                role="radiogroup"
                aria-label="Window placement mode"
                className="grid grid-cols-1 gap-1.5 sm:grid-cols-3"
              >
                {SNAP_MODE_OPTIONS.map((option) => {
                  const selected = snapMode === option.value
                  return (
                    <button
                      key={option.value}
                      type="button"
                      role="radio"
                      aria-checked={selected}
                      onClick={() => setSnapMode(option.value)}
                      className={cn(
                        "flex flex-col gap-1 rounded-lg border px-2.5 py-2.5 text-left transition-colors outline-none focus-visible:ring-2 focus-visible:ring-ring/60",
                        selected
                          ? "border-primary/70 bg-primary/[0.1] shadow-xs"
                          : "border-border/80 bg-muted/15 hover:border-foreground/20 hover:bg-muted/35"
                      )}
                    >
                      <span
                        className={cn(
                          "inline-flex size-6 items-center justify-center rounded-md border",
                          selected
                            ? "border-primary/50 bg-primary/15 text-primary"
                            : "border-border/80 bg-background text-muted-foreground"
                        )}
                      >
                        {option.icon}
                      </span>
                      <span
                        className={cn(
                          "text-xs font-semibold",
                          selected ? "text-foreground" : "text-foreground/90"
                        )}
                      >
                        {option.label}
                      </span>
                      <span className="text-[10.5px] leading-snug text-muted-foreground">
                        {option.description}
                      </span>
                    </button>
                  )
                })}
              </div>

            </section>

            {/* Zone map + layout (layout strip collapses inside stage) */}
            <section className="flex shrink-0 flex-col gap-1.5">
              <FieldLabel className="text-[11px] font-medium tracking-wide text-muted-foreground uppercase">
                {snapMode === "none" ? "Display & layout" : "Zone & layout"}
              </FieldLabel>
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
                restoreOnClose={restoreOnClose}
                onRestoreOnCloseChange={setRestoreOnClose}
              />
            </section>

            {/* When it applies — collapsed by default */}
            <Collapsible
              open={advancedOpen}
              onOpenChange={setAdvancedOpen}
              className="shrink-0 overflow-hidden rounded-lg border border-border/80 bg-muted/10"
            >
              <CollapsibleTrigger className="group flex w-full items-center justify-between gap-2 px-3 py-2.5 text-left outline-none transition-colors hover:bg-muted/25 focus-visible:ring-2 focus-visible:ring-ring/60 focus-visible:ring-inset">
                <div className="min-w-0">
                  <p className="text-xs font-semibold text-foreground">
                    When it applies
                  </p>
                  <p className="truncate text-[11px] text-muted-foreground">
                    {advancedOpen
                      ? "Choose the trigger, optional wait, and extras"
                      : [
                          TRIGGER_OPTIONS.find((o) => o.value === trigger)
                            ?.label ?? "On launch",
                          delayMs === 0
                            ? "no wait"
                            : `wait ${delayMs / 1000}s`,
                          !flash ? "no flash" : null,
                          !stealFocus ? "stay in background" : null,
                        ]
                          .filter(Boolean)
                          .join(" · ")}
                  </p>
                </div>
                <ChevronDownIcon
                  className={cn(
                    "size-4 shrink-0 text-muted-foreground transition-transform duration-200",
                    advancedOpen && "rotate-180"
                  )}
                />
              </CollapsibleTrigger>

              <CollapsibleContent className="border-t border-border/70">
                <div className="flex flex-col gap-3 px-3 py-3">
                  <div
                    role="radiogroup"
                    aria-label="When this rule applies"
                    className="grid grid-cols-1 gap-1.5 sm:grid-cols-3"
                  >
                    {TRIGGER_OPTIONS.map((option) => {
                      const selected = trigger === option.value
                      return (
                        <button
                          key={option.value}
                          type="button"
                          role="radio"
                          aria-checked={selected}
                          onClick={() => setTrigger(option.value)}
                          className={cn(
                            "flex flex-col gap-0.5 rounded-lg border px-2.5 py-2 text-left transition-colors outline-none focus-visible:ring-2 focus-visible:ring-ring/60",
                            selected
                              ? "border-primary/70 bg-primary/[0.1] shadow-xs"
                              : "border-border/80 bg-background/50 hover:border-foreground/20 hover:bg-muted/35"
                          )}
                        >
                          <span className="text-xs font-semibold text-foreground">
                            {option.label}
                          </span>
                          <span className="text-[10.5px] leading-snug text-muted-foreground">
                            {option.description}
                          </span>
                        </button>
                      )
                    })}
                  </div>

                  <div className="flex flex-col gap-1.5 rounded-lg border border-border/70 bg-background/40 px-3 py-2.5 sm:flex-row sm:items-center sm:justify-between">
                    <div className="min-w-0">
                      <p className="text-xs font-medium text-foreground">
                        Then wait
                      </p>
                      <p className="text-[11px] text-muted-foreground">
                        Useful if the app finishes opening after the window appears
                      </p>
                    </div>
                    <ToggleGroup
                      variant="outline"
                      size="sm"
                      spacing={0}
                      value={[String(delayMs)]}
                      onValueChange={(vals) => {
                        if (vals[0] !== undefined) setDelayMs(Number(vals[0]))
                      }}
                      className="shrink-0 justify-start"
                    >
                      <ToggleGroupItem value="0" className="h-7 px-2.5 text-xs">
                        None
                      </ToggleGroupItem>
                      <ToggleGroupItem
                        value="500"
                        className="h-7 px-2.5 text-xs"
                      >
                        0.5s
                      </ToggleGroupItem>
                      <ToggleGroupItem
                        value="1500"
                        className="h-7 px-2.5 text-xs"
                      >
                        1.5s
                      </ToggleGroupItem>
                      <ToggleGroupItem
                        value="3000"
                        className="h-7 px-2.5 text-xs"
                      >
                        3s
                      </ToggleGroupItem>
                    </ToggleGroup>
                  </div>

                  <div className="overflow-hidden rounded-lg border border-border/70 bg-background/40">
                    <label
                      htmlFor="rule-flash-switch"
                      className="flex cursor-pointer items-center justify-between gap-3 px-3 py-2.5 transition-colors hover:bg-muted/30"
                    >
                      <div className="min-w-0">
                        <p className="text-xs font-medium text-foreground">
                          Flash zones
                        </p>
                        <p className="text-[11px] text-muted-foreground">
                          Briefly highlight zones when the rule fires
                        </p>
                      </div>
                      <Switch
                        id="rule-flash-switch"
                        size="sm"
                        checked={flash}
                        onCheckedChange={setFlash}
                      />
                    </label>
                    <label
                      htmlFor="rule-steal-focus-switch"
                      className="flex cursor-pointer items-center justify-between gap-3 border-t border-border/60 px-3 py-2.5 transition-colors hover:bg-muted/30"
                    >
                      <div className="min-w-0">
                        <p className="text-xs font-medium text-foreground">
                          Bring window forward
                        </p>
                        <p className="text-[11px] text-muted-foreground">
                          Focus the matched window after placing it
                        </p>
                      </div>
                      <Switch
                        id="rule-steal-focus-switch"
                        size="sm"
                        checked={stealFocus}
                        onCheckedChange={setStealFocus}
                      />
                    </label>
                  </div>
                </div>
              </CollapsibleContent>
            </Collapsible>
          </DialogBody>

          <DialogFooter className="border-t border-border/60 px-5 py-3">
            <Button
              onClick={handleSubmit}
              disabled={!normalizeExeFilename(exeName)}
              className="min-w-[140px]"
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
