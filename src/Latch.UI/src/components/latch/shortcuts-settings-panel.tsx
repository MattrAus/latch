import { useCallback, useEffect, useMemo, useRef, useState } from "react"
import {
  ChevronDownIcon,
  RotateCcwIcon,
  SlidersHorizontalIcon,
  XIcon,
} from "lucide-react"
import { Alert, AlertDescription } from "@/components/ui/alert"
import { Button } from "@/components/ui/button"
import { Kbd, KbdGroup } from "@/components/ui/kbd"
import {
  DRAG_SNAP_MOD_SHIFT,
  dragSnapKeycaps,
  sendCommand,
  subscribeHostEvents,
  type ShortcutBindingDto,
} from "@/lib/bridge"
import { cn } from "@/lib/utils"

interface ShortcutsSettingsPanelProps {
  bindings: ShortcutBindingDto[]
  hotkeyRegistrationIssueCount: number
  winArrowSnap?: boolean
  dragSnapEnabled?: boolean
  dragSnapModifiers?: number
  activeZoneCount?: number
  onOpenPreferences?: () => void
}

interface StaticShortcutItem {
  keys: string[]
  label: string
  configurableInPrefs?: boolean
}

const GROUP_TITLES: Record<ShortcutBindingDto["group"], string> = {
  snap: "Window Placement",
  layouts: "Layouts & Editor",
  force: "Borderless Framing",
}

function staticSnapItems(
  dragSnapEnabled: boolean,
  dragSnapModifiers: number
): StaticShortcutItem[] {
  const items: StaticShortcutItem[] = []
  if (dragSnapEnabled) {
    items.push({
      keys: dragSnapKeycaps(true, dragSnapModifiers),
      label:
        "Snap on release; span adjacent zones near a shared seam; wheel or 1–9 switch presets",
      configurableInPrefs: true,
    })
    if (dragSnapModifiers !== 0) {
      items.push({
        keys: ["Drag"],
        label: "Distance-snap to nearby window edges when close",
      })
    }
  }

  items.push({
    keys: ["Win", "↑", "↓", "←", "→"],
    label: "Move focused window across Latch zones",
    configurableInPrefs: true,
  })
  return items
}

const MOD_ALT = 0x0001
const MOD_CONTROL = 0x0002
const MOD_SHIFT = 0x0004
const MOD_WIN = 0x0008

function virtualKeyFromKeyboardEvent(event: KeyboardEvent): number | null {
  const code = event.code
  const digitMatch = /^Digit(\d)$/.exec(code)
  if (digitMatch) return 0x30 + Number(digitMatch[1])

  const numpadMatch = /^Numpad(\d)$/.exec(code)
  if (numpadMatch) return 0x60 + Number(numpadMatch[1])

  const keyMatch = /^Key([A-Z])$/.exec(code)
  if (keyMatch) return keyMatch[1].charCodeAt(0)

  const fnMatch = /^F(\d{1,2})$/.exec(code)
  if (fnMatch) {
    const fnNum = Number(fnMatch[1])
    if (fnNum >= 1 && fnNum <= 24) return 0x6f + fnNum
  }

  if (event.key.length === 1) {
    const ch = event.key.toUpperCase()
    if (/^[A-Z0-9]$/.test(ch)) return ch.charCodeAt(0)
  }

  const codeMap: Record<string, number> = {
    Space: 0x20,
    Enter: 0x0d,
    Tab: 0x09,
    Backspace: 0x08,
    Delete: 0x2e,
    Insert: 0x2d,
    Home: 0x24,
    End: 0x23,
    PageUp: 0x21,
    PageDown: 0x22,
    ArrowLeft: 0x25,
    ArrowUp: 0x26,
    ArrowRight: 0x27,
    ArrowDown: 0x28,
    Minus: 0xbd,
    Equal: 0xbb,
    Comma: 0xbc,
    Period: 0xbe,
    Slash: 0xbf,
    Semicolon: 0xba,
    Quote: 0xde,
    BracketLeft: 0xdb,
    BracketRight: 0xdd,
    Backslash: 0xdc,
    Backquote: 0xc0,
  }

  return codeMap[code] ?? null
}

