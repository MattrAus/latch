import {
  useEffect,
  useMemo,
  useRef,
  useState,
  type DragEvent,
  type PointerEvent as ReactPointerEvent,
  type ReactNode,
} from "react"
import { createPortal } from "react-dom"
import {
  EyeIcon,
  GripVerticalIcon,
  LayoutGridIcon,
  PinIcon,
  PinOffIcon,
  Undo2Icon,
  WandSparklesIcon,
} from "lucide-react"
import {
  AppIconBadge,
  isLatchSelfExecutable,
} from "@/components/latch/app-icon"
import {
  arrangeMonitorsLikeWindows,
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
  livePreviews?: Record<string, string>
  highlightedZoneIndex: number | null
  previewPresetName?: string | null
  previewZones?: ZoneDto[] | null
  onSelectMonitor: (key: string) => void
  onSnapWindowToZone: (
    hwnd: string,
    zoneIndex: number,
    forceBorderless?: boolean
  ) => void
  onStopForcing?: () => void
  onCreateRuleForExe?: (exeName: string) => void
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

interface ZonePickerTarget {
  monitorKey: string
  zoneIndex: number
}

interface DraggedStageWindow {
  hwnd: string
  sourceMonitorKey: string
  sourceZoneIndex: number
  label: string
  iconDataUrl?: string | null
  exeName: string
  x: number
  y: number
}

function zoneDropTargetAtPoint(
  clientX: number,
  clientY: number
): ZonePickerTarget | null {
  const zones = document.querySelectorAll<HTMLElement>("[data-zone-drop]")
  for (const zone of zones) {
    const rect = zone.getBoundingClientRect()
    if (
      clientX >= rect.left &&
      clientX <= rect.right &&
      clientY >= rect.top &&
      clientY <= rect.bottom
    ) {
      const monitorKey = zone.dataset.monitorKey
      const zoneIndex = Number(zone.dataset.zoneIndex)
      if (monitorKey && Number.isFinite(zoneIndex)) {
        return { monitorKey, zoneIndex }
      }
    }
  }

  return null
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
      "flex max-w-full items-center gap-2.5 rounded-lg border border-white/14 bg-[#0b0d12]/92 px-2.5 py-2 text-[12.5px] leading-tight text-white shadow-sm",
    moreClass: "px-1 text-[10px] text-muted-foreground",
  },
  compact: {
    row: 30,
    gap: 6,
    more: 14,
    icon: "sm",
    listClass: "flex flex-col gap-1.5",
    rowClass:
      "flex max-w-full items-center gap-2 rounded-md border border-white/14 bg-[#0b0d12]/92 px-2 py-1.5 text-[11.5px] leading-tight text-white shadow-sm",
    moreClass: "px-1 text-[10px] text-muted-foreground",
  },
  dense: {
    row: 24,
    gap: 4,
    more: 12,
    icon: "xs",
    listClass: "flex flex-col gap-1",
    rowClass:
      "flex max-w-full items-center gap-1.5 rounded-[5px] border border-white/14 bg-[#0b0d12]/92 px-1.5 py-1 text-[11px] leading-tight text-white shadow-sm",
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

function displayOrdinalLabel(_monitor: MonitorDto, index: number): string {
  // Match Windows Identify: left-to-right (spatial) order in the arrangement.
  return String(index + 1)
}

function displayName(monitor: MonitorDto, index: number): string {
  if (monitor.isPrimary) return "Primary Display"
  return `Display ${index + 1}`
}

interface MonitorBezelProps {
  monitor: MonitorDto
  displayIndex: number
  showDisplayOrdinal: boolean
  width: number
  height: number
  livePreviewUrl?: string | null
  isSelected: boolean
  isPreviewing: boolean
  zones: ZoneDto[]
  windowsByZone: Map<number, OpenWindowDto[]>
  pickerWindows: OpenWindowDto[]
  highlightedZoneIndex: number | null
  zonePicker: ZonePickerTarget | null
  draggedWindow: DraggedStageWindow | null
  dropTarget: ZonePickerTarget | null
  onSelect: () => void
  onZonePickerChange: (target: ZonePickerTarget | null) => void
  onHoverZone: (zoneIndex: number | null) => void
  onDragStartWindow: (dragged: DraggedStageWindow) => void
  onDragMoveWindow: (x: number, y: number) => void
  onDragEndWindow: () => void
  onDropTargetChange: (target: ZonePickerTarget | null) => void
  onDropWindowToZone: (
    hwnd: string,
    targetMonitorKey: string,
    zoneIndex: number
  ) => void
  onSnapWindowToZone: (
    hwnd: string,
    zoneIndex: number,
    forceBorderless?: boolean
  ) => void
  onStopForcing?: () => void
  onCreateRuleForExe?: (exeName: string) => void
  onUnlatchWindow: (hwnd: string) => void
}

function MonitorBezel({
  monitor,
  displayIndex,
  showDisplayOrdinal,
  width,
  height,
  livePreviewUrl = null,
  isSelected,
  isPreviewing,
  zones,
  windowsByZone,
  pickerWindows,
  highlightedZoneIndex,
  zonePicker,
  draggedWindow,
  dropTarget,
  onSelect,
  onZonePickerChange,
  onHoverZone,
  onDragStartWindow,
  onDragMoveWindow,
  onDragEndWindow,
  onDropTargetChange,
  onDropWindowToZone,
  onSnapWindowToZone,
  onStopForcing,
  onCreateRuleForExe,
  onUnlatchWindow,
}: MonitorBezelProps) {
  const label = displayName(monitor, displayIndex)
  const numberLabel = displayOrdinalLabel(monitor, displayIndex)
  // Inner screen area after bezel padding (p-1.5 = 6px each side).
  const screenHeight = Math.max(1, height - 12)

  return (
    <div
      role="button"
      tabIndex={0}
      onClick={onSelect}
      onKeyDown={(e) => {
        if (e.key === "Enter" || e.key === " ") {
          e.preventDefault()
          onSelect()
        }
      }}
      aria-pressed={isSelected}
      aria-label={label}
      title={`${label} · ${monitor.boundsWidth ?? monitor.width}×${monitor.boundsHeight ?? monitor.height}`}
      style={{ width: `${width}px`, height: `${height}px` }}
      className={cn(
        "relative rounded-[10px] border p-1.5 text-left shadow-sm transition-colors duration-150 outline-none focus-visible:ring-2 focus-visible:ring-ring/60 dark:bg-card/90",
        isPreviewing && isSelected
          ? "border-primary/55 bg-primary/[0.06] ring-1 ring-primary/25"
          : isSelected
            ? "border-primary/70 bg-muted/45 ring-1 ring-primary/30"
            : "border-foreground/15 bg-muted/35 hover:border-foreground/30"
      )}
    >
      {/* Multi-monitor display badge docked on bottom bezel chin so it never collides with Zone 1 */}
      {showDisplayOrdinal ? (
        <span
          aria-hidden="true"
          className={cn(
            "pointer-events-none absolute -bottom-2.5 left-1/2 z-20 inline-flex h-5 -translate-x-1/2 items-center gap-1 rounded-full border px-2 font-mono text-[10.5px] font-semibold tabular-nums shadow-xs",
            isSelected
              ? "border-primary/60 bg-primary text-primary-foreground"
              : "border-border bg-card text-foreground/85"
          )}
        >
          <span>Display {numberLabel}</span>
        </span>
      ) : null}

      <div
        data-preview-bezel={monitor.key}
        className="relative size-full overflow-hidden rounded-[6px] border border-border/80 bg-background/95"
        onClick={(e) => {
          e.stopPropagation()
          onSelect()
        }}
      >
        {livePreviewUrl ? (
          <img
            src={livePreviewUrl}
            alt=""
            draggable={false}
            decoding="async"
            className="pointer-events-none absolute inset-0 size-full object-cover"
          />
        ) : null}
        {livePreviewUrl ? (
          <div
            aria-hidden="true"
            className="pointer-events-none absolute inset-0 bg-black/18"
          />
        ) : null}
          {zones.map((zone) => {
            const leftPct = (zone.x / monitor.width) * 100
            const topPct = (zone.y / monitor.height) * 100
            const widthPct = (zone.width / monitor.width) * 100
            const heightPct = (zone.height / monitor.height) * 100
            const occupants = isPreviewing
              ? []
              : (windowsByZone.get(zone.index) ?? [])
            const isPickerOpen =
              zonePicker?.monitorKey === monitor.key &&
              zonePicker.zoneIndex === zone.index
            const isExternallyHighlighted =
              isSelected &&
              !isPreviewing &&
              highlightedZoneIndex === zone.index
            const isDropTarget =
              dropTarget?.monitorKey === monitor.key &&
              dropTarget.zoneIndex === zone.index &&
              (draggedWindow?.sourceMonitorKey !== monitor.key ||
                draggedWindow.sourceZoneIndex !== zone.index)
            const showDimsAtRest =
              isPreviewing || (widthPct >= 20 && heightPct >= 32)
            const showZoneDetail =
              isExternallyHighlighted || isPickerOpen || isDropTarget
            const appRowFit = fitZoneAppRows(
              zoneAppListAvailableHeight(screenHeight, heightPct),
              occupants.length
            )
            const appRowDensity = ZONE_APP_ROW_DENSITY[appRowFit.density]
            const visibleOccupants = occupants.slice(0, appRowFit.visible)
            const occupantOverflow = occupants.length - appRowFit.visible

            if (isPreviewing) {
              return (
                <div
                  key={`preview-${monitor.key}-${zone.index}`}
                  style={{
                    left: `${leftPct}%`,
                    top: `${topPct}%`,
                    width: `${widthPct}%`,
                    height: `${heightPct}%`,
                  }}
                  className="pointer-events-none absolute p-[3px] text-left"
                >
                  <div
                    className={cn(
                      "relative flex size-full flex-col justify-between overflow-hidden rounded-[5px] border border-dashed border-primary/75 p-2",
                      livePreviewUrl ? "bg-black/28" : "bg-primary/[0.09]"
                    )}
                  >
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
              <div
                key={`${monitor.key}-${zone.index}`}
                data-zone-drop=""
                data-monitor-key={monitor.key}
                data-zone-index={zone.index}
                style={{
                  left: `${leftPct}%`,
                  top: `${topPct}%`,
                  width: `${widthPct}%`,
                  height: `${heightPct}%`,
                }}
                className="group/zone absolute p-[3px] text-left"
                onDragOver={(e: DragEvent<HTMLDivElement>) => {
                  if (!draggedWindow) return
                  e.preventDefault()
                  e.dataTransfer.dropEffect = "move"
                  if (
                    dropTarget?.monitorKey !== monitor.key ||
                    dropTarget.zoneIndex !== zone.index
                  ) {
                    onDropTargetChange({
                      monitorKey: monitor.key,
                      zoneIndex: zone.index,
                    })
                  }
                }}
                onDrop={(e: DragEvent<HTMLDivElement>) => {
                  e.preventDefault()
                  e.stopPropagation()
                  const hwnd =
                    draggedWindow?.hwnd || e.dataTransfer.getData("text/plain")
                  onDropTargetChange(null)
                  onDragEndWindow()
                  if (hwnd) {
                    onDropWindowToZone(hwnd, monitor.key, zone.index)
                  }
                }}
              >
              <Popover
                open={isPickerOpen}
                onOpenChange={(open) => {
                  if (open) {
                    onSelect()
                    onZonePickerChange({
                      monitorKey: monitor.key,
                      zoneIndex: zone.index,
                    })
                  } else if (isPickerOpen) {
                    onZonePickerChange(null)
                  }
                }}
              >
                <PopoverTrigger
                  render={
                    <button
                      type="button"
                      aria-label={`Zone ${zone.index + 1}, pick an app`}
                      onMouseEnter={() => {
                        onSelect()
                        onHoverZone(zone.index)
                      }}
                      onMouseLeave={() => onHoverZone(null)}
                      onClick={(e) => {
                        e.stopPropagation()
                        onSelect()
                      }}
                      className="absolute inset-0 z-0 outline-none"
                    />
                  }
                />
                  <div
                    className={cn(
                      "pointer-events-none relative z-10 flex size-full flex-col justify-between overflow-hidden rounded-[5px] border p-2 transition-all duration-150",
                      isDropTarget
                        ? "border-dashed border-primary bg-primary/[0.22] ring-2 ring-primary/45"
                        : isExternallyHighlighted || isPickerOpen
                          ? livePreviewUrl
                            ? "border-primary bg-black/30 ring-1 ring-primary/35"
                            : "border-primary bg-primary/[0.11] ring-1 ring-primary/35"
                          : livePreviewUrl
                            ? "border-white/20 bg-black/22 group-hover/zone:border-primary/75 group-hover/zone:bg-black/32 group-focus-visible/zone:border-primary group-focus-visible/zone:ring-2 group-focus-visible/zone:ring-ring/50"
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
                        {visibleOccupants.map((win) => {
                          const isBeingDragged =
                            draggedWindow?.hwnd === win.hwnd
                          return (
                            <div
                              key={win.hwnd}
                              onPointerDown={(e: ReactPointerEvent<HTMLDivElement>) => {
                                if (e.button !== 0) return
                                e.stopPropagation()
                                e.currentTarget.setPointerCapture(e.pointerId)
                                e.currentTarget.dataset.dragOriginX = String(e.clientX)
                                e.currentTarget.dataset.dragOriginY = String(e.clientY)
                                e.currentTarget.dataset.dragStarted = "false"
                              }}
                              onPointerMove={(e: ReactPointerEvent<HTMLDivElement>) => {
                                if (!e.currentTarget.hasPointerCapture(e.pointerId)) return
                                const originX = Number(e.currentTarget.dataset.dragOriginX)
                                const originY = Number(e.currentTarget.dataset.dragOriginY)
                                if (
                                  e.currentTarget.dataset.dragStarted !== "true" &&
                                  Math.hypot(e.clientX - originX, e.clientY - originY) < 5
                                ) {
                                  return
                                }

                                if (e.currentTarget.dataset.dragStarted !== "true") {
                                  e.currentTarget.dataset.dragStarted = "true"
                                  onZonePickerChange(null)
                                  onDragStartWindow({
                                    hwnd: win.hwnd,
                                    sourceMonitorKey: monitor.key,
                                    sourceZoneIndex: zone.index,
                                    label: win.appName?.trim() || win.title,
                                    iconDataUrl: win.iconDataUrl,
                                    exeName: win.exeName,
                                    x: e.clientX,
                                    y: e.clientY,
                                  })
                                } else {
                                  onDragMoveWindow(e.clientX, e.clientY)
                                }

                                const target = zoneDropTargetAtPoint(e.clientX, e.clientY)
                                if (
                                  target &&
                                  (dropTarget?.monitorKey !== target.monitorKey ||
                                    dropTarget.zoneIndex !== target.zoneIndex)
                                ) {
                                  onDropTargetChange(target)
                                } else if (!target && dropTarget) {
                                  onDropTargetChange(null)
                                }
                              }}
                              onPointerUp={(e: ReactPointerEvent<HTMLDivElement>) => {
                                if (!e.currentTarget.hasPointerCapture(e.pointerId)) return
                                e.currentTarget.releasePointerCapture(e.pointerId)
                                const started = e.currentTarget.dataset.dragStarted === "true"
                                e.currentTarget.dataset.dragStarted = "false"
                                if (!started) {
                                  onSelect()
                                  onZonePickerChange({
                                    monitorKey: monitor.key,
                                    zoneIndex: zone.index,
                                  })
                                  return
                                }

                                const target = zoneDropTargetAtPoint(e.clientX, e.clientY)
                                onDropTargetChange(null)
                                onDragEndWindow()
                                if (
                                  target &&
                                  (target.monitorKey !== monitor.key ||
                                    target.zoneIndex !== zone.index)
                                ) {
                                  onDropWindowToZone(
                                    win.hwnd,
                                    target.monitorKey,
                                    target.zoneIndex
                                  )
                                }
                              }}
                              onPointerCancel={() => {
                                onDropTargetChange(null)
                                onDragEndWindow()
                              }}
                              title={`${win.appName?.trim() || win.title} — drag to move to another zone, or click for options`}
                              className={cn(
                                appRowDensity.rowClass,
                                "group/app pointer-events-auto cursor-grab transition-opacity active:cursor-grabbing",
                                isBeingDragged && "opacity-45"
                              )}
                            >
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
                              ) : (
                                <GripVerticalIcon className="size-3 shrink-0 text-muted-foreground/0 transition-colors group-hover/app:text-muted-foreground/70" />
                              )}
                            </div>
                          )
                        })}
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
                          isDropTarget || isExternallyHighlighted
                            ? "opacity-100"
                            : "opacity-0 group-hover/zone:opacity-100"
                        )}
                      >
                        {isDropTarget ? "Drop to move here" : "Pick an app…"}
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
                <PopoverContent
                  align="start"
                  side="bottom"
                  className="w-[21.5rem] max-w-[calc(100vw-2rem)] overflow-hidden p-0"
                >
                  <PopoverHeader className="border-b px-3 py-2">
                    <div className="flex items-center justify-between gap-2">
                      <PopoverTitle className="text-sm">
                        Zone {zone.index + 1}
                      </PopoverTitle>
                      <span className="font-mono text-[11px] text-muted-foreground tabular-nums">
                        {zone.width} × {zone.height}
                      </span>
                    </div>
                    <PopoverDescription className="text-xs">
                      {occupants.length > 0
                        ? "Manage latched windows or snap another window here"
                        : "Soft-snap an open window into this zone"}
                    </PopoverDescription>
                  </PopoverHeader>

                  {occupants.length > 0 ? (
                    <div className="border-b bg-muted/20 p-1.5">
                      <p className="px-1.5 pb-1 text-[11px] font-medium text-muted-foreground">
                        Latched in Zone {zone.index + 1}
                      </p>
                      <div className="flex flex-col gap-1">
                        {occupants.map((win) => {
                          const canCreateRule =
                            Boolean(onCreateRuleForExe) &&
                            Boolean(win.exeName) &&
                            !isLatchSelfExecutable(win.exeName)

                          return (
                            <div
                              key={`occ-${win.hwnd}`}
                              className="flex min-w-0 items-center justify-between gap-1.5 rounded-md border border-border/75 bg-background px-2 py-1 text-[12.5px] shadow-2xs"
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
                              </div>
                              <div className="flex shrink-0 items-center gap-1">
                                <Tooltip>
                                  <TooltipTrigger
                                    render={
                                      <Button
                                        type="button"
                                        variant={
                                          win.isPinned ? "secondary" : "ghost"
                                        }
                                        size="icon-xs"
                                        aria-label={
                                          win.isPinned
                                            ? "Stop forcing borderless"
                                            : `Force borderless in Zone ${zone.index + 1}`
                                        }
                                        onClick={() => {
                                          if (win.isPinned) {
                                            onStopForcing?.()
                                          } else {
                                            onSelect()
                                            onSnapWindowToZone(
                                              win.hwnd,
                                              zone.index,
                                              true
                                            )
                                          }
                                          onZonePickerChange(null)
                                        }}
                                        className={cn(
                                          "size-6",
                                          win.isPinned
                                            ? "border border-primary/35 bg-primary/15 text-primary hover:bg-primary/25"
                                            : "text-muted-foreground hover:text-foreground"
                                        )}
                                      />
                                    }
                                  >
                                    {win.isPinned ? (
                                      <PinOffIcon className="size-3" />
                                    ) : (
                                      <PinIcon className="size-3" />
                                    )}
                                  </TooltipTrigger>
                                  <TooltipContent>
                                    {win.isPinned
                                      ? "Stop forcing borderless"
                                      : `Force borderless in Zone ${zone.index + 1}`}
                                  </TooltipContent>
                                </Tooltip>

                                {canCreateRule ? (
                                  <Tooltip>
                                    <TooltipTrigger
                                      render={
                                        <Button
                                          type="button"
                                          variant="ghost"
                                          size="icon-xs"
                                          aria-label={`Create launch rule for ${win.appName || win.exeName}`}
                                          onClick={() => {
                                            onZonePickerChange(null)
                                            onCreateRuleForExe?.(win.exeName)
                                          }}
                                          className="size-6 text-muted-foreground hover:text-foreground"
                                        />
                                      }
                                    >
                                      <WandSparklesIcon className="size-3" />
                                    </TooltipTrigger>
                                    <TooltipContent>
                                      Always open here (Launch Rule…)
                                    </TooltipContent>
                                  </Tooltip>
                                ) : null}

                                <Button
                                  type="button"
                                  variant="outline"
                                  size="xs"
                                  onClick={() => {
                                    onUnlatchWindow(win.hwnd)
                                    onZonePickerChange(null)
                                  }}
                                  title="Restore window to its size before latching"
                                  className="h-6 shrink-0 gap-1 px-2 text-xs"
                                >
                                  <Undo2Icon className="size-3" />
                                  Unlatch
                                </Button>
                              </div>
                            </div>
                          )
                        })}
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
                        {occupants.length > 0 && availableToSnap.length > 0 ? (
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
                                onZonePickerChange(null)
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
                              {win.monitorKey === monitor.key &&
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
              </div>
            )
          })}
      </div>
    </div>
  )
}

export function MonitorStudio({
  monitors,
  selectedMonitor,
  windows,
  livePreviews = {},
  highlightedZoneIndex,
  previewPresetName = null,
  previewZones = null,
  onSelectMonitor,
  onSnapWindowToZone,
  onStopForcing,
  onCreateRuleForExe,
  onUnlatchWindow,
  onHoverZone,
  onFlash,
  onEditZones,
  layoutRibbon,
}: MonitorStudioProps) {
  const [zonePicker, setZonePicker] = useState<ZonePickerTarget | null>(null)
  const [draggedWindow, setDraggedWindow] =
    useState<DraggedStageWindow | null>(null)
  const [dropTarget, setDropTarget] = useState<ZonePickerTarget | null>(null)

  const stageWellRef = useRef<HTMLDivElement | null>(null)
  const [wellWidth, setWellWidth] = useState<number>(() =>
    typeof window !== "undefined" ? Math.max(320, window.innerWidth - 48) : 960
  )
  const [viewportHeight, setViewportHeight] = useState<number>(() =>
    typeof window !== "undefined" ? window.innerHeight : 740
  )

  const orderedMonitors = useMemo(
    () => sortMonitorsSpatially(monitors),
    [monitors]
  )

  const arrangement = useMemo(() => {
    const maxHeight = Math.min(
      380,
      Math.max(168, Math.round(viewportHeight * 0.34))
    )
    const maxWidth = Math.max(220, wellWidth - 32)
    return arrangeMonitorsLikeWindows(orderedMonitors, maxWidth, maxHeight)
  }, [orderedMonitors, viewportHeight, wellWidth])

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

    const reportStageBounds = () => {
      const stage = stageWellRef.current
      if (!stage) return
      const rect = stage.getBoundingClientRect()
      sendCommand({
        type: "reportPreviewStageBounds",
        left: rect.left,
        top: rect.top,
        width: rect.width,
        height: rect.height,
      })
      const bezels = Array.from(
        document.querySelectorAll<HTMLElement>("[data-preview-bezel]")
      ).map((bezelEl) => {
        const bezel = bezelEl.getBoundingClientRect()
        return {
          monitorKey: bezelEl.dataset.previewBezel ?? "",
          left: bezel.left,
          top: bezel.top,
          width: bezel.width,
          height: bezel.height,
        }
      })
      sendCommand({ type: "reportPreviewBezels", bezels })
    }

    const handleResize = () => {
      setViewportHeight(window.innerHeight)
      reportStageBounds()
    }

    reportStageBounds()
    window.addEventListener("resize", handleResize)
    window.addEventListener("scroll", reportStageBounds, true)
    const frame = window.requestAnimationFrame(reportStageBounds)
    return () => {
      ro?.disconnect()
      window.cancelAnimationFrame(frame)
      window.removeEventListener("resize", handleResize)
      window.removeEventListener("scroll", reportStageBounds, true)
    }
  }, [arrangement.canvasWidth, arrangement.canvasHeight, orderedMonitors.length])

  const windowsByMonitorZone = useMemo(() => {
    const map = new Map<string, Map<number, OpenWindowDto[]>>()
    for (const w of windows) {
      if (!w.monitorKey || typeof w.snappedZoneIndex !== "number") continue
      let zones = map.get(w.monitorKey)
      if (!zones) {
        zones = new Map()
        map.set(w.monitorKey, zones)
      }
      const bucket = zones.get(w.snappedZoneIndex)
      if (bucket) {
        bucket.push(w)
      } else {
        zones.set(w.snappedZoneIndex, [w])
      }
    }
    return map
  }, [windows])

  const isPreviewing = Boolean(
    previewPresetName && previewZones && previewZones.length > 0
  )

  const pickerWindows = useMemo(() => {
    const onMonitor = windows.filter(
      (w) => w.monitorKey === selectedMonitor.key
    )
    const elsewhere = windows.filter(
      (w) => w.monitorKey !== selectedMonitor.key
    )
    return [...onMonitor, ...elsewhere]
  }, [windows, selectedMonitor.key])

  const handleUnlatch = (hwnd: string) => {
    if (onUnlatchWindow) {
      onUnlatchWindow(hwnd)
    } else {
      sendCommand({ type: "unlatchWindow", hwnd })
    }
  }

  const handleDropWindowToZone = (
    hwnd: string,
    targetMonitorKey: string,
    zoneIndex: number
  ) => {
    if (targetMonitorKey === selectedMonitor.key) {
      onSnapWindowToZone(hwnd, zoneIndex, false)
    } else {
      onSelectMonitor(targetMonitorKey)
      sendCommand({
        type: "snapWindowToZone",
        hwnd,
        monitorKey: targetMonitorKey,
        zoneIndex,
        forceBorderless: false,
      })
    }
  }

  const selectedIndex = Math.max(
    0,
    orderedMonitors.findIndex((m) => m.key === selectedMonitor.key)
  )

  return (
    <section
      aria-label="Display stage"
      className="flex shrink-0 flex-col bg-card/35"
    >
      <div className="border-b bg-card/65">
        <div className="mx-auto flex w-full max-w-[1680px] flex-wrap items-center justify-between gap-x-3 gap-y-2 px-4 py-2 sm:px-5">
          <div className="flex min-w-0 flex-1 items-center gap-2">
            <span className="inline-flex shrink-0 items-center gap-1.5 text-xs font-semibold text-foreground">
              <span
                aria-hidden="true"
                className="size-1.5 rounded-full bg-primary"
              />
              {displayName(selectedMonitor, selectedIndex)}
            </span>
            <span className="shrink-0 font-mono text-[11px] text-muted-foreground tabular-nums">
              {selectedMonitor.boundsWidth ?? selectedMonitor.width} ×{" "}
              {selectedMonitor.boundsHeight ?? selectedMonitor.height}
            </span>
            {orderedMonitors.length > 1 ? (
              <span className="hidden text-[11px] text-muted-foreground sm:inline">
                · {orderedMonitors.length} displays
              </span>
            ) : null}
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
                  <span>Flash numbered zones on the selected display</span>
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

      <div
        ref={stageWellRef}
        onDoubleClick={(e) => {
          if (e.target === e.currentTarget) {
            onEditZones()
          }
        }}
        className={cn(
          "stage-dot-grid relative flex w-full shrink-0 flex-col items-center justify-center bg-muted/15 px-4 sm:px-6",
          orderedMonitors.length > 1 ? "pt-3 pb-6 sm:pt-4 sm:pb-7" : "py-3 sm:py-4"
        )}
      >
        <div
          role="group"
          aria-label="Displays arranged like Windows display settings"
          className="relative"
          style={{
            width: `${arrangement.canvasWidth}px`,
            height: `${arrangement.canvasHeight}px`,
          }}
        >
          {orderedMonitors.map((monitor, idx) => {
            const placement = arrangement.placements.find(
              (p) => p.key === monitor.key
            )
            if (!placement) return null

            const isSelected = monitor.key === selectedMonitor.key
            const showPreview = isPreviewing && isSelected
            const zones =
              showPreview && previewZones ? previewZones : monitor.zones

            return (
              <div
                key={monitor.key}
                className="absolute"
                style={{
                  left: `${placement.left}px`,
                  top: `${placement.top}px`,
                }}
              >
                <MonitorBezel
                  monitor={monitor}
                  displayIndex={idx}
                  showDisplayOrdinal={orderedMonitors.length > 1}
                  width={placement.width}
                  height={placement.height}
                  livePreviewUrl={livePreviews[monitor.key] ?? null}
                  isSelected={isSelected}
                  isPreviewing={showPreview}
                  zones={zones}
                  windowsByZone={
                    windowsByMonitorZone.get(monitor.key) ?? new Map()
                  }
                  pickerWindows={pickerWindows}
                  highlightedZoneIndex={
                    isSelected ? highlightedZoneIndex : null
                  }
                  zonePicker={zonePicker}
                  draggedWindow={draggedWindow}
                  dropTarget={dropTarget}
                  onSelect={() => onSelectMonitor(monitor.key)}
                  onZonePickerChange={setZonePicker}
                  onHoverZone={onHoverZone}
                  onDragStartWindow={setDraggedWindow}
                  onDragMoveWindow={(x, y) => {
                    setDraggedWindow((prev) => (prev ? { ...prev, x, y } : prev))
                  }}
                  onDragEndWindow={() => setDraggedWindow(null)}
                  onDropTargetChange={setDropTarget}
                  onDropWindowToZone={handleDropWindowToZone}
                  onSnapWindowToZone={onSnapWindowToZone}
                  onStopForcing={onStopForcing}
                  onCreateRuleForExe={onCreateRuleForExe}
                  onUnlatchWindow={handleUnlatch}
                />
              </div>
            )
          })}
        </div>
      </div>

      {layoutRibbon}
      {draggedWindow
        ? createPortal(
            <div
              aria-hidden="true"
              className="pointer-events-none fixed z-[200] flex min-w-40 max-w-64 items-center gap-2 rounded-lg border border-primary/50 bg-[#0b0d12]/95 px-2.5 py-2 text-[13px] font-semibold text-foreground shadow-lg"
              style={{
                left: draggedWindow.x + 14,
                top: draggedWindow.y + 14,
              }}
            >
              <AppIconBadge
                iconDataUrl={draggedWindow.iconDataUrl}
                appName={draggedWindow.label}
                exeName={draggedWindow.exeName}
                size="sm"
                monogramFallback
              />
              <span className="min-w-0 truncate">{draggedWindow.label}</span>
            </div>,
            document.body
          )
        : null}
    </section>
  )
}
