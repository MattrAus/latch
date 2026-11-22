import { useMemo, useRef, useState } from "react"
import {
  AppWindowIcon,
  ChevronDownIcon,
  Gamepad2Icon,
  MoreHorizontalIcon,
  OctagonXIcon,
  PinIcon,
  RefreshCwIcon,
  SearchIcon,
  SparklesIcon,
  XIcon,
} from "lucide-react"
import { AppIconBadge } from "@/components/latch/app-icon"
import { Button } from "@/components/ui/button"
import {
  DropdownMenu,
  DropdownMenuContent,
  DropdownMenuGroup,
  DropdownMenuItem,
  DropdownMenuSeparator,
  DropdownMenuTrigger,
} from "@/components/ui/dropdown-menu"
import type { MonitorDto, OpenWindowDto } from "@/lib/bridge"
import { cn } from "@/lib/utils"

interface WindowDeckProps {
  windows: OpenWindowDto[]
  selectedWindow: OpenWindowDto | null
  selectedMonitor: MonitorDto
  pinnedHwnd: string | null
  forceOnZoneClick: boolean
  collapsed?: boolean
  onCollapsedChange?: (collapsed: boolean) => void
  className?: string
  onSelectWindow: (hwnd: string) => void
  onSnapWindowToZone: (
    hwnd: string,
    zoneIndex: number,
    forceBorderless?: boolean
  ) => void
  onHoverZone: (zoneIndex: number | null) => void
  onForceWindow: (hwnd: string, pinned: boolean) => void
  onStopForcing: () => void
  onCreateRuleFromWindow: (win: OpenWindowDto) => void
  onRefresh: () => void
}

const KNOWN_APP_NAMES: Record<string, string> = {
  "chrome.exe": "Chrome",
  "msedge.exe": "Edge",
  "firefox.exe": "Firefox",
  "brave.exe": "Brave",
  "explorer.exe": "Explorer",
  "code.exe": "VS Code",
  "cursor.exe": "Cursor",
  "discord.exe": "Discord",
  "slack.exe": "Slack",
  "spotify.exe": "Spotify",
  "windowsterminal.exe": "Terminal",
  "obs64.exe": "OBS",
}

function getFriendlyAppName(win: OpenWindowDto): string {
  if (win.appName && win.appName.trim().length > 0) {
    const trimmed = win.appName.trim()
    if (trimmed === "Google Chrome") return "Chrome"
    if (trimmed === "Microsoft Edge") return "Edge"
    if (trimmed === "Windows Explorer" || trimmed === "File Explorer") {
      return "Explorer"
    }
    return trimmed
  }

  if (!win.exeName) return ""
  const lower = win.exeName.toLowerCase()
  if (KNOWN_APP_NAMES[lower]) return KNOWN_APP_NAMES[lower]

  const stem = win.exeName.replace(/\.exe$/i, "")
  return stem.charAt(0).toUpperCase() + stem.slice(1)
}

const TRAILING_APP_SUFFIXES = [
  " - Google Chrome",
  " - Microsoft\u200b Edge",
  " - Microsoft Edge",
  " - Mozilla Firefox",
  " - Brave",
  " - File Explorer",
  " - Discord",
  " - Visual Studio Code",
]

function getShortWindowTitle(win: OpenWindowDto): string {
  let title = win.title.trim()
  for (const suffix of TRAILING_APP_SUFFIXES) {
    if (
      title.length > suffix.length &&
      title.toLowerCase().endsWith(suffix.toLowerCase())
    ) {
      title = title.slice(0, -suffix.length).trim()
      break
    }
  }
  return title || win.title
}

/**
 * High-craft open-window dock that scales fluidly with available height and container width.
 */
