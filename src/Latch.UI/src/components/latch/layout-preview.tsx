import { useEffect, useMemo, useRef, useState } from "react"
import {
  ChevronDownIcon,
  Gamepad2Icon,
  LayersIcon,
  SparklesIcon,
} from "lucide-react"
import { motion } from "motion/react"
import { AppIconBadge } from "@/components/latch/app-icon"
import { Switch } from "@/components/ui/switch"
import type {
  MonitorDto,
  PresetBoxDto,
  PresetItemDto,
  SnapMode,
} from "@/lib/bridge"
import { cn } from "@/lib/utils"

export function sortMonitorsSpatially(monitors: MonitorDto[]): MonitorDto[] {
  if (monitors.length <= 1) return monitors
  return [...monitors].sort((a, b) => {
    const ax = a.x ?? (a.isPrimary ? 0 : 10000)
    const bx = b.x ?? (b.isPrimary ? 0 : 10000)
    if (ax !== bx) return ax - bx
    return (a.y ?? 0) - (b.y ?? 0)
  })
}

export function monitorBoundsSize(monitor: MonitorDto): {
  width: number
  height: number
} {
  return {
    width: Math.max(1, monitor.boundsWidth ?? monitor.width),
    height: Math.max(1, monitor.boundsHeight ?? monitor.height),
  }
}

export interface MonitorPlacement {
  key: string
  left: number
  top: number
  width: number
  height: number
}

export interface DesktopArrangement {
  canvasWidth: number
  canvasHeight: number
  placements: MonitorPlacement[]
}

/** Fit all monitors into a box using real desktop origins — like Windows Display Settings. */
export function arrangeMonitorsLikeWindows(
  monitors: MonitorDto[],
  maxWidth: number,
  maxHeight: number
): DesktopArrangement {
  if (monitors.length === 0) {
    return { canvasWidth: 0, canvasHeight: 0, placements: [] }
  }

  const rects = monitors.map((m) => {
    const size = monitorBoundsSize(m)
    return {
      key: m.key,
      x: m.x ?? (m.isPrimary ? 0 : 0),
      y: m.y ?? 0,
      w: size.width,
      h: size.height,
    }
  })

  const minX = Math.min(...rects.map((r) => r.x))
  const minY = Math.min(...rects.map((r) => r.y))
  const maxX = Math.max(...rects.map((r) => r.x + r.w))
  const maxY = Math.max(...rects.map((r) => r.y + r.h))
  const worldW = Math.max(1, maxX - minX)
  const worldH = Math.max(1, maxY - minY)

  const scale = Math.min(
    Math.max(40, maxWidth) / worldW,
    Math.max(40, maxHeight) / worldH
  )

  return {
    canvasWidth: Math.max(1, Math.round(worldW * scale)),
    canvasHeight: Math.max(1, Math.round(worldH * scale)),
    placements: rects.map((r) => ({
      key: r.key,
      left: Math.round((r.x - minX) * scale),
      top: Math.round((r.y - minY) * scale),
      width: Math.max(24, Math.round(r.w * scale)),
      height: Math.max(18, Math.round(r.h * scale)),
    })),
  }
}

export function clampDisplayAspect(
  width: number,
  height: number,
  min = 1.25,
  max = 3.6
): number {
  return Math.min(Math.max(width / Math.max(1, height), min), max)
}

export function monitorZonesToBoxes(monitor: MonitorDto): PresetBoxDto[] {
  const totalW = Math.max(1, monitor.width)
  const totalH = Math.max(1, monitor.height)
  if (monitor.zones.length === 0) {
    return [{ x: 0, y: 0, width: 100, height: 100 }]
  }

  return monitor.zones.map((z) => ({
    x: (z.x / totalW) * 100,
    y: (z.y / totalH) * 100,
    width: (z.width / totalW) * 100,
    height: (z.height / totalH) * 100,
  }))
}

