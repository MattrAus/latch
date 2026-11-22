import { useMemo, useRef, useState } from "react"
import {
  AppWindowIcon,
  CheckIcon,
  ChevronsUpDownIcon,
  FolderOpenIcon,
  PlusIcon,
  SearchIcon,
  XIcon,
} from "lucide-react"
import {
  AppIconBadge,
  formatFriendlyAppName,
  isLatchSelfExecutable,
  normalizeExeFilename,
} from "@/components/latch/app-icon"
import { Button } from "@/components/ui/button"
import {
  Popover,
  PopoverContent,
  PopoverTrigger,
} from "@/components/ui/popover"
import type { KnownAppDto } from "@/lib/bridge"
import { cn } from "@/lib/utils"

export interface AppPickerSelection {
  exeName: string
  exePath?: string | null
  appName?: string
  iconDataUrl?: string | null
}

interface AppPickerProps {
  exeName: string
  exePath: string | null
  resolvedAppName: string
  resolvedIconUrl: string | null
  isRunning: boolean
  knownApps: KnownAppDto[]
  onSelectApp: (selection: AppPickerSelection) => void
  onBrowseExecutable: () => void
}

export function AppPicker({
  exeName,
  exePath,
  resolvedAppName,
  resolvedIconUrl,
  isRunning,
  knownApps,
  onSelectApp,
  onBrowseExecutable,
}: AppPickerProps) {
  const [pickerOpen, setPickerOpen] = useState(false)
  const [query, setQuery] = useState("")
  const [activeIndex, setActiveIndex] = useState(0)
  const [anchorRowEl, setAnchorRowEl] = useState<HTMLDivElement | null>(null)
  const searchInputRef = useRef<HTMLInputElement | null>(null)
  const listContainerRef = useRef<HTMLDivElement | null>(null)

  const selectableApps = useMemo(
    () => knownApps.filter((a) => !isLatchSelfExecutable(a.exeName)),
    [knownApps]
  )

  const runningApps = useMemo(
    () => selectableApps.filter((a) => a.isRunning).slice(0, 8),
    [selectableApps]
  )

  const filteredApps = useMemo(() => {
    const q = query.trim().toLowerCase()
    if (!q) {
      return selectableApps
    }
    return selectableApps.filter(
      (a) =>
        a.appName.toLowerCase().includes(q) ||
        a.exeName.toLowerCase().includes(q)
    )
  }, [selectableApps, query])

  const customCandidateExe = useMemo(() => {
    const normalized = normalizeExeFilename(query)
    if (!normalized || isLatchSelfExecutable(normalized)) return null
    const exactExists = filteredApps.some(
      (a) => a.exeName.toLowerCase() === normalized.toLowerCase()
    )
    return exactExists ? null : normalized
  }, [query, filteredApps])

  const hasSelection = Boolean(exeName.trim())
  const displayAppName =
    resolvedAppName.trim() || formatFriendlyAppName(exeName)

  const commitSelection = (sel: AppPickerSelection) => {
    onSelectApp(sel)
    setQuery("")
    setPickerOpen(false)
  }

  const scrollOptionIntoView = (idx: number) => {
    requestAnimationFrame(() => {
      listContainerRef.current
        ?.querySelector<HTMLElement>(`[data-picker-idx="${idx}"]`)
        ?.scrollIntoView({ block: "nearest" })
    })
  }

  const totalOptions =
    filteredApps.length + (customCandidateExe !== null ? 1 : 0)

  const showGroupedSections = !query.trim() && filteredApps.length > 0
  const firstNonRunningIndex = useMemo(() => {
    if (!showGroupedSections) return -1
    return filteredApps.findIndex((a) => !a.isRunning)
  }, [filteredApps, showGroupedSections])

  return (
    <div className="flex w-full min-w-0 max-w-full flex-col gap-1.5">
      <Popover
        open={pickerOpen}
        onOpenChange={(nextOpen) => {
          setPickerOpen(nextOpen)
          if (nextOpen) {
            setActiveIndex(0)
            requestAnimationFrame(() => {
              searchInputRef.current?.focus()
            })
          } else {
            setQuery("")
          }
        }}
      >
        {/* Compact Selector Trigger + Native Browse Button */}
        <div
          ref={setAnchorRowEl}
          className="flex w-full min-w-0 items-center gap-2"
        >
          <PopoverTrigger
            render={
              <button
                type="button"
                title={
                  hasSelection
                    ? exePath
                      ? `${displayAppName} — ${exeName} (${exePath})`
                      : `${displayAppName} — ${exeName}`
                    : "Choose a running or installed application or game"
                }
                className={cn(
                  "flex h-9 min-w-0 flex-1 cursor-pointer items-center justify-between gap-2.5 overflow-hidden rounded-lg border px-2.5 text-left shadow-2xs transition-colors outline-none focus-visible:border-ring focus-visible:ring-2 focus-visible:ring-ring/50",
                  hasSelection
                    ? "border-border/85 bg-card/85 hover:border-primary/45 hover:bg-muted/35"
                    : "border-input bg-card/70 text-muted-foreground hover:border-primary/45 hover:bg-muted/35 hover:text-foreground",
                  pickerOpen && "border-primary/60 ring-2 ring-ring/25"
                )}
              />
            }
          >
            {hasSelection ? (
              <div className="flex min-w-0 flex-1 items-center gap-2 overflow-hidden">
                <AppIconBadge
                  iconDataUrl={resolvedIconUrl}
                  appName={displayAppName}
                  exeName={exeName}
                  size="sm"
                  active
                />
                <span className="min-w-0 truncate text-[13px] font-semibold text-foreground">
                  {displayAppName}
                </span>
                {isRunning ? (
                  <span className="inline-flex shrink-0 items-center gap-1 rounded-[4px] border border-primary/25 bg-primary/10 px-1.5 py-px text-[10px] font-medium text-primary">
                    <span
                      aria-hidden="true"
                      className="size-1.5 rounded-full bg-primary"
                    />
                    Open
                  </span>
                ) : null}
                <span className="min-w-0 shrink truncate font-mono text-[11px] text-muted-foreground">
                  {exeName}
                </span>
              </div>
            ) : (
              <div className="flex min-w-0 flex-1 items-center gap-2 overflow-hidden">
                <span
                  aria-hidden="true"
                  className="inline-flex size-5 shrink-0 items-center justify-center rounded-[4px] border border-border/80 bg-muted/60 text-muted-foreground"
                >
                  <AppWindowIcon className="size-3" />
                </span>
                <span className="truncate text-xs font-medium">
                  Choose an application or game…
                </span>
              </div>
            )}

            <ChevronsUpDownIcon className="size-3.5 shrink-0 text-muted-foreground" />
          </PopoverTrigger>

          <Button
            type="button"
            variant="outline"
            size="sm"
            className="h-9 shrink-0 px-2.5 text-xs"
            onClick={() => {
              setPickerOpen(false)
              setQuery("")
              onBrowseExecutable()
            }}
            title="Browse for any application or game .exe on disk"
          >
            <FolderOpenIcon data-icon="inline-start" />
            Browse .exe…
          </Button>
        </div>

        {/* Floating Searchable App & Game Dropdown */}
        <PopoverContent
          anchor={anchorRowEl}
          positionMethod="fixed"
          align="start"
          side="bottom"
          sideOffset={6}
          collisionPadding={12}
          onKeyDown={(e) => {
            if (e.key === "Escape") {
              e.preventDefault()
              e.stopPropagation()
              setPickerOpen(false)
              setQuery("")
            }
          }}
          className="w-(--anchor-width) min-w-[290px] max-w-[min(560px,calc(100vw-1.5rem))] gap-0 overflow-hidden rounded-lg p-0 shadow-lg"
        >
          {/* Sticky Search Input */}
          <div className="flex items-center border-b border-border/75 bg-popover p-2">
            <div className="relative flex min-w-0 flex-1 items-center">
              <SearchIcon className="pointer-events-none absolute left-2.5 size-3.5 text-muted-foreground" />
              <input
                ref={searchInputRef}
                type="text"
                value={query}
                onChange={(e) => {
                  setQuery(e.target.value)
                  setActiveIndex(0)
                }}
                onKeyDown={(e) => {
                  if (e.key === "ArrowDown" && totalOptions > 0) {
                    e.preventDefault()
                    const next = (activeIndex + 1) % totalOptions
                    setActiveIndex(next)
                    scrollOptionIntoView(next)
                  } else if (e.key === "ArrowUp" && totalOptions > 0) {
                    e.preventDefault()
                    const next =
                      (activeIndex - 1 + totalOptions) % totalOptions
                    setActiveIndex(next)
                    scrollOptionIntoView(next)
                  } else if (e.key === "Enter") {
                    e.preventDefault()
                    if (activeIndex < filteredApps.length) {
                      const chosen = filteredApps[activeIndex]
                      if (chosen) {
                        commitSelection({
                          exeName: chosen.exeName,
                          exePath: chosen.exePath,
                          appName: chosen.appName,
                          iconDataUrl: chosen.iconDataUrl,
                        })
                        return
                      }
                    }
                    if (customCandidateExe) {
                      commitSelection({
                        exeName: customCandidateExe,
                        appName: formatFriendlyAppName(customCandidateExe),
                      })
                    }
                  }
                }}
                placeholder="Search apps & games, or type an .exe name…"
                aria-label="Search applications or enter executable name"
                className="h-8 w-full rounded-md border border-input bg-background pr-7 pl-8 text-xs text-foreground placeholder:text-muted-foreground/75 focus:border-ring focus:ring-2 focus:ring-ring/40 focus:outline-none"
              />
              {query ? (
                <button
                  type="button"
                  onClick={() => {
                    setQuery("")
                    setActiveIndex(0)
                    searchInputRef.current?.focus()
                  }}
                  className="absolute right-2 inline-flex size-4 items-center justify-center rounded text-muted-foreground hover:text-foreground"
                >
                  <XIcon className="size-3" />
                  <span className="sr-only">Clear search</span>
                </button>
              ) : null}
            </div>
          </div>

          {/* Wheel-Scrollable Running + Installed Apps List */}
          <div
            ref={listContainerRef}
            className="max-h-[min(264px,calc(var(--available-height,320px)-52px))] min-w-0 overflow-x-hidden overflow-y-auto overscroll-contain p-1.5 [scrollbar-width:thin]"
          >
            {filteredApps.map((app, idx) => {
              const isCurrent =
                exeName.toLowerCase() === app.exeName.toLowerCase()
              const isHighlighted = idx === activeIndex
              const showRunningHeader =
                showGroupedSections && idx === 0 && app.isRunning
              const showInstalledHeader =
                showGroupedSections && idx === firstNonRunningIndex

              return (
                <div key={app.exeName}>
                  {showRunningHeader ? (
                    <div className="px-2 pt-0.5 pb-1 text-[10px] font-medium tracking-wide text-muted-foreground uppercase">
                      Open Right Now
                    </div>
                  ) : null}

                  {showInstalledHeader ? (
                    <div
                      className={cn(
                        "px-2 pb-1 text-[10px] font-medium tracking-wide text-muted-foreground uppercase",
                        idx > 0 ? "mt-1.5 border-t border-border/60 pt-2" : "pt-0.5"
                      )}
                    >
                      Installed &amp; Discovered
                    </div>
                  ) : null}

                  <button
                    type="button"
                    data-picker-idx={idx}
                    onMouseEnter={() => setActiveIndex(idx)}
                    onClick={() =>
                      commitSelection({
                        exeName: app.exeName,
                        exePath: app.exePath,
                        appName: app.appName,
                        iconDataUrl: app.iconDataUrl,
                      })
                    }
                    className={cn(
                      "flex w-full min-w-0 cursor-pointer items-center justify-between gap-2 overflow-hidden rounded-[5px] px-2 py-1.5 text-left text-xs transition-colors outline-none",
                      isHighlighted
                        ? "bg-accent text-accent-foreground"
                        : "text-foreground hover:bg-accent/60"
                    )}
                  >
                    <div className="flex min-w-0 flex-1 items-center gap-2 overflow-hidden">
                      <AppIconBadge
                        iconDataUrl={app.iconDataUrl}
                        appName={app.appName}
                        exeName={app.exeName}
                        size="sm"
                        active={isCurrent}
                      />
                      <span className="min-w-0 flex-1 truncate font-medium">
                        {app.appName}
                      </span>
                      <span
                        className="hidden min-w-0 max-w-[42%] truncate font-mono text-[11px] text-muted-foreground sm:inline"
                        title={app.exeName}
                      >
                        {app.exeName}
                      </span>
                    </div>

                    <div className="flex shrink-0 items-center gap-1.5">
                      {app.isRunning ? (
                        <span className="rounded-[4px] bg-primary/10 px-1.5 py-px text-[10px] font-medium text-primary">
                          Open
                        </span>
                      ) : null}
                      {isCurrent ? (
                        <CheckIcon className="size-3.5 text-primary" />
                      ) : null}
                    </div>
                  </button>
                </div>
              )
            })}

            {customCandidateExe ? (
              <button
                type="button"
                data-picker-idx={filteredApps.length}
                onMouseEnter={() => setActiveIndex(filteredApps.length)}
                onClick={() =>
                  commitSelection({
                    exeName: customCandidateExe,
                    appName: formatFriendlyAppName(customCandidateExe),
                  })
                }
                className={cn(
                  "flex w-full cursor-pointer items-center justify-between gap-2 rounded-[5px] px-2 py-1.5 text-left text-xs transition-colors outline-none",
                  activeIndex === filteredApps.length
                    ? "bg-accent text-accent-foreground"
                    : "text-foreground hover:bg-accent/60"
                )}
              >
                <div className="flex min-w-0 items-center gap-2">
                  <span className="inline-flex size-5 shrink-0 items-center justify-center rounded-[4px] border border-primary/40 bg-primary/10 text-primary">
                    <PlusIcon className="size-3" />
                  </span>
                  <span className="truncate font-medium">
                    Use executable{" "}
                    <span className="font-mono text-primary">
                      {customCandidateExe}
                    </span>
                  </span>
                </div>
                <span className="shrink-0 text-[10px] text-muted-foreground">
                  Custom .exe
                </span>
              </button>
            ) : null}

            {filteredApps.length === 0 && !customCandidateExe ? (
              <div className="px-2 py-5 text-center text-xs text-muted-foreground">
                Type an executable name (like{" "}
                <span className="font-mono">eldenring.exe</span>) or click{" "}
                <span className="font-medium text-foreground">
                  Browse .exe…
                </span>
              </div>
            ) : null}
          </div>
        </PopoverContent>
      </Popover>

      {/* Single-line 1-click Running Apps Strip when no app is chosen yet */}
      {!hasSelection && runningApps.length > 0 ? (
        <div className="scrollbar-none flex min-w-0 items-center gap-1.5 overflow-x-auto py-0.5">
          <span className="shrink-0 text-[10px] font-medium tracking-wide text-muted-foreground uppercase">
            Open now:
          </span>
          {runningApps.map((app) => (
            <button
              key={app.exeName}
              type="button"
              onClick={() =>
                commitSelection({
                  exeName: app.exeName,
                  exePath: app.exePath,
                  appName: app.appName,
                  iconDataUrl: app.iconDataUrl,
                })
              }
              title={`Select ${app.appName} (${app.exeName})`}
              className="inline-flex h-6.5 shrink-0 cursor-pointer items-center gap-1.5 rounded-md border border-border/80 bg-card/75 px-2 text-[11px] font-medium text-foreground/90 transition-colors outline-none hover:border-primary/45 hover:bg-muted/65 hover:text-foreground focus-visible:ring-2 focus-visible:ring-ring/60"
            >
              <AppIconBadge
                iconDataUrl={app.iconDataUrl}
                appName={app.appName}
                exeName={app.exeName}
                size="xs"
              />
              <span className="max-w-[130px] truncate">{app.appName}</span>
            </button>
          ))}
        </div>
      ) : null}
    </div>
  )
}
