import { useState } from "react"
import {
  CheckIcon,
  CodeXmlIcon,
  CopyIcon,
  FolderOpenIcon,
  MoonIcon,
  SlidersHorizontalIcon,
  SunIcon,
} from "lucide-react"
import { useTheme, type Theme } from "@/components/theme-provider"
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
import { Switch } from "@/components/ui/switch"
import { ToggleGroup, ToggleGroupItem } from "@/components/ui/toggle-group"
import type { GeneralDto, TelemetryDto } from "@/lib/bridge"
import { cn } from "@/lib/utils"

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
  onOpenConfigFolder: () => void
}

export function PreferencesDialog({
  open,
  onOpenChange,
  general,
  telemetry,
  configPath,
  isElevated,
  onUpdateGeneral,
  onOpenConfigFolder,
}: PreferencesDialogProps) {
  const { theme, setTheme } = useTheme()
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
      <DialogContent className="sm:max-w-md" showCloseButton>
        <DialogHeader>
          <div className="flex items-center gap-2.5">
            <div className="flex size-8 shrink-0 items-center justify-center rounded-lg border bg-muted/60 text-primary">
              <SlidersHorizontalIcon className="size-4" />
            </div>
            <div className="min-w-0 space-y-0.5">
              <DialogTitle className="text-base">Preferences</DialogTitle>
              <DialogDescription className="text-xs">
                Window snapping, zone appearance, and startup behavior.
              </DialogDescription>
            </div>
          </div>
        </DialogHeader>

        <DialogBody className="space-y-3.5 text-xs">
          <section className="space-y-3 rounded-md border bg-muted/20 p-3">
            <div className="text-[11px] font-semibold tracking-wide text-muted-foreground uppercase">
              Window Snapping
            </div>

            <FieldGroup className="gap-3">
              <Field orientation="horizontal">
                <FieldContent>
                  <FieldLabel htmlFor="pref-shift-drag">
                    Shift + Drag to snap
                  </FieldLabel>
                  <FieldDescription>
                    Hold Shift while dragging a window
                  </FieldDescription>
                </FieldContent>
                <Switch
                  id="pref-shift-drag"
                  size="sm"
                  checked={general.shiftDragSnap}
                  onCheckedChange={(checked) =>
                    onUpdateGeneral({ shiftDragSnap: checked })
                  }
                />
              </Field>

              <Field orientation="horizontal">
                <FieldContent>
                  <FieldLabel htmlFor="pref-max-snap">
                    Maximize into zone
                  </FieldLabel>
                  <FieldDescription>
                    Hold Shift while maximizing for full screen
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
                    Caption snap flyout
                  </FieldLabel>
                  <FieldDescription>
                    Hover maximize to pick a Latch zone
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

              <Field orientation="horizontal">
                <FieldContent>
                  <FieldLabel htmlFor="pref-win-arrow">
                    Win + Arrow zone move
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
              Zones &amp; Appearance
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
                  <FieldLabel>Appearance</FieldLabel>
                  <FieldDescription>
                    Follow Windows or force light / dark
                  </FieldDescription>
                </FieldContent>
                <ToggleGroup
                  variant="outline"
                  size="sm"
                  spacing={0}
                  value={[theme]}
                  onValueChange={(vals) => {
                    const next = vals[0] as Theme | undefined
                    if (
                      next === "system" ||
                      next === "light" ||
                      next === "dark"
                    ) {
                      setTheme(next)
                    }
                  }}
                >
                  <ToggleGroupItem value="system" className="px-2 text-xs">
                    System
                  </ToggleGroupItem>
                  <ToggleGroupItem
                    value="light"
                    className="gap-1 px-2 text-xs"
                  >
                    <SunIcon className="size-3" />
                    Light
                  </ToggleGroupItem>
                  <ToggleGroupItem value="dark" className="gap-1 px-2 text-xs">
                    <MoonIcon className="size-3" />
                    Dark
                  </ToggleGroupItem>
                </ToggleGroup>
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
                <Button
                  type="button"
                  variant="outline"
                  size="xs"
                  onClick={onOpenConfigFolder}
                  className="shrink-0"
                >
                  <FolderOpenIcon data-icon="inline-start" />
                  Open config folder
                </Button>
              </Field>
            </FieldGroup>
          </section>
        </DialogBody>
      </DialogContent>
    </Dialog>
  )
}