interface LayoutMiniThumbnailProps {
  boxes: PresetBoxDto[]
  isActive?: boolean
  highlightedZoneIndex?: number | null
  highlightAll?: boolean
  aspectRatio?: number
  size?: "sm" | "md"
  dashed?: boolean
  className?: string
}

export function LayoutMiniThumbnail({
  boxes,
  isActive = false,
  highlightedZoneIndex = null,
  highlightAll = false,
  aspectRatio,
  size = "sm",
  dashed = false,
  className,
}: LayoutMiniThumbnailProps) {
  const heightPx = size === "md" ? 24 : 20
  const computedWidth = aspectRatio
    ? Math.round(heightPx * Math.min(Math.max(aspectRatio, 1.35), 2.55))
    : size === "md"
      ? 40
      : 32

  return (
    <div
      aria-hidden="true"
      style={{ width: `${computedWidth}px`, height: `${heightPx}px` }}
      className={cn(
        "relative shrink-0 overflow-hidden rounded-[3px] border bg-background",
        dashed ? "border-dashed border-border" : "border-border/80",
        isActive && "border-primary/60",
        className
      )}
    >
      {boxes.map((box, idx) => {
        const isTargetZone = highlightedZoneIndex === idx
        let fillClass =
          "bg-foreground/20 group-hover/preset:bg-foreground/35"

        if (highlightedZoneIndex !== null) {
          fillClass = isTargetZone ? "bg-primary" : "bg-foreground/14"
        } else if (highlightAll) {
          fillClass = "bg-primary/45"
        } else if (isActive) {
          fillClass = "bg-primary/65"
        }

        return (
          <div
            key={idx}
            style={{
              left: `${box.x}%`,
              top: `${box.y}%`,
              width: `${box.width}%`,
              height: `${box.height}%`,
            }}
            className="absolute p-[1px]"
          >
            <div
              className={cn(
                "size-full rounded-[1.5px] transition-colors",
                fillClass
              )}
            />
          </div>
        )
      })}
    </div>
  )
}

interface RuleDisplayStageProps {
  monitors: MonitorDto[]
  monitorValue: string
  onMonitorValueChange: (value: string) => void
  presets: PresetItemDto[]
  presetName: string
  onPresetNameChange: (value: string) => void
  snapMode: SnapMode
  targetZoneValue: string
  onTargetZoneChange: (value: string) => void
  selectedAppName: string
  selectedAppIconUrl?: string | null
  selectedExeName: string
  restoreOnClose?: boolean
  onRestoreOnCloseChange?: (value: boolean) => void
}

