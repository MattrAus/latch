import { useCallback, useEffect, useRef, useState } from "react"
import {
  CheckIcon,
  CodeXmlIcon,
  CopyIcon,
  FolderOpenIcon,
  LayoutGridIcon,
  MousePointerClickIcon,
  PencilIcon,
  ShieldCheckIcon,
  SlidersHorizontalIcon,
  XIcon,
} from "lucide-react"
import { Button } from "@/components/ui/button"
import {
  Dialog,
  DialogBody,
  DialogContent,
  DialogDescription,
  DialogHeader,
  DialogTitle,
} from "@/components/ui/dialog"
import {
  Field,
  FieldContent,
  FieldDescription,
  FieldGroup,
  FieldLabel,
} from "@/components/ui/field"
import { Kbd, KbdGroup } from "@/components/ui/kbd"
import {
  Popover,
  PopoverContent,
  PopoverTrigger,
} from "@/components/ui/popover"
import { Switch } from "@/components/ui/switch"
import { ToggleGroup, ToggleGroupItem } from "@/components/ui/toggle-group"
import { JsonHighlight } from "@/components/latch/json-highlight"
import {
  DRAG_SNAP_MOD_ALT,
  DRAG_SNAP_MOD_CONTROL,
  DRAG_SNAP_MOD_SHIFT,
  DRAG_SNAP_MOD_WIN,
  dragSnapModifierLabels,
  type GeneralDto,
  type TelemetryDto,
} from "@/lib/bridge"
import { cn } from "@/lib/utils"

const DEFAULT_DRAG_SNAP_MODIFIERS = DRAG_SNAP_MOD_SHIFT
const DRAG_SNAP_MOD_MASK =
  DRAG_SNAP_MOD_ALT |
  DRAG_SNAP_MOD_CONTROL |
  DRAG_SNAP_MOD_SHIFT |
  DRAG_SNAP_MOD_WIN

type DragSnapTriMode = "disabled" | "drag" | "bind"

function resolveDragSnapTriMode(
  enabled: boolean,
  modifiers: number
): DragSnapTriMode {
  if (!enabled) return "disabled"
  if ((modifiers & DRAG_SNAP_MOD_MASK) === 0) return "drag"
  return "bind"
}

function modifiersFromKeyboardEvent(event: KeyboardEvent): number {
  let mods = 0
  if (event.ctrlKey) mods |= DRAG_SNAP_MOD_CONTROL
  if (event.shiftKey) mods |= DRAG_SNAP_MOD_SHIFT
  if (event.altKey) mods |= DRAG_SNAP_MOD_ALT
  if (event.metaKey) mods |= DRAG_SNAP_MOD_WIN
  return mods
}

function isModifierOnlyKey(event: KeyboardEvent): boolean {
  return (
    event.key === "Control" ||
    event.key === "Shift" ||
    event.key === "Alt" ||
    event.key === "Meta" ||
    event.code.startsWith("Control") ||
    event.code.startsWith("Shift") ||
    event.code.startsWith("Alt") ||
    event.code.startsWith("Meta") ||
    event.code === "OSLeft" ||
    event.code === "OSRight"
  )
}