/** Expand host key tokens into individual keycap labels (shadcn Kbd style). */
function expandKeyTokens(keys: string[]): string[] {
  const out: string[] = []
  for (const raw of keys) {
    const key = raw.trim()
    if (!key) continue
    if (key === "←↑↓→" || key === "↑↓←→") {
      out.push("↑", "↓", "←", "→")
      continue
    }
    // Host may send a single "Alt+Win+S" display string — split it.
    if (key.includes("+") && key.length > 1) {
      out.push(
        ...key
          .split("+")
          .map((part) => part.trim())
          .filter(Boolean)
      )
      continue
    }
    out.push(formatKeycapLabel(key))
  }
  return out
}

function formatKeycapLabel(key: string): string {
  switch (key.toLowerCase()) {
    case "control":
    case "ctrl":
      return "Ctrl"
    case "escape":
    case "esc":
      return "Esc"
    case "arrowup":
    case "up":
      return "↑"
    case "arrowdown":
    case "down":
      return "↓"
    case "arrowleft":
    case "left":
      return "←"
    case "arrowright":
    case "right":
      return "→"
    case "pageup":
    case "pgup":
      return "PgUp"
    case "pagedown":
    case "pgdn":
      return "PgDn"
    default:
      // Single letters / digits stay uppercase for keycap look.
      if (/^[a-z]$/.test(key)) return key.toUpperCase()
      return key
  }
}

function ShortcutKeys({
  keys,
  disabled,
  className,
}: {
  keys: string[]
  disabled?: boolean
  className?: string
}) {
  if (disabled || (keys.length === 1 && keys[0] === "Disabled")) {
    return (
      <span className="text-[11px] font-normal text-muted-foreground">
        Disabled
      </span>
    )
  }

  const caps = expandKeyTokens(keys)
  if (caps.length === 0) {
    return null
  }

  const isArrow = (key: string) =>
    key === "↑" || key === "↓" || key === "←" || key === "→"

  return (
    <KbdGroup className={cn("shrink-0", className)}>
      {caps.map((key, index) => {
        const prev = caps[index - 1]
        // Chord separators between modifiers/keys; pack arrow fans tight (Win ←↑↓→).
        const showPlus =
          index > 0 && !(isArrow(key) && prev !== undefined && isArrow(prev))
        return (
          <span
            key={`${key}-${index}`}
            className="inline-flex items-center gap-1"
          >
            {showPlus ? (
              <span className="px-0.5 text-[10px] text-muted-foreground/70">
                +
              </span>
            ) : null}
            <Kbd>{key}</Kbd>
          </span>
        )
      })}
    </KbdGroup>
  )
}

function zoneShortLabel(binding: ShortcutBindingDto): string {
  const match = /^zone(\d+)$/i.exec(binding.id)
  if (match) {
    return `Zone ${match[1]}`
  }
  return binding.label
}

function isZoneBinding(binding: ShortcutBindingDto): boolean {
  return /^zone\d+$/i.test(binding.id)
}