export function WindowDeck({
  windows,
  selectedWindow,
  selectedMonitor,
  pinnedHwnd,
  forceOnZoneClick,
  collapsed: controlledCollapsed,
  onCollapsedChange,
  className,
  onSelectWindow,
  onSnapWindowToZone,
  onHoverZone,
  onForceWindow,
  onStopForcing,
  onCreateRuleFromWindow,
  onRefresh,
}: WindowDeckProps) {
  const [query, setQuery] = useState("")
  const [searchOpen, setSearchOpen] = useState(false)
  const [internalCollapsed, setInternalCollapsed] = useState(false)
  const searchInputRef = useRef<HTMLInputElement>(null)

  const isCollapsed = controlledCollapsed ?? internalCollapsed
  const setCollapsed = (next: boolean) => {
    if (onCollapsedChange) {
      onCollapsedChange(next)
    } else {
      setInternalCollapsed(next)
    }
  }

  const orderedAndFiltered = useMemo(() => {
    const q = query.trim().toLowerCase()
    const base = q
      ? windows.filter(
          (w) =>
            w.title.toLowerCase().includes(q) ||
            w.exeName.toLowerCase().includes(q) ||
            Boolean(w.appName && w.appName.toLowerCase().includes(q))
        )
      : windows

    return [...base].sort((a, b) => {
      if (a.isRecentTarget !== b.isRecentTarget) {
        return a.isRecentTarget ? -1 : 1
      }
      return 0
    })
  }, [windows, query])

  const zoneCount = Math.min(selectedMonitor.zones.length, 9)
  const showSearchInput = searchOpen || query.length > 0

  return (
    <section
      aria-label="Open windows"
      className={cn(
        "@container/windows flex flex-col border-t bg-card/45",
        isCollapsed ? "shrink-0" : "min-h-[132px] flex-1",
        className
      )}
    >
      {/* Compact Dock Header */}
      <div className="shrink-0 border-b border-border/60 bg-muted/20">
        <div className="mx-auto flex h-9 w-full max-w-[1680px] items-center justify-between gap-2 px-4 sm:px-5">
          <div className="flex min-w-0 items-center gap-2">
            <button
              type="button"
              onClick={() => setCollapsed(!isCollapsed)}
              aria-expanded={!isCollapsed}
              className="inline-flex items-center gap-1.5 rounded-[5px] py-0.5 pr-1.5 text-xs font-semibold text-foreground transition-colors outline-none hover:text-primary focus-visible:ring-2 focus-visible:ring-ring/60"
            >
              <ChevronDownIcon
                className={cn(
                  "size-3.5 text-muted-foreground transition-transform duration-150",
                  isCollapsed && "-rotate-90"
                )}
              />
              <span>Open Windows</span>
              <span className="rounded-full bg-muted px-1.5 py-px font-mono text-[10px] font-medium text-muted-foreground tabular-nums">
                {windows.length}
              </span>
            </button>

            {selectedWindow ? (
              <>
                <span className="hidden text-border @[460px]/windows:inline">
                  ·
                </span>
                <span className="hidden min-w-0 items-center gap-1.5 truncate text-[11px] text-muted-foreground @[460px]/windows:inline-flex">
                  <span>Click a zone above to snap</span>
                  <span className="max-w-[190px] truncate font-medium text-foreground/90">
                    {getShortWindowTitle(selectedWindow)}
                  </span>
                </span>
              </>
            ) : null}
          </div>

          <div className="flex shrink-0 items-center gap-1">
            {showSearchInput ? (
              <div className="relative flex items-center">
                <SearchIcon className="pointer-events-none absolute left-2 size-3 text-muted-foreground" />
                <input
                  ref={searchInputRef}
                  type="text"
                  value={query}
                  onChange={(e) => setQuery(e.target.value)}
                  onBlur={() => {
                    if (!query.trim()) setSearchOpen(false)
                  }}
                  onKeyDown={(e) => {
                    if (e.key === "Escape") {
                      setQuery("")
                      setSearchOpen(false)
                    }
                  }}
                  placeholder="Filter windows…"
                  aria-label="Filter open windows"
                  className="h-6 w-36 rounded-md border border-border/80 bg-background pr-6 pl-6 text-xs text-foreground placeholder:text-muted-foreground/70 focus:border-ring focus:ring-1 focus:ring-ring/50 focus:outline-none sm:w-44"
                />
                <button
                  type="button"
                  onMouseDown={(e) => e.preventDefault()}
                  onClick={() => {
                    setQuery("")
                    setSearchOpen(false)
                  }}
                  className="absolute right-1.5 inline-flex size-4 items-center justify-center rounded text-muted-foreground hover:text-foreground"
                >
                  <XIcon className="size-3" />
                  <span className="sr-only">Close filter</span>
                </button>
              </div>
            ) : windows.length > 0 ? (
              <Button
                variant="ghost"
                size="icon-xs"
                onClick={() => {
                  setCollapsed(false)
                  setSearchOpen(true)
                  requestAnimationFrame(() => searchInputRef.current?.focus())
                }}
                title="Filter open windows"
              >
                <SearchIcon />
                <span className="sr-only">Filter open windows</span>
              </Button>
            ) : null}

            {pinnedHwnd ? (
              <Button
                variant="destructive"
                size="xs"
                className="h-6"
                onClick={onStopForcing}
              >
                <OctagonXIcon data-icon="inline-start" />
                Stop Forcing
              </Button>
            ) : null}

            <Button
              variant="ghost"
              size="icon-xs"
              onClick={onRefresh}
              title="Refresh window list"
            >
              <RefreshCwIcon />
              <span className="sr-only">Refresh windows</span>
            </Button>
          </div>
        </div>
      </div>

      {/* Flexible-height Responsive Window Pill Tray (1 -> 2 -> 3 cols) */}
      {!isCollapsed ? (
        orderedAndFiltered.length === 0 ? (
          <div className="flex flex-1 items-center justify-center gap-2 px-4 py-5 text-center">
            <AppWindowIcon className="size-4 text-muted-foreground/60" />
            <p className="text-xs text-muted-foreground">
              {query
                ? "No matching open windows."
                : "No snappable desktop windows open right now."}
            </p>
          </div>
        ) : (
          <div
            onMouseLeave={() => onHoverZone(null)}
            className="min-h-0 flex-1 overflow-y-auto px-4 py-2.5 sm:px-5"
          >
            <div className="mx-auto grid w-full max-w-[1680px] grid-cols-1 gap-1.5 @[640px]/windows:grid-cols-2 @[1060px]/windows:grid-cols-3">
              {orderedAndFiltered.map((win) => {
                const isSelected = win.hwnd === selectedWindow?.hwnd
                const isOnSelectedMonitor =
                  win.monitorKey === selectedMonitor.key
                const currentZone =
                  isOnSelectedMonitor &&
                  typeof win.snappedZoneIndex === "number"
                    ? win.snappedZoneIndex
                    : null
                const shortTitle = getShortWindowTitle(win)
                const appLabel = getFriendlyAppName(win)

                return (
                  <div
                    key={win.hwnd}
                    onClick={() => onSelectWindow(win.hwnd)}
                    title={win.title}
                    className={cn(
                      "group/row relative flex h-8 cursor-pointer items-center justify-between gap-2 rounded-md border px-2.5 transition-colors",
                      isSelected
                        ? "border-primary/45 bg-primary/[0.07] ring-1 ring-primary/20"
                        : "border-border/65 bg-card/75 hover:border-border hover:bg-muted/45"
                    )}
                  >
                    {/* Left: Real App Icon + Shortened Title + Subtle App Name */}
                    <div className="flex min-w-0 flex-1 items-center gap-2">
                      <AppIconBadge
                        iconDataUrl={win.iconDataUrl}
                        appName={win.appName || shortTitle}
                        exeName={win.exeName}
                        size="sm"
                        active={isSelected}
                      />

                      <span className="truncate text-xs font-medium text-foreground">
                        {shortTitle}
                      </span>

                      {appLabel ? (
                        <span className="max-w-[84px] shrink-0 truncate text-[11px] text-muted-foreground/75">
                          {appLabel}
                        </span>
                      ) : null}
                    </div>

                    {/* Right: Compact Z1 badge at rest, quick 1..N zone strip + ⋯ menu on hover */}
                    <div
                      className="flex shrink-0 items-center gap-1"
                      onClick={(e) => e.stopPropagation()}
                    >
                      {/* Resting compact badges */}
                      <div className="flex items-center gap-1 group-hover/row:hidden group-focus-within/row:hidden">
                        {win.isPinned ? (
                          <span
                            title="Pinned borderless"
                            className="inline-flex items-center rounded bg-primary/12 p-0.5 text-primary"
                          >
                            <PinIcon className="size-2.5" />
                          </span>
                        ) : null}

                        {currentZone !== null ? (
                          <span className="rounded bg-primary/12 px-1.5 py-px font-mono text-[10px] font-semibold text-primary tabular-nums">
                            Z{currentZone + 1}
                          </span>
                        ) : win.isRecentTarget ? (
                          <span className="rounded bg-muted px-1.5 py-px text-[10px] font-medium text-muted-foreground">
                            Active
                          </span>
                        ) : null}
                      </div>

                      {/* Hover / Focus-within quick zone buttons + ⋯ menu */}
                      <div className="hidden items-center gap-1 group-hover/row:flex group-focus-within/row:flex">
                        <div
                          onMouseLeave={() => onHoverZone(null)}
                          className="inline-flex items-center divide-x divide-border overflow-hidden rounded-[4px] border bg-background shadow-2xs"
                        >
                          {Array.from({ length: zoneCount }).map((_, zIdx) => {
                            const isCurrentZone = currentZone === zIdx
                            return (
                              <button
                                key={zIdx}
                                type="button"
                                onMouseEnter={() => onHoverZone(zIdx)}
                                onClick={() =>
                                  onSnapWindowToZone(
                                    win.hwnd,
                                    zIdx,
                                    forceOnZoneClick
                                  )
                                }
                                title={`${forceOnZoneClick ? "Force borderless" : "Snap"} to Zone ${zIdx + 1}`}
                                className={cn(
                                  "inline-flex h-5 min-w-5 items-center justify-center px-1 font-mono text-[10px] font-medium tabular-nums transition-colors focus-visible:bg-primary/15 focus-visible:text-primary focus-visible:outline-none",
                                  isCurrentZone
                                    ? "bg-primary/15 text-primary"
                                    : "text-muted-foreground hover:bg-primary/12 hover:text-primary"
                                )}
                              >
                                {zIdx + 1}
                              </button>
                            )
                          })}
                        </div>

                        <DropdownMenu>
                          <DropdownMenuTrigger
                            render={
                              <Button
                                variant="ghost"
                                size="icon-xs"
                                className="size-5"
                              />
                            }
                          >
                            <MoreHorizontalIcon className="size-3.5" />
                            <span className="sr-only">
                              Actions for {win.title}
                            </span>
                          </DropdownMenuTrigger>
                          <DropdownMenuContent align="end">
                            <DropdownMenuGroup>
                              <DropdownMenuItem
                                onClick={() => onForceWindow(win.hwnd, false)}
                              >
                                <Gamepad2Icon />
                                Force Borderless (15s)
                              </DropdownMenuItem>
                              <DropdownMenuItem
                                onClick={() => onForceWindow(win.hwnd, true)}
                              >
                                <PinIcon />
                                Pin Borderless Continuously
                              </DropdownMenuItem>
                            </DropdownMenuGroup>
                            {win.exeName ? (
                              <>
                                <DropdownMenuSeparator />
                                <DropdownMenuGroup>
                                  <DropdownMenuItem
                                    onClick={() => onCreateRuleFromWindow(win)}
                                  >
                                    <SparklesIcon />
                                    Create App Rule…
                                  </DropdownMenuItem>
                                </DropdownMenuGroup>
                              </>
                            ) : null}
                          </DropdownMenuContent>
                        </DropdownMenu>
                      </div>
                    </div>
                  </div>
                )
              })}
            </div>
          </div>
        )
      ) : null}
    </section>
  )
}