function DragSnapTriSelect({
  enabled,
  modifiers,
  onChange,
}: {
  enabled: boolean
  modifiers: number
  onChange: (next: {
    dragSnapEnabled: boolean
    dragSnapModifiers: number
  }) => void
}) {
  const rootRef = useRef<HTMLDivElement | null>(null)
  const mode = resolveDragSnapTriMode(enabled, modifiers)
  const [rememberedMods, setRememberedMods] = useState(() =>
    (modifiers & DRAG_SNAP_MOD_MASK) !== 0
      ? modifiers & DRAG_SNAP_MOD_MASK
      : DEFAULT_DRAG_SNAP_MODIFIERS
  )
  const [recording, setRecording] = useState(false)
  const [heldMods, setHeldMods] = useState(DEFAULT_DRAG_SNAP_MODIFIERS)
  const heldModsRef = useRef(DEFAULT_DRAG_SNAP_MODIFIERS)

  const incomingBindMods = modifiers & DRAG_SNAP_MOD_MASK
  if (enabled && incomingBindMods !== 0 && incomingBindMods !== rememberedMods) {
    setRememberedMods(incomingBindMods)
  }

  const setHeld = useCallback((mods: number) => {
    heldModsRef.current = mods
    setHeldMods(mods)
  }, [])

  const cancelRecording = useCallback(() => {
    setRecording(false)
    setHeld(0)
  }, [setHeld])

  const apply = useCallback(
    (nextEnabled: boolean, nextModifiers: number) => {
      const masked = nextModifiers & DRAG_SNAP_MOD_MASK
      if (nextEnabled && masked !== 0) {
        setRememberedMods(masked)
      }
      onChange({
        dragSnapEnabled: nextEnabled,
        dragSnapModifiers: nextEnabled
          ? masked
          : rememberedMods || DEFAULT_DRAG_SNAP_MODIFIERS,
      })
    },
    [onChange, rememberedMods]
  )

  const startRecording = useCallback(() => {
    const seed =
      mode === "bind" && (modifiers & DRAG_SNAP_MOD_MASK) !== 0
        ? modifiers & DRAG_SNAP_MOD_MASK
        : rememberedMods || DEFAULT_DRAG_SNAP_MODIFIERS
    setHeld(seed)
    setRecording(true)
    if (mode !== "bind") {
      apply(true, seed)
    }
  }, [apply, mode, modifiers, rememberedMods, setHeld])

  useEffect(() => {
    if (!recording) return

    const onKeyDown = (event: KeyboardEvent) => {
      event.preventDefault()
      event.stopPropagation()

      if (event.key === "Escape") {
        cancelRecording()
        return
      }

      if (isModifierOnlyKey(event)) {
        setHeld(modifiersFromKeyboardEvent(event))
        return
      }

      // Enter / any non-modifier commits; require at least one modifier for Bind.
      const live = modifiersFromKeyboardEvent(event)
      const next = live !== 0 ? live : heldModsRef.current
      if (next === 0) {
        setHeld(rememberedMods || DEFAULT_DRAG_SNAP_MODIFIERS)
        return
      }
      apply(true, next)
      cancelRecording()
    }

    const onKeyUp = (event: KeyboardEvent) => {
      if (!isModifierOnlyKey(event)) return
      const live = modifiersFromKeyboardEvent(event)
      // Keep the last non-empty preview so releasing all keys doesn't blank the chord.
      setHeld(live !== 0 ? live : heldModsRef.current)
    }

    const onPointerDownOutside = (event: PointerEvent) => {
      if (
        rootRef.current &&
        event.target instanceof Node &&
        !rootRef.current.contains(event.target)
      ) {
        cancelRecording()
      }
    }

    window.addEventListener("keydown", onKeyDown, true)
    window.addEventListener("keyup", onKeyUp, true)
    window.addEventListener("pointerdown", onPointerDownOutside, true)
    return () => {
      window.removeEventListener("keydown", onKeyDown, true)
      window.removeEventListener("keyup", onKeyUp, true)
      window.removeEventListener("pointerdown", onPointerDownOutside, true)
    }
  }, [apply, cancelRecording, recording, rememberedMods, setHeld])

  const bindMods = recording
    ? heldMods || rememberedMods || DEFAULT_DRAG_SNAP_MODIFIERS
    : mode === "bind"
      ? modifiers & DRAG_SNAP_MOD_MASK
      : rememberedMods || DEFAULT_DRAG_SNAP_MODIFIERS
  const bindLabels = dragSnapModifierLabels(bindMods)

  // Base UI Toggle uses data-pressed (not data-state=on).
  const selectedItemClass =
    "data-pressed:bg-primary data-pressed:text-primary-foreground data-pressed:hover:bg-primary/90 data-pressed:[&_[data-slot=kbd]]:bg-primary-foreground/20 data-pressed:[&_[data-slot=kbd]]:text-primary-foreground"

  return (
    <div ref={rootRef} className="shrink-0 space-y-1.5">
      <ToggleGroup
        variant="outline"
        size="sm"
        spacing={0}
        value={[mode]}
        onValueChange={(vals) => {
          const next = vals[0]
          if (next === "disabled") {
            cancelRecording()
            apply(false, rememberedMods || DEFAULT_DRAG_SNAP_MODIFIERS)
            return
          }
          if (next === "drag") {
            cancelRecording()
            apply(true, 0)
            return
          }
          if (next === "bind") {
            apply(true, rememberedMods || DEFAULT_DRAG_SNAP_MODIFIERS)
          }
        }}
        aria-labelledby="pref-drag-snap-label"
        className="justify-end"
      >
        <ToggleGroupItem
          value="disabled"
          className={cn("h-8 px-2.5 text-xs", selectedItemClass)}
        >
          Disabled
        </ToggleGroupItem>
        <ToggleGroupItem
          value="drag"
          className={cn("h-8 px-2.5 text-xs", selectedItemClass)}
        >
          <KbdGroup className="pointer-events-none">
            <Kbd>Drag</Kbd>
          </KbdGroup>
        </ToggleGroupItem>
        <ToggleGroupItem
          value="bind"
          className={cn(
            "h-8 px-2 text-xs",
            selectedItemClass,
            recording && "ring-2 ring-primary/40"
          )}
        >
          <KbdGroup className="items-center">
            <span className="inline-flex items-center gap-0.5">
              {bindLabels.map((label, index) => (
                <span
                  key={`${label}-${index}`}
                  className="inline-flex items-center gap-0.5"
                >
                  {index > 0 ? (
                    <span className="px-0.5 text-[10px] text-muted-foreground/70">
                      +
                    </span>
                  ) : null}
                  <Kbd className="pointer-events-none">{label}</Kbd>
                </span>
              ))}
              <button
                type="button"
                title="Edit modifier bind"
                aria-label="Edit drag-to-snap modifier bind"
                aria-pressed={recording}
                className={cn(
                  "ml-0.5 inline-flex size-5 items-center justify-center rounded-sm border border-transparent text-muted-foreground transition-colors",
                  "hover:border-border hover:bg-background/80 hover:text-foreground",
                  "group-data-pressed/toggle:text-primary-foreground/85 group-data-pressed/toggle:hover:bg-primary-foreground/15 group-data-pressed/toggle:hover:text-primary-foreground",
                  "focus-visible:border-ring focus-visible:ring-2 focus-visible:ring-ring/50 focus-visible:outline-none",
                  recording && "border-primary/50 bg-primary/10 text-primary"
                )}
                onClick={(event) => {
                  event.preventDefault()
                  event.stopPropagation()
                  if (recording) {
                    cancelRecording()
                  } else {
                    startRecording()
                  }
                }}
              >
                {recording ? (
                  <XIcon className="size-3" />
                ) : (
                  <PencilIcon className="size-3" />
                )}
              </button>
            </span>
            <span className="px-0.5 text-[10px] text-muted-foreground/70">+</span>
            <Kbd className="pointer-events-none">Drag</Kbd>
          </KbdGroup>
        </ToggleGroupItem>
      </ToggleGroup>
      {recording ? (
        <p className="text-[11px] leading-snug text-primary">
          Hold Ctrl/Alt/Shift/Win, then Enter · Esc cancels
        </p>
      ) : null}
    </div>
  )
}