function EditableShortcutRow({
  binding,
  isRecording,
  heldModifiers,
  captureHint,
  compact = false,
  showUnavailableDetail = true,
  onStartRecording,
  onCancelRecording,
  onClearBinding,
  onResetBinding,
}: {
  binding: ShortcutBindingDto
  isRecording: boolean
  heldModifiers: string[]
  captureHint: string | null
  compact?: boolean
  showUnavailableDetail?: boolean
  onStartRecording: () => void
  onCancelRecording: () => void
  onClearBinding: () => void
  onResetBinding: () => void
}) {
  const rowRef = useRef<HTMLDivElement | null>(null)
  const label = compact ? zoneShortLabel(binding) : binding.label

  useEffect(() => {
    if (!isRecording) {
      return
    }

    const onPointerDownOutside = (event: PointerEvent) => {
      if (
        rowRef.current &&
        event.target instanceof Node &&
        !rowRef.current.contains(event.target)
      ) {
        onCancelRecording()
      }
    }

    window.addEventListener("pointerdown", onPointerDownOutside, true)
    return () =>
      window.removeEventListener("pointerdown", onPointerDownOutside, true)
  }, [isRecording, onCancelRecording])

  return (
    <div
      ref={rowRef}
      className={cn(
        "flex items-center justify-between gap-3 px-3 transition-colors",
        compact ? "py-1.5" : "py-2",
        isRecording && "bg-primary/[0.04]"
      )}
    >
      <div className="min-w-0 space-y-0.5">
        <span className="block text-[13px] leading-snug text-foreground">
          {label}
        </span>
        {isRecording ? (
          <span className="block text-[11px] leading-snug text-primary">
            {captureHint ??
              "Ctrl/Alt/Shift/Win + key · Backspace disables · Esc cancels"}
          </span>
        ) : binding.unavailable && showUnavailableDetail ? (
          <span className="block text-[11px] leading-snug text-destructive">
            Could not register — click to choose another shortcut.
          </span>
        ) : null}
      </div>

      <div className="flex shrink-0 items-center gap-1">
        {!isRecording && binding.isCustom ? (
          <Button
            type="button"
            variant="ghost"
            size="icon-xs"
            title="Reset to default shortcut"
            aria-label={`Reset ${binding.label} to default`}
            onClick={onResetBinding}
            className="text-muted-foreground hover:text-foreground"
          >
            <RotateCcwIcon className="size-3.5" />
          </Button>
        ) : null}

        <button
          type="button"
          title={
            binding.unavailable && !isRecording
              ? "Could not register — click to choose another shortcut"
              : `Click to change shortcut for ${binding.label}`
          }
          aria-label={
            binding.unavailable && !isRecording
              ? `Could not register ${binding.label}. Click to choose another shortcut.`
              : `Change shortcut for ${binding.label}`
          }
          className={cn(
            "inline-flex h-8 min-w-[7.5rem] items-center justify-center rounded-md border border-border/70 bg-muted/20 px-2 transition-colors",
            "hover:border-primary/45 hover:bg-muted/45 focus-visible:border-ring focus-visible:ring-2 focus-visible:ring-ring/50 focus-visible:outline-none",
            isRecording && "border-primary bg-primary/[0.06] ring-2 ring-primary/40",
            binding.unavailable &&
              !isRecording &&
              "border-destructive/45 bg-destructive/[0.04]"
          )}
          onClick={() => {
            if (isRecording) {
              onCancelRecording()
            } else {
              onStartRecording()
            }
          }}
        >
          {isRecording ? (
            heldModifiers.length > 0 ? (
              <ShortcutKeys keys={heldModifiers} />
            ) : (
              <span className="px-1 text-[11px] font-medium text-primary">
                Press keys…
              </span>
            )
          ) : (
            <ShortcutKeys keys={binding.keys} disabled={binding.isDisabled} />
          )}
        </button>

        {isRecording ? (
          <>
            <Button
              type="button"
              variant="ghost"
              size="xs"
              title="Disable shortcut (Backspace)"
              onClick={onClearBinding}
              className="h-7 px-1.5 text-xs text-muted-foreground hover:text-foreground"
            >
              Disable
            </Button>
            <Button
              type="button"
              variant="ghost"
              size="icon-sm"
              title="Cancel recording (Esc)"
              aria-label="Cancel shortcut recording"
              onClick={onCancelRecording}
              className="size-7 text-muted-foreground hover:text-foreground"
            >
              <XIcon className="size-3.5" />
            </Button>
          </>
        ) : null}
      </div>
    </div>
  )
}

