import { useCallback, useEffect, useMemo, useRef, useState } from "react"
import {
  AppWindowIcon,
  ClipboardPasteIcon,
  CopyIcon,
  DownloadIcon,
  EyeIcon,
  HomeIcon,
  LayoutGridIcon,
  MoreHorizontalIcon,
  PencilIcon,
  PlusIcon,
  SaveIcon,
  SparklesIcon,
  Trash2Icon,
  UnlinkIcon,
  UploadIcon,
} from "lucide-react"
import { toast } from "sonner"
import {
  formatFriendlyAppName,
  isLatchSelfExecutable,
} from "@/components/latch/app-icon"
import {
  AppPicker,
  type AppPickerSelection,
} from "@/components/latch/app-picker"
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
import {
  DropdownMenu,
  DropdownMenuContent,
  DropdownMenuGroup,
  DropdownMenuItem,
  DropdownMenuSeparator,
  DropdownMenuTrigger,
} from "@/components/ui/dropdown-menu"
import { Field, FieldGroup, FieldLabel } from "@/components/ui/field"
import { Input } from "@/components/ui/input"
import {
  Select,
  SelectContent,
  SelectGroup,
  SelectItem,
  SelectLabel,
  SelectSeparator,
  SelectTrigger,
  SelectValue,
} from "@/components/ui/select"
import {
  sendCommand,
  subscribeHostEvents,
  type AppRuleItemDto,
  type KnownAppDto,
  type OpenWindowDto,
  type PresetItemDto,
  type WorkspaceProfileDto,
  type ZoneDto,
} from "@/lib/bridge"
import { cn } from "@/lib/utils"

const DWELL_PREVIEW_DELAY_MS = 1200
const SCRATCH_TEMPLATE_VALUE = "__scratch__"

interface PresetGalleryProps {
  presets: PresetItemDto[]
  activePresetName: string
  previewPresetName?: string | null
  activeZones?: ZoneDto[]
  monitorWidth?: number
  monitorHeight?: number
  className?: string
  onApplyPreset: (name: string) => void
  onPreviewPreset?: (name: string) => void
  onClearPreviewPreset?: () => void
  onCreatePreset: (
    name: string,
    templatePresetName: string,
    openEditor: boolean
  ) => void
  onDuplicatePreset: (name: string, openEditor: boolean) => void
  onRenamePreset: (oldName: string, newName: string) => void
  onEditPresetZones: (name: string) => void
  onEditActiveZones?: () => void
  onDeletePreset: (name: string) => void
  rules?: AppRuleItemDto[]
  knownApps?: KnownAppDto[]
  windows?: OpenWindowDto[]
  monitorKey?: string
  defaultLayoutName?: string | null
  onSetDefaultLayout?: (presetName: string | null) => void
  onSaveRule?: (rule: AppRuleItemDto, originalExeName?: string) => void
  onRemoveRule?: (exeName: string) => void
  workspaceProfiles?: WorkspaceProfileDto[]
}

interface DisplayPresetCardItem extends PresetItemDto {
  isAdHocActive?: boolean
}

/**
 * First-class visual Layout Gallery beneath the Primary Display stage.
 * Renders proportional zone wireframes in a container-responsive grid with ~1.2s dwell-hover preview.
 */