const ZONE_GAP_MIN = 0
const ZONE_GAP_MAX = 48
const ZONE_GAP_DEFAULT = 6
const ZONE_GAP_KEYBOARD_DEBOUNCE_MS = 120

function ZoneGapControl({
  value,
  onChange,
}: {
  value: number
  onChange: (zoneGapPx: number) => void
}) {
  const clamped = Math.min(ZONE_GAP_MAX, Math.max(ZONE_GAP_MIN, Math.round(value)))
  const [optimistic, setOptimistic] = useState<{
    propSnapshot: number
    value: number
  } | null>(null)
  const pointerActiveRef = useRef(false)
  const uncommittedRef = useRef<number | null>(null)
  const onChangeRef = useRef(onChange)
  const debounceTimerRef = useRef<ReturnType<typeof setTimeout> | null>(null)
  const lastGapRef = useRef(clamped > 0 ? clamped : ZONE_GAP_DEFAULT)

  useEffect(() => {
    onChangeRef.current = onChange
  }, [onChange])

  useEffect(() => {
    if (clamped > 0) {
      lastGapRef.current = clamped
    }
  }, [clamped])

  const flushPending = useCallback(() => {
    if (debounceTimerRef.current !== null) {
      clearTimeout(debounceTimerRef.current)
      debounceTimerRef.current = null
    }
    if (uncommittedRef.current !== null) {
      const pending = uncommittedRef.current
      uncommittedRef.current = null
      onChangeRef.current(pending)
    }
  }, [])

  useEffect(() => () => flushPending(), [flushPending])

  const effectiveGap =
    optimistic !== null && optimistic.propSnapshot === clamped
      ? optimistic.value
      : clamped
  const none = effectiveGap === 0

  const commitGap = (next: number) => {
    const gap = Math.min(ZONE_GAP_MAX, Math.max(ZONE_GAP_MIN, Math.round(next)))
    if (gap > 0) {
      lastGapRef.current = gap
    }
    setOptimistic({ propSnapshot: clamped, value: gap })
    uncommittedRef.current = gap
  }

  return (
    <div className="flex shrink-0 items-center gap-2">
      <Button
        type="button"
        variant="outline"
        size="xs"
        aria-pressed={none}
        className={cn(
          "h-9 px-2.5 text-xs",
          none && "border-primary/40 bg-primary/12 text-primary"
        )}
        onClick={() => {
          pointerActiveRef.current = false
          if (debounceTimerRef.current !== null) {
            clearTimeout(debounceTimerRef.current)
            debounceTimerRef.current = null
          }
          uncommittedRef.current = null
          const next = none ? lastGapRef.current : 0
          setOptimistic({ propSnapshot: clamped, value: next })
          onChange(next)
        }}
      >
        None
      </Button>
      <div
        className={cn(
          "inline-flex h-9 items-stretch overflow-hidden rounded-[4px] border shadow-xs",
          none
            ? "border-border/70 bg-muted/30 opacity-45 dark:border-input/70"
            : "border-primary/40 bg-primary/12"
        )}
      >
        <div className="relative h-9 w-28">
          <div
            aria-hidden="true"
            className={cn(
              "absolute inset-0",
              none ? "bg-muted-foreground/15" : "bg-muted-foreground/25"
            )}
          />
          <div
            aria-hidden="true"
            data-zone-gap-fill=""
            className="absolute inset-y-0 left-0 bg-primary/55"
            style={{ width: `${(effectiveGap / ZONE_GAP_MAX) * 100}%` }}
          />
          {none ? null : (
            <div
              aria-hidden="true"
              data-zone-gap-pipe=""
              className="absolute top-0 h-full w-0.5 bg-primary"
              style={{
                left: `calc(${(effectiveGap / ZONE_GAP_MAX) * 100}% - ${(effectiveGap / ZONE_GAP_MAX) * 2}px)`,
              }}
            />
          )}
          <input
            type="range"
            min={ZONE_GAP_MIN}
            max={ZONE_GAP_MAX}
            step={1}
            value={effectiveGap}
            aria-label="Zone gap in pixels"
            aria-valuemin={ZONE_GAP_MIN}
            aria-valuemax={ZONE_GAP_MAX}
            aria-valuenow={effectiveGap}
            aria-valuetext={none ? "None" : `${effectiveGap} px`}
            className="absolute inset-0 z-10 h-9 w-28 cursor-pointer opacity-0"
            onPointerDown={() => {
              pointerActiveRef.current = true
            }}
            onPointerUp={() => {
              pointerActiveRef.current = false
              flushPending()
            }}
            onPointerCancel={() => {
              pointerActiveRef.current = false
              flushPending()
            }}
            onBlur={() => {
              pointerActiveRef.current = false
              flushPending()
            }}
            onChange={(event) => {
              commitGap(Number(event.target.value))
              if (!pointerActiveRef.current) {
                if (debounceTimerRef.current !== null) {
                  clearTimeout(debounceTimerRef.current)
                }
                debounceTimerRef.current = setTimeout(() => {
                  debounceTimerRef.current = null
                  if (uncommittedRef.current !== null) {
                    const pending = uncommittedRef.current
                    uncommittedRef.current = null
                    onChangeRef.current(pending)
                  }
                }, ZONE_GAP_KEYBOARD_DEBOUNCE_MS)
              }
            }}
          />
        </div>
        <span
          className={cn(
            "flex min-w-12 items-center justify-end px-2 font-mono text-xs font-semibold tabular-nums",
            none ? "text-muted-foreground" : "text-primary"
          )}
        >
          {none ? "0 px" : `${effectiveGap} px`}
        </span>
      </div>
    </div>
  )
}

