import { useEffect, useMemo, useRef, useState, type ReactNode } from "react"
import { EyeIcon, LayoutGridIcon, PinIcon, Undo2Icon } from "lucide-react"
import { AppIconBadge } from "@/components/latch/app-icon"
import {
  clampDisplayAspect,
  sortMonitorsSpatially,
} from "@/components/latch/layout-preview"
import { Button } from "@/components/ui/button"
import { Kbd, KbdGroup } from "@/components/ui/kbd"
import {
  Popover,
  PopoverContent,
  PopoverDescription,
  PopoverHeader,
  PopoverTitle,
  PopoverTrigger,
} from "@/components/ui/popover"
import {
  Tooltip,
  TooltipContent,
  TooltipTrigger,
} from "@/components/ui/tooltip"
import {
  sendCommand,
  type MonitorDto,
  type OpenWindowDto,
  type ZoneDto,
} from "@/lib/bridge"
import { cn } from "@/lib/utils"

interface MonitorStudioProps {
  monitors: MonitorDto[]
  selectedMonitor: MonitorDto
  windows: OpenWindowDto[]
  highlightedZoneIndex: number | null
  previewPresetName?: string | null
  previewZones?: ZoneDto[] | null
  onSelectMonitor: (key: string) => void
  onSnapWindowToZone: (hwnd: string, zoneIndex: number) => void
  onUnlatchWindow?: (hwnd: string) => void
  onHoverZone: (zoneIndex: number | null) => void
  onFlash: () => void
  onEditZones: () => void
  layoutRibbon?: ReactNode
}

type ZoneAppRowDensity = "comfortable" | "compact" | "dense"

interface ZoneAppRowFit {
  visible: number
  density: ZoneAppRowDensity
}

const ZONE_APP_ROW_MAX = 6

const ZONE_APP_ROW_DENSITY: Record<
  ZoneAppRowDensity,
  {
    row: number
    gap: number
    more: number
    icon: "md" | "sm" | "xs"
    listClass: string
    rowClass: string
    moreClass: string
  }
> = {
  comfortable: {
    row: 40,
    gap: 8,
    more: 14,
    icon: "md",
    listClass: "flex flex-col gap-2",
    rowClass:
      "flex max-w-full items-center gap-2.5 rounded-lg border border-border/80 bg-background/95 px-2.5 py-2 text-[12.5px] leading-tight text-foreground shadow-xs",
    moreClass: "px-1 text-[10px] text-muted-foreground",
  },
  compact: {
    row: 30,
    gap: 6,
    more: 14,
    icon: "sm",
    listClass: "flex flex-col gap-1.5",
    rowClass:
      "flex max-w-full items-center gap-2 rounded-md border border-border/80 bg-background/95 px-2 py-1.5 text-[11.5px] leading-tight text-foreground shadow-xs",
    moreClass: "px-1 text-[10px] text-muted-foreground",
  },
  dense: {
    row: 24,
    gap: 4,
    more: 12,
    icon: "xs",
    listClass: "flex flex-col gap-1",
    rowClass:
      "flex max-w-full items-center gap-1.5 rounded-[5px] border border-border/80 bg-background/95 px-1.5 py-1 text-[11px] leading-tight text-foreground shadow-xs",
    moreClass: "px-0.5 text-[9.5px] text-muted-foreground",
  },
}

/** Pack as many app rows as fit; prefer larger rows, shrink only when it gains more apps. */
function fitZoneAppRows(
  availableHeight: number,
  occupantCount: number
): ZoneAppRowFit {
  if (occupantCount <= 0 || availableHeight < 18) {
    return { visible: 0, density: "comfortable" }
  }

  const densities: ZoneAppRowDensity[] = ["comfortable", "compact", "dense"]
  let best: ZoneAppRowFit = { visible: 0, density: "comfortable" }

  for (const density of densities) {
    const spec = ZONE_APP_ROW_DENSITY[density]
    const maxTry = Math.min(occupantCount, ZONE_APP_ROW_MAX)
    for (let n = maxTry; n >= 1; n -= 1) {
      const needMore = n < occupantCount
      const height =
        n * spec.row +
        Math.max(0, n - 1) * spec.gap +
        (needMore ? spec.gap + spec.more : 0)
      if (height <= availableHeight) {
        if (n > best.visible) {
          best = { visible: n, density }
        }
        break
      }
    }
  }

  if (best.visible === 0) {
    return { visible: 1, density: "dense" }
  }

  return best
}