export function PresetGallery({
  presets,
  activePresetName,
  previewPresetName = null,
  activeZones,
  monitorWidth,
  monitorHeight,
  className,
  onApplyPreset,
  onPreviewPreset,
  onClearPreviewPreset,
  onCreatePreset,
  onDuplicatePreset,
  onRenamePreset,
  onEditPresetZones,
  onEditActiveZones,
  onDeletePreset,
  rules = [],
  knownApps = [],
  windows = [],
  monitorKey,
  defaultLayoutName = null,
  onSetDefaultLayout,
  onSaveRule,
  onRemoveRule,
  workspaceProfiles = [],
}: PresetGalleryProps) {
  const importInputRef = useRef<HTMLInputElement>(null)
  const [pasteOpen, setPasteOpen] = useState(false)
  const [pasteJson, setPasteJson] = useState("")
  const [workspaceSaveOpen, setWorkspaceSaveOpen] = useState(false)
  const [workspaceSaveName, setWorkspaceSaveName] = useState("Coding")
  const [workspaceDeleteTarget, setWorkspaceDeleteTarget] = useState<
    string | null
  >(null)
  const [createOpen, setCreateOpen] = useState(false)
  const [newName, setNewName] = useState("")
  const [templateName, setTemplateName] = useState(SCRATCH_TEMPLATE_VALUE)

  const [renameTarget, setRenameTarget] = useState<string | null>(null)
  const [renameDraft, setRenameDraft] = useState("")

  const [deleteTarget, setDeleteTarget] = useState<string | null>(null)
  const [openMenuCardKey, setOpenMenuCardKey] = useState<string | null>(null)
  const [activatePresetName, setActivatePresetName] = useState<string | null>(
    null
  )
  const [activateSelection, setActivateSelection] =
    useState<AppPickerSelection | null>(null)
  const [galleryFilter, setGalleryFilter] = useState<
    "all" | "custom" | "compact" | "dense"
  >("all")

  const dwellTimerRef = useRef<number | null>(null)
  const activePreviewRef = useRef<boolean>(false)

  const clearDwellTimer = useCallback(() => {
    if (dwellTimerRef.current !== null) {
      window.clearTimeout(dwellTimerRef.current)
      dwellTimerRef.current = null
    }
  }, [])

  const cancelDwellAndPreview = useCallback(() => {
    clearDwellTimer()
    if (activePreviewRef.current) {
      activePreviewRef.current = false
      onClearPreviewPreset?.()
    }
  }, [clearDwellTimer, onClearPreviewPreset])

  useEffect(() => {
    return () => {
      if (dwellTimerRef.current !== null) {
        window.clearTimeout(dwellTimerRef.current)
        dwellTimerRef.current = null
      }
      if (activePreviewRef.current) {
        activePreviewRef.current = false
        onClearPreviewPreset?.()
      }
    }
  }, [onClearPreviewPreset])

  const templateItems = useMemo(
    () => [
      { label: "Start From Scratch", value: SCRATCH_TEMPLATE_VALUE },
      ...presets.map((p) => ({ label: p.name, value: p.name })),
    ],
    [presets]
  )

  // Ensure custom layouts and any unsaved active layout (e.g. Aspect Columns) are visible up front
  const orderedCards = useMemo<DisplayPresetCardItem[]>(() => {
    const normalizedActive = activePresetName.trim().toLowerCase()
    const hasMatchingPreset = presets.some(
      (p) => p.name.trim().toLowerCase() === normalizedActive
    )

    const customPresets = presets.filter((p) => p.isCustom)
    const builtinPresets = presets.filter((p) => !p.isCustom)
    const combined: DisplayPresetCardItem[] = [
      ...customPresets,
      ...builtinPresets,
    ]

    if (
      !hasMatchingPreset &&
      activeZones &&
      activeZones.length > 0 &&
      monitorWidth &&
      monitorHeight
    ) {
      const safeW = Math.max(1, monitorWidth)
      const safeH = Math.max(1, monitorHeight)
      combined.unshift({
        name: activePresetName || "Current Layout",
        isCustom: false,
        isAdHocActive: true,
        zoneCount: activeZones.length,
        boxes: activeZones.map((z) => ({
          x: (z.x / safeW) * 100,
          y: (z.y / safeH) * 100,
          width: (z.width / safeW) * 100,
          height: (z.height / safeH) * 100,
        })),
      })
    }

    return combined
  }, [presets, activePresetName, activeZones, monitorWidth, monitorHeight])

  const customCount = useMemo(
    () => orderedCards.filter((c) => c.isCustom || c.isAdHocActive).length,
    [orderedCards]
  )

  const filteredCards = useMemo(() => {
    switch (galleryFilter) {
      case "all":
        return orderedCards
      case "custom":
        return orderedCards.filter((c) => c.isCustom || c.isAdHocActive)
      case "compact":
        return orderedCards.filter((c) => c.zoneCount <= 3)
      case "dense":
        return orderedCards.filter((c) => c.zoneCount >= 4)
      default: {
        const _exhaustive: never = galleryFilter
        return _exhaustive
      }
    }
  }, [galleryFilter, orderedCards])

  const openCreateDialog = (suggestedName = "", fromActive = false) => {
    cancelDwellAndPreview()
    setNewName(suggestedName)
    if (fromActive) {
      const matchingPreset = presets.find(
        (p) => p.name.toLowerCase() === activePresetName.toLowerCase()
      )
      setTemplateName(matchingPreset?.name ?? SCRATCH_TEMPLATE_VALUE)
    } else {
      setTemplateName(SCRATCH_TEMPLATE_VALUE)
    }
    setCreateOpen(true)
  }

  const submitCreate = (openEditor: boolean) => {
    cancelDwellAndPreview()
    const trimmed = newName.trim() || "Custom Layout"
    onCreatePreset(trimmed, templateName, openEditor)
    setCreateOpen(false)
  }

  const hybridKnownApps = useMemo<KnownAppDto[]>(() => {
    const byExe = new Map<string, KnownAppDto>()
    for (const app of knownApps) {
      if (!app.exeName || isLatchSelfExecutable(app.exeName)) continue
      byExe.set(app.exeName.toLowerCase(), app)
    }
    for (const win of windows) {
      if (!win.exeName || isLatchSelfExecutable(win.exeName)) continue
      const key = win.exeName.toLowerCase()
      const existing = byExe.get(key)
      byExe.set(key, {
        exeName: win.exeName,
        appName: formatFriendlyAppName(
          win.exeName,
          win.appName || existing?.appName || win.title
        ),
        exePath: win.exePath ?? existing?.exePath ?? null,
        iconDataUrl: win.iconDataUrl ?? existing?.iconDataUrl ?? null,
        isRunning: true,
        source: existing?.source ?? "window",
      })
    }
    return [...byExe.values()].sort((a, b) => {
      if (a.isRunning !== b.isRunning) return a.isRunning ? -1 : 1
      return a.appName.localeCompare(b.appName)
    })
  }, [knownApps, windows])

  const rulesForActivatePreset = useMemo(() => {
    if (!activatePresetName) return []
    const target = activatePresetName.trim().toLowerCase()
    return rules.filter(
      (r) => r.presetName.trim().toLowerCase() === target
    )
  }, [rules, activatePresetName])

  const openActivateDialog = (presetName: string) => {
    cancelDwellAndPreview()
    setOpenMenuCardKey(null)
    setActivatePresetName(presetName)
    setActivateSelection(null)
  }

  const submitActivateBinding = () => {
    if (!activatePresetName || !activateSelection?.exeName || !onSaveRule) {
      return
    }

    onSaveRule({
      exeName: activateSelection.exeName,
      exePath: activateSelection.exePath ?? null,
      appName: activateSelection.appName,
      iconDataUrl: activateSelection.iconDataUrl ?? null,
      presetName: activatePresetName,
      monitorKey: monitorKey ?? null,
      targetZoneIndex: null,
      forceSeconds: null,
      snapMode: "none",
      flash: true,
      restoreOnClose: true,
    })
    setActivatePresetName(null)
    setActivateSelection(null)
  }

  const dispatchImportJson = useCallback((text: string) => {
    try {
      const parsed = JSON.parse(text) as { schema?: string; type?: string }
      if (parsed.schema === "latch-layout/v1") {
        sendCommand({ type: "importLayouts", json: text })
        return
      }

      if (
        parsed.type === "columns" ||
        parsed.type === "rows" ||
        parsed.type === "grid" ||
        (Array.isArray(parsed) &&
          parsed.some(
            (item) =>
              item &&
              typeof item === "object" &&
              "type" in item &&
              typeof (item as { type?: string }).type === "string"
          ))
      ) {
        sendCommand({ type: "importFancyZones", json: text })
        return
      }

      toast.error("Unrecognized layout JSON (latch-layout/v1 or FancyZones).")
    } catch {
      toast.error("Invalid layout JSON.")
    }
  }, [])

  useEffect(() => {
    return subscribeHostEvents((evt) => {
      if (evt.type === "layoutExport") {
        void navigator.clipboard
          .writeText(evt.json)
          .then(() => toast.success("Layout package copied to clipboard."))
          .catch(() => toast.info("Layout exported — clipboard copy blocked."))
      }
    })
  }, [])

  useEffect(() => {
    if (!activatePresetName) {
      return
    }

    return subscribeHostEvents((evt) => {
      if (evt.type !== "exePicked") {
        return
      }
      if (isLatchSelfExecutable(evt.exeName)) {
        toast.error("Latch cannot target itself with a launch rule")
        return
      }

      setActivateSelection({
        exeName: evt.exeName,
        exePath: evt.exePath,
        appName: evt.appName,
        iconDataUrl: evt.iconDataUrl,
      })
    })
  }, [activatePresetName])

  const openRenameDialog = (presetName: string) => {
    cancelDwellAndPreview()
    setRenameTarget(presetName)
    setRenameDraft(presetName)
  }

  const submitRename = () => {
    if (!renameTarget) return
    const next = renameDraft.trim()
    if (next && next !== renameTarget) {
      onRenamePreset(renameTarget, next)
    }
    setRenameTarget(null)
  }

  return (
    <>
      <section
        aria-label="Layouts"
        onPointerLeave={cancelDwellAndPreview}
        className={cn(
          "@container/layouts border-t bg-card/55",
          className
        )}
      >
        <div className="mx-auto flex w-full max-w-[1680px] flex-col gap-2.5 px-4 py-3 sm:px-5">
          {/* Section Header */}
          <div className="flex flex-wrap items-center justify-between gap-2">
            <div className="flex min-w-0 flex-wrap items-center gap-2">
              <div className="flex items-center gap-1.5">
                <h2 className="text-xs font-semibold tracking-tight text-foreground">
                  Layouts
                </h2>
                <span className="rounded-full bg-muted px-1.5 py-px font-mono text-[10px] font-medium text-muted-foreground tabular-nums">
                  {presets.length}
                </span>
              </div>

              {orderedCards.length > 6 ? (
                <div
                  role="group"
                  aria-label="Filter layouts"
                  className="inline-flex items-center gap-0.5 rounded-md border border-border/75 bg-muted/35 p-0.5"
                >
                  {(
                    [
                      { id: "all", label: "All", show: true },
                      {
                        id: "custom",
                        label: `Custom (${customCount})`,
                        show: customCount > 0,
                      },
                      { id: "compact", label: "1–3 zones", show: true },
                      { id: "dense", label: "4+ zones", show: true },
                    ] as const
                  )
                    .filter((tab) => tab.show)
                    .map((tab) => {
                      const selected = galleryFilter === tab.id
                      return (
                        <button
                          key={tab.id}
                          type="button"
                          aria-pressed={selected}
                          onClick={() => setGalleryFilter(tab.id)}
                          className={cn(
                            "rounded-[4px] px-2 py-0.5 text-[11px] font-medium transition-colors outline-none focus-visible:ring-2 focus-visible:ring-ring/60",
                            selected
                              ? "bg-background text-foreground shadow-2xs"
                              : "text-muted-foreground hover:text-foreground"
                          )}
                        >
                          {tab.label}
                        </button>
                      )
                    })}
                </div>
              ) : null}

              {previewPresetName ? (
                <span className="inline-flex min-w-0 items-center gap-1 rounded-full border border-dashed border-primary/45 bg-primary/[0.08] px-2 py-0.5 text-[11px] font-medium text-primary">
                  <EyeIcon className="size-3 shrink-0" />
                  <span className="max-w-[180px] truncate">
                    Preview: {previewPresetName}
                  </span>
                </span>
              ) : null}
            </div>

            <div className="flex flex-wrap items-center gap-1.5">
              <DropdownMenu>
                <DropdownMenuTrigger
                  render={
                    <Button
                      variant="outline"
                      size="xs"
                      className="h-7 px-2.5 text-xs"
                      title="Save or restore open windows in zones"
                    />
                  }
                >
                  Workspaces
                </DropdownMenuTrigger>
                <DropdownMenuContent align="end" className="min-w-[14rem]">
                  <DropdownMenuGroup>
                    <DropdownMenuItem
                      onClick={() => {
                        setWorkspaceSaveName(
                          workspaceProfiles[0]?.name ?? "Coding"
                        )
                        setWorkspaceSaveOpen(true)
                      }}
                    >
                      <SaveIcon className="size-3.5" />
                      Save current…
                    </DropdownMenuItem>
                  </DropdownMenuGroup>
                  {workspaceProfiles.length > 0 ? (
                    <>
                      <DropdownMenuSeparator />
                      <DropdownMenuGroup>
                        {workspaceProfiles.map((profile) => (
                          <DropdownMenuItem
                            key={profile.name}
                            className="justify-between gap-2"
                            onClick={() => {
                              sendCommand({
                                type: "restoreWorkspaceProfile",
                                name: profile.name,
                              })
                              toast(`Restoring “${profile.name}”…`)
                            }}
                          >
                            <span className="min-w-0 truncate">
                              Restore {profile.name}
                            </span>
                            <button
                              type="button"
                              className="inline-flex size-5 shrink-0 items-center justify-center rounded text-muted-foreground hover:bg-destructive/15 hover:text-destructive"
                              title={`Delete ${profile.name}`}
                              onClick={(e) => {
                                e.preventDefault()
                                e.stopPropagation()
                                setWorkspaceDeleteTarget(profile.name)
                              }}
                            >
                              <Trash2Icon className="size-3" />
                            </button>
                          </DropdownMenuItem>
                        ))}
                      </DropdownMenuGroup>
                    </>
                  ) : (
                    <>
                      <DropdownMenuSeparator />
                      <div className="px-2 py-1.5 text-[11px] text-muted-foreground">
                        No saved workspaces yet
                      </div>
                    </>
                  )}
                </DropdownMenuContent>
              </DropdownMenu>

              <Button
                variant="outline"
                size="xs"
                className="h-7 shrink-0 px-2.5 text-xs"
                onClick={() => openCreateDialog()}
              >
                <PlusIcon data-icon="inline-start" />
                New Layout
              </Button>

              <DropdownMenu>
                <DropdownMenuTrigger
                  render={
                    <Button
                      variant="ghost"
                      size="icon-xs"
                      aria-label="Import or export layouts"
                      title="Import or export layouts"
                      className="size-7 text-muted-foreground hover:text-foreground"
                    />
                  }
                >
                  <MoreHorizontalIcon className="size-4" />
                </DropdownMenuTrigger>
                <DropdownMenuContent align="end" className="min-w-[12.5rem]">
                  <DropdownMenuGroup>
                    <DropdownMenuItem
                      onClick={() => importInputRef.current?.click()}
                    >
                      <UploadIcon className="size-3.5" />
                      Import from JSON file…
                    </DropdownMenuItem>
                    <DropdownMenuItem
                      onClick={() => {
                        setPasteJson("")
                        setPasteOpen(true)
                      }}
                    >
                      <ClipboardPasteIcon className="size-3.5" />
                      Paste layout JSON…
                    </DropdownMenuItem>
                  </DropdownMenuGroup>
                  <DropdownMenuSeparator />
                  <DropdownMenuGroup>
                    <DropdownMenuItem
                      onClick={() => sendCommand({ type: "exportLayouts" })}
                    >
                      <DownloadIcon className="size-3.5" />
                      Export custom layouts
                    </DropdownMenuItem>
                  </DropdownMenuGroup>
                </DropdownMenuContent>
              </DropdownMenu>
            </div>
            <input
              ref={importInputRef}
              type="file"
              accept="application/json,.json"
              className="hidden"
              onChange={(e) => {
                const file = e.target.files?.[0]
                if (!file) return
                const reader = new FileReader()
                reader.onload = () => {
                  dispatchImportJson(String(reader.result ?? ""))
                  e.target.value = ""
                }
                reader.readAsText(file)
              }}
            />
          </div>

          {/* Container-Responsive Visual Layout Grid */}
          <div className="grid grid-cols-2 gap-2.5 @[520px]/layouts:grid-cols-3 @[740px]/layouts:grid-cols-4 @[960px]/layouts:grid-cols-5 @[1240px]/layouts:grid-cols-6">
            {filteredCards.map((preset) => {
              const cardKey = preset.isAdHocActive
                ? `__adhoc_${preset.name}`
                : preset.name
              const isActive =
                Boolean(preset.isAdHocActive) ||
                preset.name.trim().toLowerCase() ===
                  activePresetName.trim().toLowerCase()
              const isPreviewing =
                !isActive &&
                !preset.isAdHocActive &&
                previewPresetName !== null &&
                preset.name.trim().toLowerCase() ===
                  previewPresetName.trim().toLowerCase()
              const isMenuOpen = openMenuCardKey === cardKey
              const isDefault =
                !preset.isAdHocActive &&
                defaultLayoutName != null &&
                defaultLayoutName !== "" &&
                preset.name.trim().toLowerCase() ===
                  defaultLayoutName.trim().toLowerCase()

              return (
                <div
                  key={cardKey}
                  onPointerEnter={() => {
                    clearDwellTimer()
                    if (
                      isActive ||
                      preset.isAdHocActive ||
                      openMenuCardKey !== null ||
                      createOpen ||
                      renameTarget !== null ||
                      deleteTarget !== null
                    ) {
                      return
                    }

                    dwellTimerRef.current = window.setTimeout(() => {
                      dwellTimerRef.current = null
                      activePreviewRef.current = true
                      onPreviewPreset?.(preset.name)
                    }, DWELL_PREVIEW_DELAY_MS)
                  }}
                  onPointerLeave={() => {
                    cancelDwellAndPreview()
                  }}
                  onContextMenu={(e) => {
                    if (preset.isAdHocActive) {
                      return
                    }
                    e.preventDefault()
                    cancelDwellAndPreview()
                    setOpenMenuCardKey(cardKey)
                  }}
                  className={cn(
                    "group/preset relative flex flex-col gap-2 rounded-lg border p-2.5 transition-all duration-150",
                    isActive
                      ? "border-primary bg-primary/[0.08] shadow-2xs ring-1 ring-primary/30"
                      : isPreviewing
                        ? "border-primary/70 bg-primary/[0.06] ring-1 ring-primary/35"
                        : "border-border/80 bg-card/85 hover:border-primary/45 hover:bg-muted/35"
                  )}
                >
                  {/* Full-card accessible action button */}
                  <button
                    type="button"
                    onClick={() => {
                      cancelDwellAndPreview()
                      if (!preset.isAdHocActive) {
                        onApplyPreset(preset.name)
                      } else if (onEditActiveZones) {
                        onEditActiveZones()
                      }
                    }}
                    aria-label={`${preset.name} (${preset.zoneCount} ${preset.zoneCount === 1 ? "zone" : "zones"})`}
                    title={`${preset.name} (${preset.zoneCount} ${preset.zoneCount === 1 ? "zone" : "zones"})${!isActive ? " — hover briefly to preview, click to switch" : ""}`}
                    className="absolute inset-0 z-0 cursor-pointer rounded-lg outline-none focus-visible:ring-2 focus-visible:ring-ring/60"
                  />

                  {/* Large, crisp proportional zone diagram */}
                  <div
                    className={cn(
                      "pointer-events-none relative z-10 h-14 w-full overflow-hidden rounded-[6px] border p-1 transition-colors",
                      isActive
                        ? "border-primary/45 bg-background/95"
                        : isPreviewing
                          ? "border-primary/50 bg-background"
                          : "border-border/85 bg-background/75 group-hover/preset:border-primary/35 group-hover/preset:bg-background"
                    )}
                  >
                    <div className="relative size-full">
                      {preset.boxes.map((box, idx) => {
                        const showZoneNum =
                          box.width >= 18 && box.height >= 28
                        return (
                          <div
                            key={idx}
                            style={{
                              left: `${box.x}%`,
                              top: `${box.y}%`,
                              width: `${box.width}%`,
                              height: `${box.height}%`,
                            }}
                            className="absolute p-[1.5px]"
                          >
                            <div
                              className={cn(
                                "flex size-full items-center justify-center rounded-[3px] border transition-colors",
                                isActive
                                  ? "border-primary/65 bg-primary/20 text-primary"
                                  : isPreviewing
                                    ? "border-primary/60 bg-primary/18 text-primary"
                                    : "border-foreground/15 bg-muted/65 text-muted-foreground/65 group-hover/preset:border-primary/45 group-hover/preset:bg-primary/14 group-hover/preset:text-primary"
                              )}
                            >
                              {showZoneNum ? (
                                <span className="font-mono text-[9px] font-semibold tabular-nums">
                                  {idx + 1}
                                </span>
                              ) : null}
                            </div>
                          </div>
                        )
                      })}
                    </div>
                  </div>

                  {/* Non-overlapping flex footer: Title on left, mutually exclusive Badge / ⋯ menu slot on right */}
                  <div className="pointer-events-none relative z-10 flex h-5 min-w-0 items-center justify-between gap-1.5 px-0.5">
                    <span
                      className={cn(
                        "min-w-0 flex-1 truncate text-xs font-medium transition-colors",
                        isActive || isPreviewing
                          ? "text-foreground"
                          : "text-foreground/85 group-hover/preset:text-foreground"
                      )}
                    >
                      {preset.name}
                    </span>

                    <div className="flex shrink-0 items-center gap-1">
                      <span
                        className={cn(
                          "shrink-0",
                          isMenuOpen
                            ? "hidden"
                            : "group-hover/preset:hidden group-focus-within/preset:hidden",
                          isDefault ||
                            preset.isCustom ||
                            preset.isAdHocActive
                            ? "rounded bg-primary/12 px-1 py-px text-[9px] font-medium text-primary"
                            : "font-mono text-[10px] text-muted-foreground/70 tabular-nums"
                        )}
                      >
                        {preset.isAdHocActive
                          ? "Unsaved"
                          : isDefault
                            ? "Default"
                            : preset.isCustom
                              ? "Custom"
                              : `${preset.zoneCount}z`}
                      </span>

                      <DropdownMenu
                        open={isMenuOpen}
                        onOpenChange={(nextOpen) => {
                          if (nextOpen) {
                            cancelDwellAndPreview()
                            setOpenMenuCardKey(cardKey)
                          } else if (openMenuCardKey === cardKey) {
                            setOpenMenuCardKey(null)
                          }
                        }}
                      >
                        <DropdownMenuTrigger
                          render={
                            <button
                              type="button"
                              onClick={(e) => e.stopPropagation()}
                              className={cn(
                                "pointer-events-auto size-5 shrink-0 items-center justify-center rounded-[4px] text-muted-foreground transition-colors hover:bg-muted hover:text-foreground focus-visible:outline-none data-popup-open:bg-muted data-popup-open:text-foreground",
                                isMenuOpen
                                  ? "inline-flex"
                                  : "hidden group-hover/preset:inline-flex group-focus-within/preset:inline-flex"
                              )}
                            />
                          }
                        >
                          <MoreHorizontalIcon className="size-3.5" />
                          <span className="sr-only">
                            Options for {preset.name}
                          </span>
                        </DropdownMenuTrigger>
                        <DropdownMenuContent
                          align="end"
                          className="min-w-56 [&_[data-slot=dropdown-menu-item]]:whitespace-nowrap"
                        >
                          <DropdownMenuGroup>
                            {preset.isAdHocActive ? (
                              <>
                                {onEditActiveZones ? (
                                  <DropdownMenuItem
                                    onClick={() => {
                                      cancelDwellAndPreview()
                                      onEditActiveZones()
                                    }}
                                  >
                                    <LayoutGridIcon />
                                    Edit Zones…
                                  </DropdownMenuItem>
                                ) : null}
                                <DropdownMenuItem
                                  onClick={() =>
                                    openCreateDialog(preset.name, true)
                                  }
                                >
                                  <SparklesIcon />
                                  Save as Custom Layout…
                                </DropdownMenuItem>
                              </>
                            ) : preset.isCustom ? (
                              <>
                                <DropdownMenuItem
                                  onClick={() => {
                                    cancelDwellAndPreview()
                                    onEditPresetZones(preset.name)
                                  }}
                                >
                                  <LayoutGridIcon />
                                  Edit Zones…
                                </DropdownMenuItem>
                                <DropdownMenuItem
                                  onClick={() => openRenameDialog(preset.name)}
                                >
                                  <PencilIcon />
                                  Rename…
                                </DropdownMenuItem>
                                <DropdownMenuItem
                                  onClick={() => {
                                    cancelDwellAndPreview()
                                    onDuplicatePreset(preset.name, false)
                                  }}
                                >
                                  <CopyIcon />
                                  Duplicate
                                </DropdownMenuItem>
                              </>
                            ) : (
                              <>
                                <DropdownMenuItem
                                  onClick={() => {
                                    cancelDwellAndPreview()
                                    onDuplicatePreset(preset.name, true)
                                  }}
                                >
                                  <LayoutGridIcon />
                                  Customize a Copy…
                                </DropdownMenuItem>
                                <DropdownMenuItem
                                  onClick={() => {
                                    cancelDwellAndPreview()
                                    onDuplicatePreset(preset.name, false)
                                  }}
                                >
                                  <CopyIcon />
                                  Duplicate
                                </DropdownMenuItem>
                              </>
                            )}
                          </DropdownMenuGroup>

                          {!preset.isAdHocActive && onSetDefaultLayout ? (
                            <>
                              <DropdownMenuSeparator />
                              <DropdownMenuGroup>
                                <DropdownMenuItem
                                  onClick={() => {
                                    cancelDwellAndPreview()
                                    onSetDefaultLayout(
                                      isDefault ? null : preset.name
                                    )
                                  }}
                                >
                                  <HomeIcon />
                                  {isDefault
                                    ? "Clear default layout"
                                    : "Set as default layout"}
                                </DropdownMenuItem>
                              </DropdownMenuGroup>
                            </>
                          ) : null}

                          {!preset.isAdHocActive && onSaveRule ? (
                            <>
                              <DropdownMenuSeparator />
                              <DropdownMenuGroup>
                                <DropdownMenuItem
                                  onClick={() =>
                                    openActivateDialog(preset.name)
                                  }
                                >
                                  <AppWindowIcon />
                                  Activate when app opens…
                                </DropdownMenuItem>
                              </DropdownMenuGroup>
                            </>
                          ) : null}

                          {preset.isCustom && !preset.isAdHocActive ? (
                            <>
                              <DropdownMenuSeparator />
                              <DropdownMenuGroup>
                                <DropdownMenuItem
                                  className="text-destructive focus:text-destructive"
                                  onClick={() => {
                                    cancelDwellAndPreview()
                                    setDeleteTarget(preset.name)
                                  }}
                                >
                                  <Trash2Icon />
                                  Delete Layout…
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

            {filteredCards.length === 0 ? (
              <div className="col-span-full flex items-center justify-between gap-3 rounded-lg border border-dashed border-border/80 bg-muted/15 px-4 py-3 text-xs text-muted-foreground">
                <span>No layouts match this filter.</span>
                <Button
                  type="button"
                  variant="outline"
                  size="xs"
                  onClick={() => setGalleryFilter("all")}
                >
                  Show all layouts
                </Button>
              </div>
            ) : null}
          </div>
        </div>
      </section>

      <Dialog open={pasteOpen} onOpenChange={setPasteOpen}>
        <DialogContent className="sm:max-w-lg">
          <DialogHeader>
            <DialogTitle>Paste layout JSON</DialogTitle>
            <DialogDescription>
              Paste a latch-layout/v1 export or FancyZones columns/rows/grid
              template.
            </DialogDescription>
          </DialogHeader>
          <textarea
            className="min-h-40 w-full rounded-md border border-input bg-background px-3 py-2 font-mono text-xs"
            value={pasteJson}
            onChange={(e) => setPasteJson(e.target.value)}
            placeholder='{"schema":"latch-layout/v1", ...}'
          />
          <DialogFooter>
            <Button
              onClick={() => {
                dispatchImportJson(pasteJson.trim())
                setPasteOpen(false)
              }}
            >
              Import
            </Button>
          </DialogFooter>
        </DialogContent>
      </Dialog>

      <Dialog open={workspaceSaveOpen} onOpenChange={setWorkspaceSaveOpen}>
        <DialogContent className="sm:max-w-md">
          <DialogHeader>
            <DialogTitle>Save workspace</DialogTitle>
            <DialogDescription>
              Snapshot which open apps sit in which zones so you can restore
              them later.
            </DialogDescription>
          </DialogHeader>
          <Field>
            <FieldLabel htmlFor="workspace-save-name">Name</FieldLabel>
            <Input
              id="workspace-save-name"
              value={workspaceSaveName}
              onChange={(e) => setWorkspaceSaveName(e.target.value)}
              onKeyDown={(e) => {
                if (e.key === "Enter") {
                  const name = workspaceSaveName.trim()
                  if (!name) return
                  sendCommand({ type: "saveWorkspaceProfile", name })
                  toast(`Saving workspace “${name}”…`)
                  setWorkspaceSaveOpen(false)
                }
              }}
              placeholder="e.g. Coding"
            />
          </Field>
          <DialogFooter>
            <Button
              onClick={() => {
                const name = workspaceSaveName.trim()
                if (!name) return
                sendCommand({ type: "saveWorkspaceProfile", name })
                toast(`Saving workspace “${name}”…`)
                setWorkspaceSaveOpen(false)
              }}
              disabled={!workspaceSaveName.trim()}
            >
              Save
            </Button>
          </DialogFooter>
        </DialogContent>
      </Dialog>

      <AlertDialog
        open={workspaceDeleteTarget !== null}
        onOpenChange={(open) => {
          if (!open) setWorkspaceDeleteTarget(null)
        }}
      >
        <AlertDialogContent size="sm">
          <AlertDialogHeader>
            <AlertDialogTitle>
              Delete workspace “{workspaceDeleteTarget}”?
            </AlertDialogTitle>
            <AlertDialogDescription>
              This only removes the saved snapshot — open windows stay where they
              are.
            </AlertDialogDescription>
          </AlertDialogHeader>
          <AlertDialogFooter>
            <AlertDialogCancel>Cancel</AlertDialogCancel>
            <AlertDialogAction
              variant="destructive"
              onClick={() => {
                if (!workspaceDeleteTarget) return
                sendCommand({
                  type: "deleteWorkspaceProfile",
                  name: workspaceDeleteTarget,
                })
                toast(`Deleted workspace “${workspaceDeleteTarget}”.`)
                setWorkspaceDeleteTarget(null)
              }}
            >
              Delete
            </AlertDialogAction>
          </AlertDialogFooter>
        </AlertDialogContent>
      </AlertDialog>

      {/* Create Layout Dialog */}
      <Dialog open={createOpen} onOpenChange={setCreateOpen}>
        <DialogContent className="sm:max-w-md">
          <DialogHeader>
            <DialogTitle>New Custom Layout</DialogTitle>
            <DialogDescription>
              Name your layout — start from a blank display or clone an existing
              template.
            </DialogDescription>
          </DialogHeader>

          <FieldGroup className="gap-4">
            <Field>
              <FieldLabel htmlFor="new-preset-name">Layout Name</FieldLabel>
              <Input
                id="new-preset-name"
                placeholder="e.g. Coding + Stream"
                value={newName}
                onChange={(e) => setNewName(e.target.value)}
                onKeyDown={(e) => {
                  if (e.key === "Enter") submitCreate(true)
                }}
              />
            </Field>

            <Field>
              <FieldLabel>Start From</FieldLabel>
              <Select
                items={templateItems}
                value={templateName}
                onValueChange={(val) => {
                  if (val) setTemplateName(val)
                }}
              >
                <SelectTrigger className="w-full">
                  <SelectValue />
                </SelectTrigger>
                <SelectContent alignItemWithTrigger={false}>
                  <SelectGroup>
                    <SelectItem value={SCRATCH_TEMPLATE_VALUE}>
                      Start From Scratch
                    </SelectItem>
                  </SelectGroup>
                  {presets.length > 0 ? (
                    <>
                      <SelectSeparator />
                      <SelectGroup>
                        <SelectLabel>Templates</SelectLabel>
                        {presets.map((p) => (
                          <SelectItem key={p.name} value={p.name}>
                            {p.name}
                          </SelectItem>
                        ))}
                      </SelectGroup>
                    </>
                  ) : null}
                </SelectContent>
              </Select>
            </Field>
          </FieldGroup>

          <DialogFooter>
            {templateName !== SCRATCH_TEMPLATE_VALUE ? (
              <Button variant="secondary" onClick={() => submitCreate(false)}>
                Save Only
              </Button>
            ) : null}
            <Button onClick={() => submitCreate(true)}>
              Create &amp; Edit Zones
            </Button>
          </DialogFooter>
        </DialogContent>
      </Dialog>

      {/* Rename Layout Dialog */}
      <Dialog
        open={renameTarget !== null}
        onOpenChange={(open) => {
          if (!open) setRenameTarget(null)
        }}
      >
        <DialogContent className="sm:max-w-sm">
          <DialogHeader>
            <DialogTitle>Rename Layout</DialogTitle>
            <DialogDescription>
              Any app rules using this layout will update automatically.
            </DialogDescription>
          </DialogHeader>

          <FieldGroup>
            <Field>
              <FieldLabel htmlFor="rename-preset-input">Name</FieldLabel>
              <Input
                id="rename-preset-input"
                value={renameDraft}
                onChange={(e) => setRenameDraft(e.target.value)}
                onKeyDown={(e) => {
                  if (e.key === "Enter") submitRename()
                }}
              />
            </Field>
          </FieldGroup>

          <DialogFooter>
            <Button onClick={submitRename} disabled={!renameDraft.trim()}>
              Save Name
            </Button>
          </DialogFooter>
        </DialogContent>
      </Dialog>

      {/* Safe Delete Confirmation */}
      <AlertDialog
        open={deleteTarget !== null}
        onOpenChange={(open) => {
          if (!open) setDeleteTarget(null)
        }}
      >
        <AlertDialogContent size="sm">
          <AlertDialogHeader>
            <AlertDialogTitle>Delete “{deleteTarget}”?</AlertDialogTitle>
            <AlertDialogDescription>
              This custom layout will be removed from your saved presets.
            </AlertDialogDescription>
          </AlertDialogHeader>
          <AlertDialogFooter>
            <AlertDialogCancel>Cancel</AlertDialogCancel>
            <AlertDialogAction
              variant="destructive"
              onClick={() => {
                if (deleteTarget) onDeletePreset(deleteTarget)
                setDeleteTarget(null)
              }}
            >
              Delete
            </AlertDialogAction>
          </AlertDialogFooter>
        </AlertDialogContent>
      </AlertDialog>

      <Dialog
        open={activatePresetName !== null}
        onOpenChange={(open) => {
          if (!open) {
            setActivatePresetName(null)
            setActivateSelection(null)
          }
        }}
      >
        <DialogContent className="sm:max-w-lg">
          <DialogHeader>
            <DialogTitle>Activate when app opens</DialogTitle>
            <DialogDescription>
              When the chosen app launches, Latch switches to “
              {activatePresetName}”. Optional: add zone placement in Rules.
            </DialogDescription>
          </DialogHeader>

          <DialogBody className="-mr-1 flex flex-col gap-3.5 pr-1">
            {rulesForActivatePreset.length > 0 ? (
              <div className="min-w-0 shrink-0 space-y-1.5 overflow-hidden rounded-md border bg-muted/20 p-2">
                <p className="px-1 text-[11px] font-medium text-muted-foreground">
                  Already bound
                </p>
                {rulesForActivatePreset.map((rule) => (
                  <div
                    key={rule.exeName}
                    className="flex min-w-0 items-center gap-2 overflow-hidden rounded-md bg-background px-2 py-1.5 text-[13px]"
                  >
                    <span className="min-w-0 flex-1 truncate font-medium">
                      {rule.appName || rule.exeName}
                    </span>
                    <span
                      className="min-w-0 max-w-[45%] shrink truncate font-mono text-[10px] text-muted-foreground"
                      title={rule.exeName}
                    >
                      {rule.exeName}
                    </span>
                    {onRemoveRule ? (
                      <Button
                        type="button"
                        size="xs"
                        variant="ghost"
                        className="h-7 px-2 text-destructive"
                        onClick={() => onRemoveRule(rule.exeName)}
                      >
                        <UnlinkIcon className="size-3.5" />
                        Unbind
                      </Button>
                    ) : null}
                  </div>
                ))}
              </div>
            ) : null}

            <div className="flex shrink-0 flex-col gap-1.5">
              <FieldLabel className="text-xs">Application or Game</FieldLabel>
              <AppPicker
                exeName={activateSelection?.exeName ?? ""}
                exePath={activateSelection?.exePath ?? null}
                resolvedAppName={activateSelection?.appName ?? ""}
                resolvedIconUrl={activateSelection?.iconDataUrl ?? null}
                isRunning={Boolean(
                  activateSelection &&
                    hybridKnownApps.some(
                      (a) =>
                        a.isRunning &&
                        a.exeName.toLowerCase() ===
                          activateSelection.exeName.toLowerCase()
                    )
                )}
                knownApps={hybridKnownApps}
                onSelectApp={setActivateSelection}
                onBrowseExecutable={() =>
                  sendCommand({ type: "browseExecutable" })
                }
              />
            </div>
          </DialogBody>

          <DialogFooter className="border-t border-border/40 pt-3">
            <Button
              onClick={submitActivateBinding}
              disabled={!activateSelection?.exeName}
            >
              Bind Launch Rule
            </Button>
          </DialogFooter>
        </DialogContent>
      </Dialog>
    </>
  )
}