function StaticShortcutRow({
  item,
  onOpenPreferences,
}: {
  item: StaticShortcutItem
  onOpenPreferences?: () => void
}) {
  return (
    <div className="flex items-center justify-between gap-3 px-3 py-2">
      <div className="min-w-0 space-y-0.5">
        <span className="block text-[13px] leading-snug text-foreground">
          {item.label}
        </span>
        {item.configurableInPrefs && onOpenPreferences ? (
          <button
            type="button"
            onClick={onOpenPreferences}
            className="inline-flex items-center gap-1 text-[11px] font-medium text-muted-foreground transition-colors hover:text-primary focus-visible:text-primary focus-visible:outline-none"
          >
            <SlidersHorizontalIcon className="size-2.5" />
            <span>Configure in Preferences</span>
          </button>
        ) : null}
      </div>
      <ShortcutKeys keys={item.keys} />
    </div>
  )
}

export function ShortcutsSettingsPanel({
  bindings,
  hotkeyRegistrationIssueCount,
  winArrowSnap,
  dragSnapEnabled = true,
  dragSnapModifiers = DRAG_SNAP_MOD_SHIFT,
  activeZoneCount = 4,
  onOpenPreferences,
}: ShortcutsSettingsPanelProps) {
  const [loadNoteDismissed, setLoadNoteDismissed] = useState(false)
  const [showAllZones, setShowAllZones] = useState(false)
  const [recordingId, setRecordingId] = useState<string | null>(null)
  const [heldModifiers, setHeldModifiers] = useState<string[]>([])
  const [captureHint, setCaptureHint] = useState<string | null>(null)
  const hasNativeBridge = Boolean(window.chrome?.webview)

  const bindingsByGroup = useMemo(() => {
    const grouped: Record<ShortcutBindingDto["group"], ShortcutBindingDto[]> = {
      snap: [],
      layouts: [],
      force: [],
    }
    for (const binding of bindings) {
      grouped[binding.group].push(binding)
    }
    return grouped
  }, [bindings])

  const snapGeneralBindings = useMemo(
    () => bindingsByGroup.snap.filter((b) => !isZoneBinding(b)),
    [bindingsByGroup.snap]
  )

  const zoneBindings = useMemo(
    () => bindingsByGroup.snap.filter(isZoneBinding),
    [bindingsByGroup.snap]
  )

  const primaryZoneCutoff = Math.max(4, activeZoneCount)
  const extraZonesHaveActivity = useMemo(
    () =>
      zoneBindings.slice(primaryZoneCutoff).some(
        (b) => b.isCustom || b.unavailable || recordingId === b.id
      ),
    [primaryZoneCutoff, recordingId, zoneBindings]
  )
  const canCollapseExtraZones =
    zoneBindings.length > primaryZoneCutoff && !extraZonesHaveActivity
  const visibleZoneBindings =
    canCollapseExtraZones && !showAllZones
      ? zoneBindings.slice(0, primaryZoneCutoff)
      : zoneBindings

  const cancelCapture = useCallback(() => {
    setRecordingId(null)
    setHeldModifiers([])
    setCaptureHint(null)
    sendCommand({ type: "cancelShortcutCapture" })
  }, [])

  // Subscribe to native C# WH_KEYBOARD_LL capture state events (works for Win+..., Alt+Win+..., Esc, etc.)
  useEffect(() => {
    return subscribeHostEvents((evt) => {
      if (evt.type === "shortcutCapture") {
        setRecordingId(evt.actionId)
        setHeldModifiers(evt.heldModifiers ?? [])
        setCaptureHint(evt.hint ?? null)
      }
    })
  }, [])

  // Ensure native capture hook is always released if user switches away from the Shortcuts tab
  useEffect(() => {
    return () => {
      sendCommand({ type: "cancelShortcutCapture" })
    }
  }, [])

  // Browser-only dev fallback when running `pnpm dev` outside WebView2
  useEffect(() => {
    if (!recordingId || hasNativeBridge) {
      return
    }

    const onKeyDown = (event: KeyboardEvent) => {
      event.preventDefault()
      event.stopPropagation()

      if (event.key === "Escape") {
        cancelCapture()
        return
      }

      let modifiers = 0
      if (event.ctrlKey) modifiers |= MOD_CONTROL
      if (event.shiftKey) modifiers |= MOD_SHIFT
      if (event.altKey) modifiers |= MOD_ALT
      if (event.metaKey) modifiers |= MOD_WIN

      if (
        modifiers === 0 &&
        (event.key === "Backspace" || event.key === "Delete")
      ) {
        sendCommand({ type: "clearShortcut", actionId: recordingId })
        setRecordingId(null)
        return
      }

      if (
        event.key === "Control" ||
        event.key === "Shift" ||
        event.key === "Alt" ||
        event.key === "Meta"
      ) {
        const mods: string[] = []
        if (event.ctrlKey) mods.push("Ctrl")
        if (event.shiftKey) mods.push("Shift")
        if (event.altKey) mods.push("Alt")
        if (event.metaKey) mods.push("Win")
        setHeldModifiers(mods)
        return
      }

      if (modifiers === 0) {
        setCaptureHint("Include Ctrl, Alt, Shift, or Win + a key (Esc cancels)")
        return
      }

      const vk = virtualKeyFromKeyboardEvent(event)
      if (!vk) {
        return
      }

      sendCommand({
        type: "setShortcut",
        actionId: recordingId,
        modifiers,
        virtualKey: vk,
      })
      setRecordingId(null)
      setHeldModifiers([])
      setCaptureHint(null)
    }

    window.addEventListener("keydown", onKeyDown, true)
    return () => window.removeEventListener("keydown", onKeyDown, true)
  }, [cancelCapture, hasNativeBridge, recordingId])

  const startCapture = (actionId: string) => {
    setRecordingId(actionId)
    setHeldModifiers([])
    setCaptureHint(null)
    sendCommand({ type: "beginShortcutCapture", actionId })
  }

  const clearBinding = (actionId: string) => {
    sendCommand({ type: "clearShortcut", actionId })
    setRecordingId(null)
    setHeldModifiers([])
    setCaptureHint(null)
  }

  const showLoadNote =
    hotkeyRegistrationIssueCount > 0 &&
    !loadNoteDismissed &&
    recordingId === null

  const snapStaticItems = staticSnapItems(
    dragSnapEnabled,
    dragSnapModifiers
  ).filter(
    (item) => item.keys[0] !== "Win" || winArrowSnap !== false
  )

  return (
    <div className="mx-auto flex w-full max-w-5xl flex-col gap-3">
      <div className="space-y-0.5">
        <h2 className="text-sm font-semibold tracking-tight text-foreground">
          Keyboard Shortcuts
        </h2>
        <p className="text-xs text-muted-foreground">
          Global shortcuts active while Latch runs in the system tray. Click a
          binding to record a new combination; Backspace disables, Esc cancels.
          {winArrowSnap === false
            ? " Win+Arrow snapping is off in Preferences."
            : null}
        </p>
      </div>

      {showLoadNote ? (
        <Alert className="relative pr-10">
          <AlertDescription className="text-xs leading-relaxed">
            Some shortcuts could not register — click a binding below to choose
            another key combination.
          </AlertDescription>
          <Button
            type="button"
            variant="ghost"
            size="icon-sm"
            className="absolute top-1 right-1 size-7"
            aria-label="Dismiss"
            onClick={() => setLoadNoteDismissed(true)}
          >
            <XIcon className="size-3.5" />
          </Button>
        </Alert>
      ) : null}

      <div className="grid grid-cols-1 items-start gap-3 md:grid-cols-2">
        <section className="overflow-hidden rounded-lg border bg-card">
          <div className="border-b bg-muted/25 px-3 py-1.5">
            <h3 className="text-xs font-medium text-muted-foreground">
              {GROUP_TITLES.snap}
            </h3>
          </div>
          <div className="divide-y divide-border/60">
            {snapStaticItems.map((item) => (
              <StaticShortcutRow
                key={item.label}
                item={item}
                onOpenPreferences={onOpenPreferences}
              />
            ))}
            {snapGeneralBindings.map((binding) => (
              <EditableShortcutRow
                key={binding.id}
                binding={binding}
                isRecording={recordingId === binding.id}
                heldModifiers={
                  recordingId === binding.id ? heldModifiers : []
                }
                captureHint={recordingId === binding.id ? captureHint : null}
                onStartRecording={() => startCapture(binding.id)}
                onCancelRecording={cancelCapture}
                onClearBinding={() => clearBinding(binding.id)}
                onResetBinding={() =>
                  sendCommand({ type: "resetShortcut", actionId: binding.id })
                }
              />
            ))}
          </div>
        </section>

        <div className="flex flex-col gap-3">
          {(["layouts", "force"] as const).map((groupId) => {
            const editable = bindingsByGroup[groupId]
            if (editable.length === 0) {
              return null
            }

            return (
              <section
                key={groupId}
                className="overflow-hidden rounded-lg border bg-card"
              >
                <div className="border-b bg-muted/25 px-3 py-1.5">
                  <h3 className="text-xs font-medium text-muted-foreground">
                    {GROUP_TITLES[groupId]}
                  </h3>
                </div>
                <div className="divide-y divide-border/60">
                  {editable.map((binding) => (
                    <EditableShortcutRow
                      key={binding.id}
                      binding={binding}
                      isRecording={recordingId === binding.id}
                      heldModifiers={
                        recordingId === binding.id ? heldModifiers : []
                      }
                      captureHint={
                        recordingId === binding.id ? captureHint : null
                      }
                      onStartRecording={() => startCapture(binding.id)}
                      onCancelRecording={cancelCapture}
                      onClearBinding={() => clearBinding(binding.id)}
                      onResetBinding={() =>
                        sendCommand({
                          type: "resetShortcut",
                          actionId: binding.id,
                        })
                      }
                    />
                  ))}
                </div>
              </section>
            )
          })}
        </div>

        {zoneBindings.length > 0 ? (
          <section className="overflow-hidden rounded-lg border bg-card md:col-span-2">
            <div className="flex items-center justify-between gap-2 border-b bg-muted/25 px-3 py-1.5">
              <h3 className="text-xs font-medium text-muted-foreground">
                Send to zone
              </h3>
              {canCollapseExtraZones ? (
                <button
                  type="button"
                  onClick={() => setShowAllZones((v) => !v)}
                  className="inline-flex items-center gap-1 rounded px-1.5 py-0.5 text-[11px] font-medium text-muted-foreground transition-colors hover:bg-muted hover:text-foreground focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring/60"
                >
                  <span>
                    {showAllZones
                      ? `Hide Zones ${primaryZoneCutoff + 1}–${zoneBindings.length}`
                      : `Show Zones ${primaryZoneCutoff + 1}–${zoneBindings.length}`}
                  </span>
                  <ChevronDownIcon
                    className={cn(
                      "size-3 transition-transform duration-150",
                      showAllZones && "rotate-180"
                    )}
                  />
                </button>
              ) : null}
            </div>
            <div className="grid grid-cols-1 gap-px bg-border/60 sm:grid-cols-2 lg:grid-cols-3">
              {visibleZoneBindings.map((binding) => (
                <div key={binding.id} className="bg-card">
                  <EditableShortcutRow
                    binding={binding}
                    compact
                    showUnavailableDetail={false}
                    isRecording={recordingId === binding.id}
                    heldModifiers={
                      recordingId === binding.id ? heldModifiers : []
                    }
                    captureHint={
                      recordingId === binding.id ? captureHint : null
                    }
                    onStartRecording={() => startCapture(binding.id)}
                    onCancelRecording={cancelCapture}
                    onClearBinding={() => clearBinding(binding.id)}
                    onResetBinding={() =>
                      sendCommand({
                        type: "resetShortcut",
                        actionId: binding.id,
                      })
                    }
                  />
                </div>
              ))}
            </div>
          </section>
        ) : null}
      </div>
    </div>
  )
}