function zoneAppListAvailableHeight(
  bezelHeight: number,
  zoneHeightPct: number
): number {
  const zoneOuter = (bezelHeight * zoneHeightPct) / 100
  // button p-[3px] + card p-2 + header row + footer row
  const chrome = 6 + 16 + 22 + 18
  return Math.max(0, Math.floor(zoneOuter - chrome))
}

export function MonitorStudio({
  monitors,
  selectedMonitor,
  windows,
  highlightedZoneIndex,
  previewPresetName = null,
  previewZones = null,
  onSelectMonitor,
  onSnapWindowToZone,
  onUnlatchWindow,
  onHoverZone,
  onFlash,
  onEditZones,
  layoutRibbon,
}: MonitorStudioProps) {
  const [zonePickerIndex, setZonePickerIndex] = useState<number | null>(null)
  const aspect = clampDisplayAspect(
    selectedMonitor.width,
    selectedMonitor.height
  )

  const stageWellRef = useRef<HTMLDivElement | null>(null)
  const [wellWidth, setWellWidth] = useState<number>(() =>
    typeof window !== "undefined" ? Math.max(320, window.innerWidth - 48) : 960
  )
  const [viewportHeight, setViewportHeight] = useState<number>(() =>
    typeof window !== "undefined" ? window.innerHeight : 740
  )

  useEffect(() => {
    const el = stageWellRef.current
    const ro =
      el && typeof ResizeObserver !== "undefined"
        ? new ResizeObserver((entries) => {
            const entry = entries[0]
            if (entry) {
              setWellWidth(Math.max(240, Math.floor(entry.contentRect.width)))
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

  // Fluidly scale stage height with window height AND fit within available container width without distorting aspect ratio
  const bezelSize = useMemo(() => {
    const desiredHeight = Math.min(
      320,
      Math.max(148, Math.round(viewportHeight * 0.28))
    )
    const maxAllowedWidth = Math.max(220, wellWidth - 32)
    const idealWidth = desiredHeight * aspect
    const fittedWidth = Math.min(maxAllowedWidth, idealWidth)
    const fittedHeight = Math.max(132, Math.round(fittedWidth / aspect))
    return {
      width: Math.round(fittedWidth),
      height: fittedHeight,
    }
  }, [aspect, viewportHeight, wellWidth])

  const orderedMonitors = useMemo(
    () => sortMonitorsSpatially(monitors),
    [monitors]
  )

  const windowsByZone = useMemo(() => {
    const map = new Map<number, OpenWindowDto[]>()
    for (const w of windows) {
      if (
        w.monitorKey === selectedMonitor.key &&
        typeof w.snappedZoneIndex === "number"
      ) {
        const bucket = map.get(w.snappedZoneIndex)
        if (bucket) {
          bucket.push(w)
        } else {
          map.set(w.snappedZoneIndex, [w])
        }
      }
    }
    return map
  }, [windows, selectedMonitor.key])

  const isPreviewing = Boolean(
    previewPresetName && previewZones && previewZones.length > 0
  )
  const displayedZones =
    isPreviewing && previewZones ? previewZones : selectedMonitor.zones

  const pickerWindows = useMemo(() => {
    const onMonitor = windows.filter((w) => w.monitorKey === selectedMonitor.key)
    const elsewhere = windows.filter((w) => w.monitorKey !== selectedMonitor.key)
    return [...onMonitor, ...elsewhere]
  }, [windows, selectedMonitor.key])

  const handleUnlatch = (hwnd: string) => {
    if (onUnlatchWindow) {
      onUnlatchWindow(hwnd)
    } else {
      sendCommand({ type: "unlatchWindow", hwnd })
    }
  }

  return (
    <section
      aria-label="Display stage"
      className="flex shrink-0 flex-col bg-card/35"
    >
      {/* Unified Stage Header: Monitor switcher | Primary Display + layout | Actions */}
      <div className="border-b bg-card/65">
        <div className="mx-auto flex w-full max-w-[1680px] flex-wrap items-center justify-between gap-x-3 gap-y-2 px-4 py-2 sm:px-5">
          <div className="flex min-w-0 flex-1 items-center gap-2.5">
            {orderedMonitors.length > 1 ? (
              <div
                role="tablist"
                aria-label="Displays"
                className="inline-flex max-w-full items-center gap-1 overflow-x-auto rounded-md border bg-muted/50 p-0.5"
              >
                {orderedMonitors.map((m, idx) => {
                  const isCurrent = m.key === selectedMonitor.key
                  const mAspect = Math.min(
                    Math.max(m.width / Math.max(1, m.height), 1.3),
                    2.8
                  )
                  return (
                    <button
                      key={m.key}
                      type="button"
                      role="tab"
                      aria-selected={isCurrent}
                      onClick={() => onSelectMonitor(m.key)}
                      className={cn(
                        "inline-flex h-6 items-center gap-1.5 rounded-[5px] px-2 text-xs font-medium transition-colors outline-none focus-visible:ring-2 focus-visible:ring-ring/60",
                        isCurrent
                          ? "border border-border/80 bg-background text-foreground shadow-2xs"
                          : "text-muted-foreground hover:text-foreground"
                      )}
                    >
                      <span
                        aria-hidden="true"
                        style={{ width: `${Math.round(10 * mAspect)}px` }}
                        className={cn(
                          "inline-block h-2.5 shrink-0 rounded-[2px] border",
                          isCurrent
                            ? "border-primary bg-primary/20"
                            : "border-muted-foreground/50 bg-muted"
                        )}
                      />
                      <span>
                        {m.isPrimary ? "Primary" : `Display ${idx + 1}`}
                      </span>
                      <span className="hidden font-mono text-[10px] text-muted-foreground tabular-nums sm:inline">
                        {m.width}×{m.height}
                      </span>
                    </button>
                  )
                })}
              </div>
            ) : null}

            <div className="flex min-w-0 items-center gap-2">
              <span className="inline-flex shrink-0 items-center gap-1.5 text-xs font-semibold text-foreground">
                <span
                  aria-hidden="true"
                  className="size-1.5 rounded-full bg-primary"
                />
                {selectedMonitor.isPrimary
                  ? "Primary Display"
                  : selectedMonitor.label}
              </span>
              <span className="shrink-0 font-mono text-[11px] text-muted-foreground tabular-nums">
                {selectedMonitor.width} × {selectedMonitor.height}
              </span>
              {isPreviewing && previewPresetName ? (
                <span className="inline-flex min-w-0 items-center gap-1.5 rounded-full border border-primary/45 bg-primary/12 px-2.5 py-0.5 text-[11px] font-medium text-primary shadow-2xs">
                  <EyeIcon className="size-3 shrink-0" />
                  <span className="truncate">
                    Previewing: {previewPresetName}
                  </span>
                </span>
              ) : selectedMonitor.activeLayoutName ? (
                <span
                  aria-label={`Active layout ${selectedMonitor.activeLayoutName}`}
                  className="inline-flex min-w-0 items-center gap-1.5 rounded-full border border-primary/30 bg-primary/10 px-2.5 py-0.5 text-[11px] font-medium text-primary"
                >
                  <span className="truncate">
                    {selectedMonitor.activeLayoutName}
                  </span>
                </span>
              ) : null}
            </div>
          </div>

          <div className="flex shrink-0 items-center justify-end gap-1.5">
            <Tooltip>
              <TooltipTrigger
                render={
                  <button
                    type="button"
                    onClick={onFlash}
                    className="inline-flex h-7 items-center gap-1.5 rounded-md border bg-background px-2.5 text-xs font-medium text-muted-foreground shadow-2xs transition-colors hover:bg-muted/70 hover:text-foreground focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring/60"
                  />
                }
              >
                <EyeIcon className="size-3.5" />
                Flash
              </TooltipTrigger>
              <TooltipContent>
                <div className="flex items-center gap-2">
                  <span>Flash numbered zones on screen</span>
                  <KbdGroup>
                    <Kbd>Alt</Kbd>
                    <Kbd>Win</Kbd>
                    <Kbd>H</Kbd>
                  </KbdGroup>
                </div>
              </TooltipContent>
            </Tooltip>
            <Tooltip>
              <TooltipTrigger
                render={
                  <Button
                    size="xs"
                    className="h-7 px-2.5"
                    onClick={onEditZones}
                  />
                }
              >
                <LayoutGridIcon data-icon="inline-start" />
                Edit Zones
              </TooltipTrigger>
              <TooltipContent>
                <div className="flex items-center gap-2">
                  <span>Open full-screen zone divider editor</span>
                  <KbdGroup>
                    <Kbd>Alt</Kbd>
                    <Kbd>Win</Kbd>
                    <Kbd>E</Kbd>
                  </KbdGroup>
                </div>
              </TooltipContent>
            </Tooltip>
          </div>
        </div>
      </div>

      {/* Hero Primary Display Canvas Well */}
      <div
        ref={stageWellRef}
        onDoubleClick={(e) => {
          if (e.target === e.currentTarget) {
            onEditZones()
          }
        }}
        className="stage-dot-grid relative flex w-full shrink-0 flex-col items-center justify-center bg-muted/15 px-4 py-3 sm:px-6 sm:py-3.5"
      >
        {/* Matte Hardware Bezel Frame */}
        <div
          style={{
            width: `${bezelSize.width}px`,
            height: `${bezelSize.height}px`,
          }}
          className={cn(
            "relative rounded-[10px] border p-1.5 shadow-sm transition-colors duration-150 dark:bg-card/90",
            isPreviewing
              ? "border-primary/55 bg-primary/[0.06] ring-1 ring-primary/25"
              : "border-foreground/15 bg-muted/45"
          )}
        >
          <div className="relative size-full overflow-hidden rounded-[6px] border border-border/80 bg-background/95">
            {displayedZones.map((zone) => {
              const leftPct = (zone.x / selectedMonitor.width) * 100
              const topPct = (zone.y / selectedMonitor.height) * 100
              const widthPct = (zone.width / selectedMonitor.width) * 100
              const heightPct = (zone.height / selectedMonitor.height) * 100
              const occupants = isPreviewing
                ? []
                : (windowsByZone.get(zone.index) ?? [])
              const isExternallyHighlighted =
                !isPreviewing && highlightedZoneIndex === zone.index
              const showDimsAtRest =
                isPreviewing || (widthPct >= 20 && heightPct >= 32)
              const showZoneDetail =
                isExternallyHighlighted || zonePickerIndex === zone.index
              const appRowFit = fitZoneAppRows(
                zoneAppListAvailableHeight(bezelSize.height, heightPct),
                occupants.length
              )
              const appRowDensity = ZONE_APP_ROW_DENSITY[appRowFit.density]
              const visibleOccupants = occupants.slice(0, appRowFit.visible)
              const occupantOverflow = occupants.length - appRowFit.visible

              if (isPreviewing) {
                return (
                  <div
                    key={`preview-${zone.index}`}
                    style={{
                      left: `${leftPct}%`,
                      top: `${topPct}%`,
                      width: `${widthPct}%`,
                      height: `${heightPct}%`,
                    }}
                    className="pointer-events-none absolute p-[3px] text-left"
                  >
                    <div className="relative flex size-full flex-col justify-between overflow-hidden rounded-[5px] border border-dashed border-primary/75 bg-primary/[0.09] p-2">
                      <div className="flex items-start justify-between gap-2">
                        <span className="truncate text-[11px] font-semibold text-primary">
                          Zone {zone.index + 1}
                        </span>

                        {widthPct >= 16 && heightPct >= 28 ? (
                          <span className="truncate font-mono text-[10px] font-medium text-foreground/85 tabular-nums">
                            {zone.width}×{zone.height}
                          </span>
                        ) : null}
                      </div>

                      {zone.aspect && widthPct >= 20 ? (
                        <div className="flex min-h-4 items-end justify-end">
                          <span className="shrink-0 rounded bg-primary/15 px-1.5 py-px font-mono text-[9.5px] font-semibold text-primary">
                            {zone.aspect}
                          </span>
                        </div>
                      ) : null}
                    </div>
                  </div>
                )
              }

              return (
                <Popover
                  key={zone.index}
                  open={zonePickerIndex === zone.index}
                  onOpenChange={(open) =>
                    setZonePickerIndex(open ? zone.index : null)
                  }
                >
                  <PopoverTrigger
                    render={
                      <button
                        type="button"
                        onMouseEnter={() => onHoverZone(zone.index)}
                        onMouseLeave={() => onHoverZone(null)}
                        style={{
                          left: `${leftPct}%`,
                          top: `${topPct}%`,
                          width: `${widthPct}%`,
                          height: `${heightPct}%`,
                        }}
                        className="group/zone absolute p-[3px] text-left outline-none"
                      />
                    }
                  >
                    <div
                      className={cn(
                        "relative flex size-full flex-col justify-between overflow-hidden rounded-[5px] border p-2 transition-all duration-150",
                        isExternallyHighlighted || zonePickerIndex === zone.index
                          ? "border-primary bg-primary/[0.11] ring-1 ring-primary/35"
                          : "border-border/90 bg-muted/30 group-hover/zone:border-primary/75 group-hover/zone:bg-primary/[0.08] group-focus-visible/zone:border-primary group-focus-visible/zone:ring-2 group-focus-visible/zone:ring-ring/50"
                      )}
                    >
                      <div className="flex items-start justify-between gap-2">
                        {showZoneDetail ? (
                          <span className="shrink-0 text-[11px] font-semibold text-primary">
                            Zone {zone.index + 1}
                          </span>
                        ) : (
                          <span className="inline-flex size-5 shrink-0 items-center justify-center rounded-[4px] border border-border bg-card font-mono text-[11px] font-semibold text-foreground/85 tabular-nums transition-all duration-150 group-hover/zone:inline group-hover/zone:size-auto group-hover/zone:rounded-none group-hover/zone:border-0 group-hover/zone:bg-transparent group-hover/zone:px-0 group-hover/zone:text-[11px] group-hover/zone:text-primary group-focus-visible/zone:inline group-focus-visible/zone:size-auto group-focus-visible/zone:rounded-none group-focus-visible/zone:border-0 group-focus-visible/zone:bg-transparent group-focus-visible/zone:px-0 group-focus-visible/zone:text-[11px] group-focus-visible/zone:text-primary">
                            <span className="group-hover/zone:hidden group-focus-visible/zone:hidden">
                              {zone.index + 1}
                            </span>
                            <span className="hidden group-hover/zone:inline group-focus-visible/zone:inline">
                              Zone {zone.index + 1}
                            </span>
                          </span>
                        )}

                        <span
                          className={cn(
                            "truncate font-mono text-[10px] text-muted-foreground/75 tabular-nums transition-opacity duration-150",
                            showZoneDetail || showDimsAtRest
                              ? "opacity-100"
                              : "opacity-0 group-hover/zone:opacity-100 group-focus-visible/zone:opacity-100"
                          )}
                        >
                          {zone.width}×{zone.height}
                        </span>
                      </div>

                      {appRowFit.visible > 0 ? (
                        <div
                          className={cn(
                            "my-auto min-w-0 py-0.5",
                            appRowDensity.listClass
                          )}
                        >
                          {visibleOccupants.map((win) => (
                            <div key={win.hwnd} className={appRowDensity.rowClass}>
                              <AppIconBadge
                                iconDataUrl={win.iconDataUrl}
                                appName={win.appName || win.title}
                                exeName={win.exeName}
                                size={appRowDensity.icon}
                                monogramFallback
                              />
                              <span className="min-w-0 flex-1 truncate font-semibold">
                                {win.appName?.trim() || win.title}
                              </span>
                              {win.isPinned ? (
                                <PinIcon
                                  className={cn(
                                    "shrink-0 text-primary",
                                    appRowFit.density === "dense"
                                      ? "size-3"
                                      : "size-3.5"
                                  )}
                                />
                              ) : null}
                            </div>
                          ))}
                          {occupantOverflow > 0 ? (
                            <span className={appRowDensity.moreClass}>
                              +{occupantOverflow} more
                            </span>
                          ) : null}
                        </div>
                      ) : null}

                      <div className="flex min-h-4 items-end justify-between gap-1">
                        <span
                          className={cn(
                            "max-w-full truncate text-[10px] font-medium text-primary transition-opacity duration-150",
                            isExternallyHighlighted
                              ? "opacity-100"
                              : "opacity-0 group-hover/zone:opacity-100"
                          )}
                        >
                          Pick an app…
                        </span>
                        {zone.aspect && widthPct >= 26 ? (
                          <span
                            className={cn(
                              "shrink-0 rounded bg-muted/50 px-1 py-px font-mono text-[9px] text-muted-foreground transition-opacity duration-150",
                              showZoneDetail
                                ? "opacity-100"
                                : "opacity-0 group-hover/zone:opacity-100"
                            )}
                          >
                            {zone.aspect}
                          </span>
                        ) : null}
                      </div>
                    </div>
                  </PopoverTrigger>
                  <PopoverContent
                    align="start"
                    side="bottom"
                    className="w-80 max-w-[calc(100vw-2rem)] overflow-hidden p-0"
                  >
                    <PopoverHeader className="border-b px-3 py-2">
                      <PopoverTitle className="text-sm">
                        Zone {zone.index + 1}
                      </PopoverTitle>
                      <PopoverDescription className="text-xs">
                        {occupants.length > 0
                          ? "Restore latched windows or snap another window here"
                          : "Soft-snap an open window into this zone"}
                      </PopoverDescription>
                    </PopoverHeader>

                    {occupants.length > 0 ? (
                      <div className="border-b bg-muted/20 p-1.5">
                        <p className="px-1.5 pb-1 text-[11px] font-medium text-muted-foreground">
                          Latched in Zone {zone.index + 1}
                        </p>
                        <div className="flex flex-col gap-1">
                          {occupants.map((win) => (
                            <div
                              key={`occ-${win.hwnd}`}
                              className="flex min-w-0 items-center justify-between gap-2 rounded-md border border-border/75 bg-background px-2 py-1 text-[12.5px] shadow-2xs"
                            >
                              <div className="flex min-w-0 flex-1 items-center gap-2">
                                <AppIconBadge
                                  iconDataUrl={win.iconDataUrl}
                                  appName={win.appName || win.title}
                                  exeName={win.exeName}
                                  size="sm"
                                />
                                <span
                                  className="min-w-0 flex-1 truncate font-medium"
                                  title={win.title}
                                >
                                  {win.title}
                                </span>
                                {win.isPinned ? (
                                  <PinIcon
                                    className="size-3 shrink-0 text-primary"
                                    aria-label="Pinned borderless"
                                  />
                                ) : null}
                              </div>
                              <Button
                                type="button"
                                variant="outline"
                                size="xs"
                                onClick={() => {
                                  handleUnlatch(win.hwnd)
                                  setZonePickerIndex(null)
                                }}
                                title="Restore window to its size before latching"
                                className="h-6 shrink-0 gap-1 px-2 text-xs"
                              >
                                <Undo2Icon className="size-3" />
                                Unlatch
                              </Button>
                            </div>
                          ))}
                        </div>
                      </div>
                    ) : null}

                    {(() => {
                      const availableToSnap =
                        occupants.length > 0
                          ? pickerWindows.filter(
                              (w) => !occupants.some((o) => o.hwnd === w.hwnd)
                            )
                          : pickerWindows

                      return (
                        <div className="max-h-60 overflow-y-auto p-1">
                          {occupants.length > 0 &&
                          availableToSnap.length > 0 ? (
                            <p className="px-2 pt-1 pb-0.5 text-[11px] font-medium text-muted-foreground">
                              Snap into Zone {zone.index + 1}
                            </p>
                          ) : null}

                          {availableToSnap.length === 0 ? (
                            <p className="px-2 py-2.5 text-xs text-muted-foreground">
                              {occupants.length > 0
                                ? "All open windows are already in this zone."
                                : "No open windows right now."}
                            </p>
                          ) : (
                            availableToSnap.map((win) => (
                              <button
                                key={win.hwnd}
                                type="button"
                                onClick={() => {
                                  onSnapWindowToZone(win.hwnd, zone.index)
                                  setZonePickerIndex(null)
                                }}
                                className="flex w-full min-w-0 items-center gap-2 overflow-hidden rounded-md px-2 py-1.5 text-left text-[13px] transition-colors hover:bg-muted focus-visible:bg-muted focus-visible:outline-none"
                              >
                                <AppIconBadge
                                  iconDataUrl={win.iconDataUrl}
                                  appName={win.appName || win.title}
                                  exeName={win.exeName}
                                  size="sm"
                                />
                                <span className="min-w-0 flex-1 truncate font-medium">
                                  {win.title}
                                </span>
                                {win.monitorKey === selectedMonitor.key &&
                                typeof win.snappedZoneIndex === "number" ? (
                                  <span className="shrink-0 rounded bg-primary/12 px-1.5 py-px font-mono text-[10px] font-semibold text-primary tabular-nums">
                                    Z{win.snappedZoneIndex + 1}
                                  </span>
                                ) : win.exeName ? (
                                  <span
                                    className="min-w-0 max-w-[40%] shrink truncate font-mono text-[10px] text-muted-foreground"
                                    title={win.exeName}
                                  >
                                    {win.exeName}
                                  </span>
                                ) : null}
                              </button>
                            ))
                          )}
                        </div>
                      )
                    })()}
                  </PopoverContent>
                </Popover>
              )
            })}
          </div>
        </div>
      </div>

      {/* Optional attached Layout Gallery */}
      {layoutRibbon}
    </section>
  )
}