interface PreferencesDialogProps {
  open: boolean
  onOpenChange: (open: boolean) => void
  general: GeneralDto
  telemetry: TelemetryDto
  configPath: string
  isElevated: boolean
  onUpdateGeneral: (
    patch: Partial<GeneralDto> & { telemetryEnabled?: boolean }
  ) => void
  onClearSpatialMemory?: () => void
  onOpenConfigFolder: () => void
  onOpenLogsFolder: () => void
}

type PreferencesSectionId = "snapping" | "zones" | "system"

const PREFERENCES_SECTIONS: ReadonlyArray<{
  id: PreferencesSectionId
  label: string
  description: string
}> = [
  {
    id: "snapping",
    label: "Snapping & Keys",
    description: "Drag chord, maximize button, and Win+Arrow navigation.",
  },
  {
    id: "zones",
    label: "Zone Behavior",
    description: "Edge spacing, empty-zone preference, and spatial memory.",
  },
  {
    id: "system",
    label: "System & Privacy",
    description: "Startup, Administrator elevation, telemetry, and logs.",
  },
]

export function PreferencesDialog({
  open,
  onOpenChange,
  general,
  telemetry,
  configPath,
  isElevated,
  onUpdateGeneral,
  onClearSpatialMemory,
  onOpenConfigFolder,
  onOpenLogsFolder,
}: PreferencesDialogProps) {
  const [activeSection, setActiveSection] =
    useState<PreferencesSectionId>("snapping")
  const [showPayload, setShowPayload] = useState(false)
  const [copiedPayload, setCopiedPayload] = useState(false)

  const configFolderHint = configPath.includes("\\")
    ? configPath.replace(/\\[^\\]+$/, "")
    : configPath

  const handleOpenChange = (nextOpen: boolean) => {
    if (!nextOpen) {
      setShowPayload(false)
    }
    onOpenChange(nextOpen)
  }

  const handleCopyPayload = async () => {
    try {
      await navigator.clipboard.writeText(telemetry.previewJson)
      setCopiedPayload(true)
      window.setTimeout(() => setCopiedPayload(false), 1600)
    } catch {
      // Ignore clipboard failures in restricted contexts.
    }
  }

  const sectionIcon = (id: PreferencesSectionId) => {
    switch (id) {
      case "snapping":
        return <MousePointerClickIcon className="size-3.5 shrink-0" />
      case "zones":
        return <LayoutGridIcon className="size-3.5 shrink-0" />
      case "system":
        return <ShieldCheckIcon className="size-3.5 shrink-0" />
      default: {
        const _exhaustive: never = id
        return _exhaustive
      }
    }
  }

  const activeSectionMeta =
    PREFERENCES_SECTIONS.find((s) => s.id === activeSection) ??
    PREFERENCES_SECTIONS[0]

  const renderSectionContent = () => {
    switch (activeSection) {
      case "snapping":
        return (
          <div className="space-y-3">
            <section className="space-y-3 rounded-lg border bg-muted/20 p-3.5">
              <div className="text-[11px] font-semibold tracking-wide text-muted-foreground uppercase">
                Dragging
              </div>
              <FieldGroup className="gap-3">
                <Field
                  orientation="horizontal"
                  className="items-center has-[>[data-slot=field-content]]:items-center"
                >
                  <FieldContent className="min-w-0">
                    <FieldLabel id="pref-drag-snap-label">
                      Drag to snap
                    </FieldLabel>
                    <FieldDescription>
                      Off, always while dragging, or with a modifier
                    </FieldDescription>
                  </FieldContent>
                  <DragSnapTriSelect
                    enabled={general.dragSnapEnabled}
                    modifiers={general.dragSnapModifiers}
                    onChange={(next) => onUpdateGeneral(next)}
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
                    size="lg"
                    checked={general.animateWindowSnap ?? true}
                    onCheckedChange={(checked) =>
                      onUpdateGeneral({ animateWindowSnap: checked })
                    }
                  />
                </Field>
              </FieldGroup>
            </section>

            <section className="space-y-3 rounded-lg border bg-muted/20 p-3.5">
              <div className="text-[11px] font-semibold tracking-wide text-muted-foreground uppercase">
                Maximize &amp; Keyboard
              </div>
              <FieldGroup className="gap-3">
                <Field orientation="horizontal">
                  <FieldContent>
                    <FieldLabel htmlFor="pref-max-snap">
                      Click maximize snaps to zone
                    </FieldLabel>
                    <FieldDescription>
                      Uses the zone under the window — hold Alt for full screen
                    </FieldDescription>
                  </FieldContent>
                  <Switch
                    id="pref-max-snap"
                    size="lg"
                    checked={general.snapOnMaximize}
                    onCheckedChange={(checked) =>
                      onUpdateGeneral({ snapOnMaximize: checked })
                    }
                  />
                </Field>

                <Field orientation="horizontal">
                  <FieldContent>
                    <FieldLabel htmlFor="pref-caption-flyout">
                      Hover maximize to choose a zone
                    </FieldLabel>
                    <FieldDescription>
                      Latch zone picker (replaces Windows snap layouts while on)
                    </FieldDescription>
                  </FieldContent>
                  <Switch
                    id="pref-caption-flyout"
                    size="lg"
                    checked={general.captionSnapFlyout ?? true}
                    onCheckedChange={(checked) =>
                      onUpdateGeneral({ captionSnapFlyout: checked })
                    }
                  />
                </Field>

                <Field orientation="horizontal">
                  <FieldContent>
                    <FieldLabel
                      htmlFor="pref-win-arrow"
                      className="inline-flex items-center gap-1.5"
                    >
                      <KbdGroup className="pointer-events-none">
                        <Kbd aria-label="Windows">
                          <svg
                            viewBox="0 0 16 16"
                            className="size-3"
                            aria-hidden="true"
                          >
                            <path
                              fill="currentColor"
                              d="M0 2.2 6.6 1.3v6.2H0zm7.4-.9L16 0v7.5H7.4zM0 8.7h6.6v6.2L0 13.9zm7.4 0H16V16l-8.6-1.2z"
                            />
                          </svg>
                        </Kbd>
                        <span className="px-0.5 text-[10px] text-muted-foreground/70">
                          +
                        </span>
                        <Kbd>Arrows</Kbd>
                      </KbdGroup>
                      <span>Move between zones</span>
                    </FieldLabel>
                    <FieldDescription>
                      Move the focused window across Latch zones
                    </FieldDescription>
                  </FieldContent>
                  <Switch
                    id="pref-win-arrow"
                    size="lg"
                    checked={general.winArrowSnap ?? true}
                    onCheckedChange={(checked) =>
                      onUpdateGeneral({ winArrowSnap: checked })
                    }
                  />
                </Field>
              </FieldGroup>
            </section>
          </div>
        )

      case "zones":
        return (
          <section className="space-y-3.5 rounded-lg border bg-muted/20 p-3.5">
            <FieldGroup className="gap-3.5">
              <Field orientation="horizontal">
                <FieldContent>
                  <FieldLabel>Zone gap</FieldLabel>
                  <FieldDescription className="whitespace-nowrap">
                    Space between snapped zones
                  </FieldDescription>
                </FieldContent>
                <ZoneGapControl
                  value={general.zoneGapPx}
                  onChange={(zoneGapPx) => onUpdateGeneral({ zoneGapPx })}
                />
              </Field>

              <Field orientation="horizontal">
                <FieldContent>
                  <FieldLabel htmlFor="pref-prefer-empty">
                    Prefer empty zones
                  </FieldLabel>
                  <FieldDescription>
                    Favor unoccupied zones when dragging or using Win+Arrow
                  </FieldDescription>
                </FieldContent>
                <Switch
                  id="pref-prefer-empty"
                  size="lg"
                  checked={general.preferEmptyZones ?? true}
                  onCheckedChange={(checked) =>
                    onUpdateGeneral({ preferEmptyZones: checked })
                  }
                />
              </Field>

              <Field orientation="horizontal">
                <FieldContent>
                  <FieldLabel htmlFor="pref-pack-vacate">
                    Fill a vacated zone
                  </FieldLabel>
                  <FieldDescription>
                    Slide a neighboring window into the empty zone
                  </FieldDescription>
                </FieldContent>
                <Switch
                  id="pref-pack-vacate"
                  size="lg"
                  checked={general.packOnVacate ?? false}
                  onCheckedChange={(checked) =>
                    onUpdateGeneral({ packOnVacate: checked })
                  }
                />
              </Field>

              <Field orientation="horizontal">
                <FieldContent>
                  <FieldLabel htmlFor="pref-spatial-memory">
                    Remember last zone
                  </FieldLabel>
                  <FieldDescription>
                    Hint the last zone for each app while dragging. Latch never places a window on its own.
                  </FieldDescription>
                  {onClearSpatialMemory ? (
                    <button
                      type="button"
                      className="w-fit text-[11px] font-medium text-primary underline-offset-2 hover:underline"
                      onClick={onClearSpatialMemory}
                    >
                      Clear remembered zones
                    </button>
                  ) : null}
                </FieldContent>
                <Switch
                  id="pref-spatial-memory"
                  size="lg"
                  checked={general.softSpatialMemory ?? true}
                  onCheckedChange={(checked) =>
                    onUpdateGeneral({ softSpatialMemory: checked })
                  }
                />
              </Field>
            </FieldGroup>
          </section>
        )

      case "system":
        return (
          <div className="space-y-3">
            <section className="space-y-3 rounded-lg border bg-muted/20 p-3.5">
              <FieldGroup className="gap-3">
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
                    size="lg"
                    checked={general.startWithWindows ?? false}
                    onCheckedChange={(checked) =>
                      onUpdateGeneral({ startWithWindows: checked })
                    }
                  />
                </Field>

                <Field orientation="horizontal">
                  <FieldContent>
                    <div className="flex items-center gap-1.5">
                      <FieldLabel htmlFor="pref-always-admin">
                        Always run as Admin
                      </FieldLabel>
                      {isElevated ? (
                        <span className="rounded-full border border-primary/25 bg-primary/10 px-1.5 py-px text-[10px] font-medium text-primary">
                          Active
                        </span>
                      ) : null}
                    </div>
                    <FieldDescription>
                      Snap &amp; force borderless on elevated games
                    </FieldDescription>
                  </FieldContent>
                  <Switch
                    id="pref-always-admin"
                    size="lg"
                    checked={general.alwaysRunAsAdmin ?? false}
                    onCheckedChange={(checked) =>
                      onUpdateGeneral({ alwaysRunAsAdmin: checked })
                    }
                  />
                </Field>

                <div className="space-y-2">
                  <Field orientation="horizontal">
                    <FieldContent>
                      <FieldLabel htmlFor="pref-telemetry">
                        Anonymous usage stats
                      </FieldLabel>
                      <FieldDescription>
                        Anonymous settings only. Off deletes the install ID.
                      </FieldDescription>
                    </FieldContent>
                    <div className="flex shrink-0 items-center gap-2.5">
                      <Popover open={showPayload} onOpenChange={setShowPayload}>
                        <PopoverTrigger
                          render={
                            <Button
                              type="button"
                              variant="outline"
                              size="xs"
                              className={cn(
                                "h-9 gap-1 px-2 text-[11px]",
                                showPayload &&
                                  "border-primary/40 bg-primary/12 text-primary"
                              )}
                            />
                          }
                        >
                          <CodeXmlIcon className="size-3 text-primary" />
                          Inspect payload
                        </PopoverTrigger>
                        <PopoverContent
                          align="end"
                          side="bottom"
                          sideOffset={8}
                          className="w-[min(26rem,calc(100vw-2rem))] gap-2 p-2.5"
                        >
                          <div className="flex items-center justify-between gap-2">
                            <span className="text-[11px] font-medium text-muted-foreground">
                              Exact JSON sent when enabled
                            </span>
                            <Button
                              type="button"
                              variant="outline"
                              size="xs"
                              onClick={handleCopyPayload}
                            >
                              {copiedPayload ? (
                                <CheckIcon
                                  data-icon="inline-start"
                                  className="text-primary"
                                />
                              ) : (
                                <CopyIcon data-icon="inline-start" />
                              )}
                              {copiedPayload ? "Copied" : "Copy"}
                            </Button>
                          </div>
                          <JsonHighlight
                            json={telemetry.previewJson}
                            className="max-h-56 min-w-0 rounded-md border bg-background/65 p-2"
                          />
                        </PopoverContent>
                      </Popover>
                      <Switch
                        id="pref-telemetry"
                        size="lg"
                        checked={telemetry.enabled}
                        onCheckedChange={(checked) =>
                          onUpdateGeneral({ telemetryEnabled: checked })
                        }
                      />
                    </div>
                  </Field>
                </div>
              </FieldGroup>
            </section>

            <section className="rounded-lg border bg-muted/20 p-3.5">
              <Field orientation="horizontal">
                <FieldContent className="min-w-0">
                  <FieldLabel>Configuration &amp; diagnostics</FieldLabel>
                  <FieldDescription
                    className="truncate font-mono text-[10.5px]"
                    title={configPath}
                  >
                    {configFolderHint || configPath}
                  </FieldDescription>
                </FieldContent>
                <div className="flex shrink-0 flex-wrap items-center gap-1.5">
                  <span className="text-[11px] text-muted-foreground">Folders:</span>
                  <Button
                    type="button"
                    variant="outline"
                    size="xs"
                    onClick={onOpenConfigFolder}
                  >
                    <FolderOpenIcon data-icon="inline-start" />
                    Config
                  </Button>
                  <Button
                    type="button"
                    variant="outline"
                    size="xs"
                    onClick={onOpenLogsFolder}
                  >
                    <FolderOpenIcon data-icon="inline-start" />
                    Logs
                  </Button>
                </div>
              </Field>
            </section>
          </div>
        )

      default: {
        const _exhaustive: never = activeSection
        return _exhaustive
      }
    }
  }

  return (
    <Dialog open={open} onOpenChange={handleOpenChange}>
      <DialogContent
        className="h-[min(32rem,calc(100dvh-2rem))] gap-0 overflow-hidden p-0 sm:max-w-[680px]"
        showCloseButton
      >
        <DialogHeader className="border-b border-border/60 px-5 py-3.5">
          <div className="flex items-center gap-2.5">
            <div className="flex size-8 shrink-0 items-center justify-center rounded-lg border bg-muted/60 text-primary">
              <SlidersHorizontalIcon className="size-4" />
            </div>
            <div className="min-w-0 space-y-0.5">
              <DialogTitle className="text-base">Preferences</DialogTitle>
              <DialogDescription className="min-h-4 truncate text-xs">
                {activeSectionMeta.description}
              </DialogDescription>
            </div>
          </div>
        </DialogHeader>

        <div className="grid min-h-0 flex-1 grid-cols-1 sm:grid-cols-[180px_1fr]">
          <nav
            aria-label="Preference categories"
            className="flex flex-row gap-1 border-b border-border/60 bg-muted/15 p-2 sm:flex-col sm:border-r sm:border-b-0 sm:p-2.5"
          >
            {PREFERENCES_SECTIONS.map((section) => {
              const selected = activeSection === section.id
              return (
                <button
                  key={section.id}
                  type="button"
                  onClick={() => setActiveSection(section.id)}
                  className={cn(
                    "flex items-center gap-2 rounded-md px-2.5 py-2 text-left text-xs font-medium transition-colors outline-none focus-visible:ring-2 focus-visible:ring-ring/60",
                    selected
                      ? "border border-border/80 bg-background text-foreground shadow-2xs"
                      : "border border-transparent text-muted-foreground hover:bg-muted/45 hover:text-foreground"
                  )}
                >
                  <span
                    className={cn(
                      selected ? "text-primary" : "text-muted-foreground"
                    )}
                  >
                    {sectionIcon(section.id)}
                  </span>
                  <span className="truncate">{section.label}</span>
                </button>
              )
            })}
          </nav>

          <DialogBody className="min-h-0 overflow-y-auto p-4 text-xs [&_[data-slot=field]]:items-center [&_[data-slot=field-content]]:gap-0.5 [&_[data-slot=field-description]]:text-[11px] [&_[data-slot=field-description]]:leading-4">
            {renderSectionContent()}
          </DialogBody>
        </div>
      </DialogContent>
    </Dialog>
  )
}