export function RuleDisplayStage({
  monitors,
  monitorValue,
  onMonitorValueChange,
  presets,
  presetName,
  onPresetNameChange,
  snapMode,
  targetZoneValue,
  onTargetZoneChange,
  selectedAppName,
  selectedAppIconUrl,
  selectedExeName,
  restoreOnClose = true,
  onRestoreOnCloseChange,
}: RuleDisplayStageProps) {
  const stageWellRef = useRef<HTMLDivElement | null>(null)
  const [wellWidth, setWellWidth] = useState<number>(420)
  const [viewportHeight, setViewportHeight] = useState<number>(() =>
    typeof window !== "undefined" ? window.innerHeight : 740
  )
  const [layoutPickerOpen, setLayoutPickerOpen] = useState(false)

  useEffect(() => {
    const el = stageWellRef.current
    const ro =
      el && typeof ResizeObserver !== "undefined"
        ? new ResizeObserver((entries) => {
            const entry = entries[0]
            if (entry) {
              setWellWidth(Math.max(220, Math.floor(entry.contentRect.width)))
            }
          })
        : null

    if (ro && el) {
      ro.observe(el)
    }

    const handleResize = () => {
      setViewportHeight(window.innerHeight)
    }

    window.addEventListener("resize", handleResize)
    return () => {
      ro?.disconnect()
      window.removeEventListener("resize", handleResize)
    }
  }, [])

  const orderedMonitors = useMemo(
    () => sortMonitorsSpatially(monitors),
    [monitors]
  )

  const previewMonitor = useMemo(() => {
    if (monitorValue !== "auto") {
      const explicit = orderedMonitors.find((m) => m.key === monitorValue)
      if (explicit) return explicit
    }
    return (
      orderedMonitors.find((m) => m.isPrimary) ??
      orderedMonitors[0] ?? {
        key: "\\\\.\\DISPLAY1",
        label: "Primary Display",
        deviceName: "\\\\.\\DISPLAY1",
        isPrimary: true,
        width: 2560,
        height: 1440,
        activeLayoutName: "Two-way horizontal",
        zones: [
          { index: 0, x: 0, y: 0, width: 1280, height: 1440, aspect: "8:9" },
          {
            index: 1,
            x: 1280,
            y: 0,
            width: 1280,
            height: 1440,
            aspect: "8:9",
          },
        ],
      }
    )
  }, [monitorValue, orderedMonitors])

  const keepLayoutBoxes = useMemo(
    () => monitorZonesToBoxes(previewMonitor),
    [previewMonitor]
  )

  const selectedPreset = useMemo(() => {
    if (presetName === "__keep__") return null
    return (
      presets.find(
        (p) => p.name.toLowerCase() === presetName.toLowerCase()
      ) ?? null
    )
  }, [presetName, presets])

  const stageBoxes = useMemo(() => {
    if (selectedPreset && selectedPreset.boxes.length > 0) {
      return selectedPreset.boxes
    }
    return keepLayoutBoxes
  }, [selectedPreset, keepLayoutBoxes])

  const aspect = clampDisplayAspect(
    previewMonitor.width,
    previewMonitor.height,
    1.35,
    3.3
  )

  const bezelSize = useMemo(() => {
    const desiredHeight = Math.min(
      156,
      Math.max(108, Math.round(viewportHeight * 0.185))
    )
    const maxAllowedWidth = Math.max(200, wellWidth - 24)
    const idealWidth = desiredHeight * aspect
    const fittedWidth = Math.min(maxAllowedWidth, idealWidth)
    const fittedHeight = Math.max(92, Math.round(fittedWidth / aspect))
    return {
      width: Math.round(fittedWidth),
      height: fittedHeight,
    }
  }, [aspect, viewportHeight, wellWidth])

  const parsedTargetZone =
    targetZoneValue === "auto" ? null : Number(targetZoneValue)
  const effectiveTargetZone =
    parsedTargetZone !== null &&
    !Number.isNaN(parsedTargetZone) &&
    parsedTargetZone >= 0 &&
    parsedTargetZone < stageBoxes.length
      ? parsedTargetZone
      : null

  const isLayoutOnly = snapMode === "none"
  const displayTargetSummary =
    monitorValue === "auto"
      ? orderedMonitors.length > 1
        ? "app’s active display"
        : previewMonitor.isPrimary
          ? "Primary Display"
          : previewMonitor.label
      : previewMonitor.isPrimary
        ? "Primary Display"
        : previewMonitor.label

  const appDisplayLabel = selectedExeName.trim()
    ? selectedAppName
    : "Selected app"

  return (
    <div className="shrink-0 overflow-hidden rounded-lg border border-border/85 bg-card/45">
      {/* Top Bar: Spatial Display Switcher + Auto/Pin Zone Indicator */}
      <div className="flex flex-wrap items-center justify-between gap-2 border-b border-border/75 bg-card/75 px-3 py-1.5">
        <div className="flex min-w-0 items-center gap-2">
          {orderedMonitors.length > 1 ? (
            <div
              role="tablist"
              aria-label="Target display"
              className="inline-flex flex-wrap items-center gap-0.5 rounded-md border bg-muted/50 p-0.5"
            >
              <button
                type="button"
                role="tab"
                aria-selected={monitorValue === "auto"}
                onClick={() => onMonitorValueChange("auto")}
                title="Run rule on whichever display the app opens on"
                className={cn(
                  "inline-flex h-6 items-center gap-1 rounded-[5px] px-2 text-[11px] font-medium transition-colors outline-none focus-visible:ring-2 focus-visible:ring-ring/60",
                  monitorValue === "auto"
                    ? "border border-border/80 bg-background text-foreground shadow-2xs"
                    : "text-muted-foreground hover:text-foreground"
                )}
              >
                <SparklesIcon className="size-3 text-primary" />
                <span>Auto Display</span>
              </button>

              {orderedMonitors.map((m, idx) => {
                const isSelected = monitorValue === m.key
                const mAspect = clampDisplayAspect(m.width, m.height, 1.3, 2.6)
                return (
                  <button
                    key={m.key}
                    type="button"
                    role="tab"
                    aria-selected={isSelected}
                    onClick={() => onMonitorValueChange(m.key)}
                    className={cn(
                      "inline-flex h-6 items-center gap-1.5 rounded-[5px] px-2 text-[11px] font-medium transition-colors outline-none focus-visible:ring-2 focus-visible:ring-ring/60",
                      isSelected
                        ? "border border-border/80 bg-background text-foreground shadow-2xs"
                        : "text-muted-foreground hover:text-foreground"
                    )}
                  >
                    <span
                      aria-hidden="true"
                      style={{ width: `${Math.round(9 * mAspect)}px` }}
                      className={cn(
                        "inline-block h-2.5 shrink-0 rounded-[2px] border",
                        isSelected
                          ? "border-primary bg-primary/20"
                          : "border-muted-foreground/50 bg-muted"
                      )}
                    />
                    <span>{m.isPrimary ? "Primary" : `Display ${idx + 1}`}</span>
                    <span className="hidden font-mono text-[10px] text-muted-foreground tabular-nums sm:inline">
                      {m.width}×{m.height}
                    </span>
                  </button>
                )
              })}
            </div>
          ) : (
            <div className="flex min-w-0 items-center gap-1.5">
              <span
                aria-hidden="true"
                className="size-1.5 shrink-0 rounded-full bg-primary"
              />
              <span className="text-xs font-semibold text-foreground">
                {previewMonitor.isPrimary
                  ? "Primary Display"
                  : previewMonitor.label}
              </span>
              <span className="font-mono text-[11px] text-muted-foreground tabular-nums">
                {previewMonitor.width}×{previewMonitor.height}
              </span>
            </div>
          )}
        </div>

        {/* Zone Placement Mode Pill */}
        {!isLayoutOnly ? (
          <div className="flex flex-wrap items-center gap-1">
            <button
              type="button"
              onClick={() =>
                onTargetZoneChange(
                  effectiveTargetZone === null ? "0" : "auto"
                )
              }
              title={
                effectiveTargetZone === null
                  ? "Auto snaps into whichever zone the window appears over (click to pin Zone 1)"
                  : "Switch back to automatic cursor/window zone detection"
              }
              className={cn(
                "inline-flex h-6 items-center gap-1 rounded-md border px-2 text-[11px] font-medium transition-colors outline-none focus-visible:ring-2 focus-visible:ring-ring/60",
                effectiveTargetZone === null
                  ? "border-primary/45 bg-primary/12 text-primary"
                  : "border-border/80 bg-background text-muted-foreground hover:bg-muted/60 hover:text-foreground"
              )}
            >
              <span>Auto Zone</span>
            </button>

            {effectiveTargetZone !== null ? (
              <span className="inline-flex h-6 items-center rounded-md border border-primary/40 bg-primary/12 px-2 font-mono text-[11px] font-semibold text-primary tabular-nums">
                Zone {effectiveTargetZone + 1}
              </span>
            ) : null}
          </div>
        ) : (
          <span className="inline-flex h-6 items-center gap-1 rounded-md border border-border/80 bg-muted/40 px-2 text-[11px] font-medium text-muted-foreground">
            <LayersIcon className="size-3" />
            Layout switch only
          </span>
        )}
      </div>

      {/* Layout picker — placed ABOVE the interactive zone diagram so choosing a layout immediately updates the zones below */}
      <div className="@container/rule-presets border-b border-border/75 bg-card/80">
        <button
          type="button"
          onClick={() => setLayoutPickerOpen((open) => !open)}
          aria-expanded={layoutPickerOpen}
          className="flex w-full items-center gap-2 px-3 py-2 text-left outline-none transition-colors hover:bg-muted/30 focus-visible:ring-2 focus-visible:ring-ring/60 focus-visible:ring-inset"
        >
          <LayoutMiniThumbnail
            boxes={
              presetName === "__keep__"
                ? keepLayoutBoxes
                : (selectedPreset?.boxes ?? keepLayoutBoxes)
            }
            isActive
            dashed={presetName === "__keep__"}
          />
          <div className="min-w-0 flex-1">
            <p className="text-[10.5px] font-medium tracking-wide text-muted-foreground uppercase">
              Layout when opened
            </p>
            <p className="truncate text-xs font-semibold text-primary">
              {presetName === "__keep__"
                ? `Keep current · ${previewMonitor.activeLayoutName}`
                : presetName}
            </p>
          </div>
          <span className="inline-flex items-center gap-1 text-[11px] font-medium text-muted-foreground">
            {layoutPickerOpen ? "Done" : "Change"}
            <ChevronDownIcon
              className={cn(
                "size-3.5 transition-transform duration-200",
                layoutPickerOpen && "rotate-180"
              )}
            />
          </span>
        </button>

        {layoutPickerOpen ? (
          <div className="grid max-h-[104px] grid-cols-2 gap-1.5 overflow-y-auto overscroll-contain border-t border-border/60 px-3 py-2 pr-2.5 [scrollbar-width:thin] @[640px]/rule-presets:grid-cols-3">
            <button
              type="button"
              onClick={() => {
                onPresetNameChange("__keep__")
                setLayoutPickerOpen(false)
              }}
              title={`Keep active layout (${previewMonitor.activeLayoutName})`}
              className={cn(
                "group/preset flex items-center gap-2 rounded-md border px-2 py-1.5 text-left transition-colors outline-none focus-visible:ring-2 focus-visible:ring-ring/60",
                presetName === "__keep__"
                  ? "border-primary/75 bg-primary/[0.09] text-foreground"
                  : "border-border/80 bg-muted/25 text-muted-foreground hover:border-foreground/20 hover:bg-muted/55 hover:text-foreground"
              )}
            >
              <LayoutMiniThumbnail
                boxes={keepLayoutBoxes}
                isActive={presetName === "__keep__"}
                dashed
              />
              <span className="truncate text-xs font-medium">
                Keep current layout
              </span>
            </button>

            {presets.map((preset) => {
              const isSelected =
                presetName !== "__keep__" &&
                preset.name.toLowerCase() === presetName.toLowerCase()

              return (
                <button
                  key={preset.name}
                  type="button"
                  onClick={() => {
                    onPresetNameChange(preset.name)
                    if (
                      targetZoneValue !== "auto" &&
                      Number(targetZoneValue) >= preset.zoneCount
                    ) {
                      onTargetZoneChange(
                        String(Math.max(0, preset.zoneCount - 1))
                      )
                    }
                    setLayoutPickerOpen(false)
                  }}
                  title={`${preset.name} (${preset.zoneCount} zones)`}
                  className={cn(
                    "group/preset flex items-center gap-2 rounded-md border px-2 py-1.5 text-left transition-colors outline-none focus-visible:ring-2 focus-visible:ring-ring/60",
                    isSelected
                      ? "border-primary/75 bg-primary/[0.09] text-foreground"
                      : "border-border/80 bg-muted/25 text-muted-foreground hover:border-foreground/20 hover:bg-muted/55 hover:text-foreground"
                  )}
                >
                  <LayoutMiniThumbnail
                    boxes={preset.boxes}
                    isActive={isSelected}
                  />
                  <span className="truncate text-xs font-medium">
                    {preset.name}
                  </span>
                </button>
              )
            })}
          </div>
        ) : null}
      </div>

      {/* Interactive Aspect-Preserving Fluid Display Bezel & Clickable Zone Map */}
      <div
        ref={stageWellRef}
        className="stage-dot-grid relative flex w-full flex-col items-center justify-center bg-muted/15 px-3.5 py-2.5"
      >
        <div
          style={{
            width: `${bezelSize.width}px`,
            height: `${bezelSize.height}px`,
          }}
          className="relative rounded-[10px] border border-foreground/15 bg-muted/45 p-1.5 shadow-sm dark:bg-card/90"
        >
          <div className="relative size-full overflow-hidden rounded-[6px] border border-border/80 bg-background/95">
            {stageBoxes.map((box, idx) => {
              const isTarget = !isLayoutOnly && effectiveTargetZone === idx
              const isAutoMode = !isLayoutOnly && effectiveTargetZone === null
              const zonePxW = Math.round(
                (box.width / 100) * previewMonitor.width
              )
              const zonePxH = Math.round(
                (box.height / 100) * previewMonitor.height
              )
              const showPixelDims = box.width >= 24 && box.height >= 36

              return (
                <button
                  key={idx}
                  type="button"
                  disabled={isLayoutOnly}
                  onClick={() => {
                    if (isLayoutOnly) return
                    onTargetZoneChange(String(idx))
                  }}
                  style={{
                    left: `${box.x}%`,
                    top: `${box.y}%`,
                    width: `${box.width}%`,
                    height: `${box.height}%`,
                  }}
                  aria-pressed={isTarget}
                  aria-label={`Select Zone ${idx + 1} (${zonePxW} by ${zonePxH})`}
                  className={cn(
                    "group/rzone absolute p-[2.5px] text-left outline-none",
                    isLayoutOnly ? "cursor-default" : "cursor-pointer"
                  )}
                >
                  <div
                    className={cn(
                      "relative flex size-full flex-col justify-between overflow-hidden rounded-[5px] border p-1.5 transition-all duration-150",
                      isLayoutOnly
                        ? "border-primary/35 bg-primary/[0.06]"
                        : isTarget
                          ? "border-primary bg-primary/[0.14] ring-1 ring-primary/40"
                          : isAutoMode
                            ? "border-dashed border-primary/35 bg-primary/[0.04] group-hover/rzone:border-solid group-hover/rzone:border-primary/75 group-hover/rzone:bg-primary/[0.1]"
                            : "border-border/90 bg-muted/30 group-hover/rzone:border-primary/70 group-hover/rzone:bg-primary/[0.08] group-focus-visible/rzone:border-primary group-focus-visible/rzone:ring-2 group-focus-visible/rzone:ring-ring/50"
                    )}
                  >
                    <div className="flex items-start justify-between gap-1">
                      <span
                        className={cn(
                          "inline-flex size-4.5 shrink-0 items-center justify-center rounded-[4px] border font-mono text-[10px] font-semibold tabular-nums transition-colors",
                          isTarget
                            ? "border-primary bg-primary text-primary-foreground"
                            : isLayoutOnly
                              ? "border-primary/40 bg-primary/15 text-primary"
                              : "border-border bg-card text-foreground/85 group-hover/rzone:border-primary group-hover/rzone:bg-primary group-hover/rzone:text-primary-foreground"
                        )}
                      >
                        {idx + 1}
                      </span>

                      {showPixelDims ? (
                        <span className="truncate font-mono text-[9px] text-muted-foreground/80 tabular-nums">
                          {zonePxW}×{zonePxH}
                        </span>
                      ) : null}
                    </div>

                    {isTarget && bezelSize.height >= 108 ? (
                      <motion.div
                        layoutId="rule-stage-target-app"
                        transition={{
                          type: "spring",
                          stiffness: 500,
                          damping: 36,
                        }}
                        className="my-auto flex max-w-full items-center gap-1.5 self-start rounded-[5px] border border-primary/45 bg-background/95 px-1.5 py-1 shadow-xs"
                      >
                        <AppIconBadge
                          iconDataUrl={selectedAppIconUrl}
                          appName={appDisplayLabel}
                          exeName={selectedExeName}
                          size="xs"
                          active
                        />
                        <span className="truncate text-[11px] font-semibold text-foreground">
                          {appDisplayLabel}
                        </span>
                        {snapMode === "forceBorderless" ? (
                          <Gamepad2Icon className="size-3 shrink-0 text-primary" />
                        ) : null}
                      </motion.div>
                    ) : null}

                    <div className="flex min-h-3.5 items-end justify-between">
                      {!isLayoutOnly ? (
                        <span
                          className={cn(
                            "truncate text-[9.5px] font-medium transition-opacity",
                            isTarget
                              ? "text-primary opacity-100"
                              : "text-primary opacity-0 group-hover/rzone:opacity-100"
                          )}
                        >
                          {isTarget
                            ? snapMode === "forceBorderless"
                              ? "Borderless target"
                              : "Target zone"
                            : `Pin Zone ${idx + 1}`}
                        </span>
                      ) : null}
                    </div>
                  </div>
                </button>
              )
            })}
          </div>
        </div>

        <div
          aria-hidden="true"
          className="mt-1.5 h-[2.5px] w-12 rounded-full bg-foreground/12"
        />

        <p className="mt-1.5 text-center text-[11px] text-muted-foreground">
          {isLayoutOnly ? (
            <>
              Switches{" "}
              <span className="font-medium text-foreground">
                {displayTargetSummary}
              </span>{" "}
              to{" "}
              <span className="font-medium text-foreground">
                {presetName === "__keep__"
                  ? previewMonitor.activeLayoutName
                  : presetName}
              </span>{" "}
              without moving{" "}
              <span className="font-medium text-foreground">
                {appDisplayLabel}
              </span>
            </>
          ) : (
            <>
              Places{" "}
              <span className="font-medium text-foreground">
                {appDisplayLabel}
              </span>{" "}
              into{" "}
              <span className="font-medium text-primary">
                {effectiveTargetZone === null
                  ? "Auto Zone"
                  : `Zone ${effectiveTargetZone + 1}`}
              </span>{" "}
              on{" "}
              <span className="font-medium text-foreground">
                {displayTargetSummary}
              </span>
              {presetName === "__keep__" ? (
                <> (keeping active layout)</>
              ) : (
                <>
                  {" "}
                  using{" "}
                  <span className="font-medium text-foreground">
                    {presetName}
                  </span>
                </>
              )}
            </>
          )}
        </p>
      </div>

      {onRestoreOnCloseChange ? (
        <label
          htmlFor="rule-restore-switch"
          className={cn(
            "flex items-center justify-between gap-3 border-t border-border/75 bg-card/80 px-3 py-2 transition-colors",
            presetName === "__keep__"
              ? "cursor-not-allowed opacity-55"
              : "cursor-pointer hover:bg-muted/25"
          )}
        >
          <div className="min-w-0">
            <p className="text-xs font-medium text-foreground">
              Restore layout on exit
            </p>
            <p className="truncate text-[11px] text-muted-foreground">
              {presetName === "__keep__"
                ? "Select a layout above to restore on close"
                : "Switch back when this app closes"}
            </p>
          </div>
          <Switch
            id="rule-restore-switch"
            size="sm"
            disabled={presetName === "__keep__"}
            checked={presetName !== "__keep__" && restoreOnClose}
            onCheckedChange={onRestoreOnCloseChange}
          />
        </label>
      ) : null}
    </div>
  )
}
