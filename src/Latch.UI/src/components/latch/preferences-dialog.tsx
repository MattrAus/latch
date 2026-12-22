import { useCallback, useEffect, useRef, useState } from "react"
import {
  CheckIcon,
  CodeXmlIcon,
  CopyIcon,
  FolderOpenIcon,
  PencilIcon,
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
import { Switch } from "@/components/ui/switch"
import { ToggleGroup, ToggleGroupItem } from "@/components/ui/toggle-group"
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

  return (
    <Dialog open={open} onOpenChange={handleOpenChange}>
      <DialogContent className="sm:max-w-xl" showCloseButton>
        <DialogHeader>
          <div className="flex items-center gap-2.5">
            <div className="flex size-8 shrink-0 items-center justify-center rounded-lg border bg-muted/60 text-primary">
              <SlidersHorizontalIcon className="size-4" />
            </div>
            <div className="min-w-0 space-y-0.5">
              <DialogTitle className="text-base">Preferences</DialogTitle>
              <DialogDescription className="text-xs">
                Dragging, maximize, keyboard, zones, and startup.
              </DialogDescription>
            </div>
          </div>
        </DialogHeader>

        <DialogBody className="space-y-3.5 text-xs">
          <section className="space-y-3 rounded-md border bg-muted/20 p-3">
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
                    Off, always on drag, or a modifier chord + Drag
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
                  size="sm"
                  checked={general.animateWindowSnap ?? true}
                  onCheckedChange={(checked) =>
                    onUpdateGeneral({ animateWindowSnap: checked })
                  }
                />
              </Field>
            </FieldGroup>
          </section>

          <section className="space-y-3 rounded-md border bg-muted/20 p-3">
            <div className="text-[11px] font-semibold tracking-wide text-muted-foreground uppercase">
              Maximize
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
                  size="sm"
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
                  size="sm"
                  checked={general.captionSnapFlyout ?? true}
                  onCheckedChange={(checked) =>
                    onUpdateGeneral({ captionSnapFlyout: checked })
                  }
                />
              </Field>
            </FieldGroup>
          </section>

          <section className="space-y-3 rounded-md border bg-muted/20 p-3">
            <div className="text-[11px] font-semibold tracking-wide text-muted-foreground uppercase">
              Keyboard
            </div>
            <FieldGroup className="gap-3">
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
                    <span>zone move</span>
                  </FieldLabel>
                  <FieldDescription>
                    Move the focused window across Latch zones
                  </FieldDescription>
                </FieldContent>
                <Switch
                  id="pref-win-arrow"
                  size="sm"
                  checked={general.winArrowSnap ?? true}
                  onCheckedChange={(checked) =>
                    onUpdateGeneral({ winArrowSnap: checked })
                  }
                />
              </Field>
            </FieldGroup>
          </section>

          <section className="space-y-3 rounded-md border bg-muted/20 p-3">
            <div className="text-[11px] font-semibold tracking-wide text-muted-foreground uppercase">
              Zones
            </div>
            <FieldGroup className="gap-3">
              <Field orientation="horizontal">
                <FieldContent>
                  <FieldLabel>Zone gap</FieldLabel>
                  <FieldDescription>
                    Spacing between snapped zone edges
                  </FieldDescription>
                </FieldContent>
                <ToggleGroup
                  variant="outline"
                  size="sm"
                  spacing={0}
                  value={[String(general.zoneGapPx)]}
                  onValueChange={(vals) => {
                    if (vals[0] !== undefined) {
                      onUpdateGeneral({ zoneGapPx: Number(vals[0]) })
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
                  size="sm"
                  checked={general.preferEmptyZones ?? true}
                  onCheckedChange={(checked) =>
                    onUpdateGeneral({ preferEmptyZones: checked })
                  }
                />
              </Field>

              <Field orientation="horizontal">
                <FieldContent>
                  <FieldLabel htmlFor="pref-pack-vacate">
                    Fill an empty zone from next door
                  </FieldLabel>
                  <FieldDescription>
                    When a zone empties, slide a neighboring window in (one hop)
                  </FieldDescription>
                </FieldContent>
                <Switch
                  id="pref-pack-vacate"
                  size="sm"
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
                    Hint the last zone per app on drag — never auto-places
                  </FieldDescription>
                </FieldContent>
                <div className="flex items-center gap-2">
                  {onClearSpatialMemory ? (
                    <Button
                      type="button"
                      variant="ghost"
                      size="sm"
                      className="h-7 px-2 text-xs"
                      onClick={onClearSpatialMemory}
                    >
                      Clear
                    </Button>
                  ) : null}
                  <Switch
                    id="pref-spatial-memory"
                    size="sm"
                    checked={general.softSpatialMemory ?? true}
                    onCheckedChange={(checked) =>
                      onUpdateGeneral({ softSpatialMemory: checked })
                    }
                  />
                </div>
              </Field>
            </FieldGroup>
          </section>

          <section className="space-y-3 rounded-md border bg-muted/20 p-3">
            <div className="text-[11px] font-semibold tracking-wide text-muted-foreground uppercase">
              System &amp; Privacy
            </div>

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
                  size="sm"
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
                  size="sm"
                  checked={general.alwaysRunAsAdmin ?? false}
                  onCheckedChange={(checked) =>
                    onUpdateGeneral({ alwaysRunAsAdmin: checked })
                  }
                />
              </Field>

              <div className="space-y-2">
                <Field orientation="horizontal">
                  <FieldContent>
                    <div className="flex flex-wrap items-center gap-1.5">
                      <FieldLabel htmlFor="pref-telemetry">
                        Anonymous usage stats
                      </FieldLabel>
                      <button
                        type="button"
                        onClick={() => setShowPayload((v) => !v)}
                        className={cn(
                          "inline-flex items-center gap-1 rounded border px-1.5 py-px text-[10px] font-medium transition-colors",
                          showPayload
                            ? "border-primary/40 bg-primary/12 text-primary"
                            : "border-border/80 bg-background/60 text-muted-foreground hover:border-primary/40 hover:text-foreground"
                        )}
                      >
                        <CodeXmlIcon className="size-2.5 text-primary" />
                        {showPayload ? "Hide payload" : "Inspect payload"}
                      </button>
                    </div>
                    <FieldDescription>
                      Zero PII — turning off deletes install ID
                    </FieldDescription>
                  </FieldContent>
                  <Switch
                    id="pref-telemetry"
                    size="sm"
                    checked={telemetry.enabled}
                    onCheckedChange={(checked) =>
                      onUpdateGeneral({ telemetryEnabled: checked })
                    }
                  />
                </Field>

                {showPayload ? (
                  <div className="space-y-1.5 rounded-md border bg-background/65 p-2.5">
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
                    <pre className="max-h-36 overflow-auto font-mono text-[10.5px] leading-relaxed text-muted-foreground">
                      {telemetry.previewJson}
                    </pre>
                  </div>
                ) : null}
              </div>

              <Field orientation="horizontal">
                <FieldContent className="min-w-0">
                  <FieldLabel>Configuration file</FieldLabel>
                  <FieldDescription
                    className="truncate font-mono text-[10.5px]"
                    title={configPath}
                  >
                    {configFolderHint || configPath}
                  </FieldDescription>
                </FieldContent>
                <div className="flex shrink-0 flex-col gap-1.5">
                  <Button
                    type="button"
                    variant="outline"
                    size="xs"
                    onClick={onOpenConfigFolder}
                  >
                    <FolderOpenIcon data-icon="inline-start" />
                    Open config folder
                  </Button>
                  <Button
                    type="button"
                    variant="outline"
                    size="xs"
                    onClick={onOpenLogsFolder}
                  >
                    <FolderOpenIcon data-icon="inline-start" />
                    Open logs folder
                  </Button>
                </div>
              </Field>
            </FieldGroup>
          </section>
        </DialogBody>
      </DialogContent>
    </Dialog>
  )
}
