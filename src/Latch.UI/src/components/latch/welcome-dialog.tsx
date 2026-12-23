import { useMemo, useState } from "react"
import {
  ActivityIcon,
  ArrowLeftIcon,
  CheckIcon,
  CodeXmlIcon,
  CopyIcon,
  PowerIcon,
  ShieldCheckIcon,
} from "lucide-react"
import { Button } from "@/components/ui/button"
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle,
} from "@/components/ui/dialog"
import { Switch } from "@/components/ui/switch"

interface WelcomeDialogProps {
  open: boolean
  appVersion: string
  isElevated: boolean
  telemetryPreviewJson: string
  onComplete: (choices: {
    alwaysRunAsAdmin: boolean
    startWithWindows: boolean
    telemetryEnabled: boolean
  }) => void
}

interface ParsedPayload {
  event: string
  installId: string
  appVersion: string
  osBuild: number
  arch: string
  isElevated: boolean
  monitorCount: number
  primaryAspect: string
  settings: {
    dragSnapEnabled: boolean
    dragSnapModifiers: number
    snapOnMaximize: boolean
    captionSnapFlyout: boolean
    animateWindowSnap: boolean
    winArrowSnap: boolean
    zoneGapPx: number
    startWithWindows: boolean
    alwaysRunAsAdmin: boolean
    ruleCount: number
    customPresetCount: number
  }
}

function parsePreviewPayload(
  rawJson: string,
  appVersion: string,
  alwaysRunAsAdmin: boolean,
  startWithWindows: boolean,
  isElevated: boolean
): ParsedPayload {
  try {
    const parsed = JSON.parse(rawJson) as Partial<ParsedPayload>
    const s = parsed.settings
    return {
      event: parsed.event ?? "install",
      installId: parsed.installId ?? "00000000-0000-4000-8000-000000000000",
      appVersion: parsed.appVersion ?? appVersion,
      osBuild: parsed.osBuild ?? 26100,
      arch: parsed.arch ?? "X64",
      isElevated: isElevated || alwaysRunAsAdmin,
      monitorCount: parsed.monitorCount ?? 1,
      primaryAspect: parsed.primaryAspect ?? "16:9",
      settings: {
        dragSnapEnabled:
          typeof s?.dragSnapEnabled === "boolean" ? s.dragSnapEnabled : true,
        dragSnapModifiers:
          typeof s?.dragSnapModifiers === "number" ? s.dragSnapModifiers : 0x0004,
        snapOnMaximize: s?.snapOnMaximize ?? true,
        captionSnapFlyout: s?.captionSnapFlyout ?? true,
        animateWindowSnap: s?.animateWindowSnap ?? true,
        winArrowSnap: s?.winArrowSnap ?? true,
        zoneGapPx: s?.zoneGapPx ?? 0,
        startWithWindows,
        alwaysRunAsAdmin,
        ruleCount: s?.ruleCount ?? 0,
        customPresetCount: s?.customPresetCount ?? 0,
      },
    }
  } catch {
    return {
      event: "install",
      installId: "00000000-0000-4000-8000-000000000000",
      appVersion,
      osBuild: 26100,
      arch: "X64",
      isElevated: isElevated || alwaysRunAsAdmin,
      monitorCount: 1,
      primaryAspect: "16:9",
      settings: {
        dragSnapEnabled: true,
        dragSnapModifiers: 0x0004,
        snapOnMaximize: true,
        captionSnapFlyout: true,
        animateWindowSnap: true,
        winArrowSnap: true,
        zoneGapPx: 0,
        startWithWindows,
        alwaysRunAsAdmin,
        ruleCount: 0,
        customPresetCount: 0,
      },
    }
  }
}

function JsonKey({ name }: { name: string }) {
  return <span className="text-foreground/85">&quot;{name}&quot;</span>
}

function JsonStr({ value }: { value: string }) {
  return <span className="text-emerald-500 dark:text-emerald-400">&quot;{value}&quot;</span>
}

function JsonVal({ value }: { value: boolean | number }) {
  return <span className="text-primary">{String(value)}</span>
}

export function WelcomeDialog({
  open,
  appVersion,
  isElevated,
  telemetryPreviewJson,
  onComplete,
}: WelcomeDialogProps) {
  const [alwaysRunAsAdmin, setAlwaysRunAsAdmin] = useState(false)
  const [startWithWindows, setStartWithWindows] = useState(true)
  const [telemetryEnabled, setTelemetryEnabled] = useState(false)
  const [inspectingPayload, setInspectingPayload] = useState(false)
  const [copied, setCopied] = useState(false)

  const payload = useMemo(
    () =>
      parsePreviewPayload(
        telemetryPreviewJson,
        appVersion,
        alwaysRunAsAdmin,
        startWithWindows,
        isElevated
      ),
    [
      appVersion,
      alwaysRunAsAdmin,
      isElevated,
      startWithWindows,
      telemetryPreviewJson,
    ]
  )

  const handleCopyJson = async () => {
    try {
      await navigator.clipboard.writeText(JSON.stringify(payload, null, 2))
      setCopied(true)
      window.setTimeout(() => setCopied(false), 1600)
    } catch {
      // Ignore clipboard errors in restricted contexts.
    }
  }

  return (
    <Dialog
      open={open}
      onOpenChange={() => {
        // Explicit confirmation via Get Started saves consent & elevation intentionally.
      }}
    >
      <DialogContent
        className="gap-4 overflow-visible p-5 sm:max-w-lg"
        showCloseButton={false}
      >
        <DialogHeader>
          <div className="flex items-center gap-3">
            <div className="grid size-9 shrink-0 grid-cols-[1.2fr_1fr] gap-0.5 rounded-lg border bg-muted/60 p-1.5">
              <div className="rounded-[2px] bg-primary" />
              <div className="grid grid-rows-2 gap-0.5">
                <div className="rounded-[2px] bg-foreground/70" />
                <div className="rounded-[2px] bg-foreground/35" />
              </div>
            </div>
            <div className="min-w-0 space-y-0.5">
              <div className="flex flex-wrap items-center gap-2">
                <DialogTitle>Welcome to Latch</DialogTitle>
                <span className="rounded bg-muted px-1.5 py-0.5 font-mono text-[10px] text-muted-foreground">
                  v{appVersion}
                </span>
              </div>
              <DialogDescription className="text-xs">
                One-time setup — change any of these anytime in Preferences.
              </DialogDescription>
            </div>
          </div>
        </DialogHeader>

        {inspectingPayload ? (
          <div className="flex flex-col gap-2.5">
            <div className="flex items-center justify-between gap-2">
              <button
                type="button"
                onClick={() => setInspectingPayload(false)}
                className="inline-flex items-center gap-1.5 text-xs font-medium text-muted-foreground transition-colors hover:text-foreground"
              >
                <ArrowLeftIcon className="size-3.5" />
                Back to setup
              </button>

              <div className="flex items-center gap-2">
                <label
                  htmlFor="payload-telemetry-toggle"
                  className="cursor-pointer text-[11px] text-muted-foreground"
                >
                  Share stats
                </label>
                <Switch
                  id="payload-telemetry-toggle"
                  size="sm"
                  checked={telemetryEnabled}
                  onCheckedChange={setTelemetryEnabled}
                />
                <Button
                  type="button"
                  variant="outline"
                  size="xs"
                  onClick={handleCopyJson}
                  className="gap-1"
                >
                  {copied ? (
                    <CheckIcon className="size-3 text-emerald-500" />
                  ) : (
                    <CopyIcon className="size-3" />
                  )}
                  {copied ? "Copied" : "Copy"}
                </Button>
              </div>
            </div>

            <div className="rounded-lg border bg-muted/25 px-3 py-2.5 font-mono text-[11px] leading-[1.55] text-muted-foreground">
              <div>{"{"}</div>
              <div className="pl-3">
                <JsonKey name="event" />: <JsonStr value={payload.event} />,{" "}
                <JsonKey name="appVersion" />: <JsonStr value={payload.appVersion} />,
              </div>
              <div className="pl-3">
                <JsonKey name="installId" />: <JsonStr value={payload.installId} />,
              </div>
              <div className="pl-3">
                <JsonKey name="osBuild" />: <JsonVal value={payload.osBuild} />,{" "}
                <JsonKey name="arch" />: <JsonStr value={payload.arch} />,{" "}
                <JsonKey name="isElevated" />: <JsonVal value={payload.isElevated} />,
              </div>
              <div className="pl-3">
                <JsonKey name="monitorCount" />:{" "}
                <JsonVal value={payload.monitorCount} />,{" "}
                <JsonKey name="primaryAspect" />:{" "}
                <JsonStr value={payload.primaryAspect} />,
              </div>
              <div className="pl-3">
                <JsonKey name="settings" />: {"{"}
              </div>
              <div className="pl-6">
                <JsonKey name="dragSnapEnabled" />:{" "}
                <JsonVal value={payload.settings.dragSnapEnabled} />,{" "}
                <JsonKey name="dragSnapModifiers" />:{" "}
                <JsonVal value={payload.settings.dragSnapModifiers} />,{" "}
                <JsonKey name="snapOnMaximize" />:{" "}
                <JsonVal value={payload.settings.snapOnMaximize} />,
              </div>
              <div className="pl-6">
                <JsonKey name="winArrowSnap" />:{" "}
                <JsonVal value={payload.settings.winArrowSnap} />,{" "}
                <JsonKey name="captionSnapFlyout" />:{" "}
                <JsonVal value={payload.settings.captionSnapFlyout} />,
              </div>
              <div className="pl-6">
                <JsonKey name="animateWindowSnap" />:{" "}
                <JsonVal value={payload.settings.animateWindowSnap} />,{" "}
                <JsonKey name="zoneGapPx" />:{" "}
                <JsonVal value={payload.settings.zoneGapPx} />,
              </div>
              <div className="pl-6">
                <JsonKey name="startWithWindows" />:{" "}
                <JsonVal value={payload.settings.startWithWindows} />,{" "}
                <JsonKey name="alwaysRunAsAdmin" />:{" "}
                <JsonVal value={payload.settings.alwaysRunAsAdmin} />,
              </div>
              <div className="pl-6">
                <JsonKey name="ruleCount" />:{" "}
                <JsonVal value={payload.settings.ruleCount} />,{" "}
                <JsonKey name="customPresetCount" />:{" "}
                <JsonVal value={payload.settings.customPresetCount} />
              </div>
              <div className="pl-3">{"}"}</div>
              <div>{"}"}</div>
            </div>

            <p className="text-[11px] text-muted-foreground">
              Zero PII — never includes window titles, app/<code className="font-mono">.exe</code>{" "}
              names, paths, usernames, or IP addresses. Turning off deletes your
              install ID.
            </p>
          </div>
        ) : (
          <div className="flex flex-col gap-2">
            <div className="flex items-start justify-between gap-3 rounded-lg border bg-muted/20 px-3 py-2.5">
              <div className="flex min-w-0 items-start gap-2.5">
                <ShieldCheckIcon className="mt-0.5 size-4 shrink-0 text-primary" />
                <div className="min-w-0 space-y-0.5">
                  <div className="flex flex-wrap items-center gap-1.5">
                    <label
                      htmlFor="welcome-admin"
                      className="cursor-pointer text-xs font-medium text-foreground"
                    >
                      Run as Administrator
                    </label>
                    <span className="rounded-full border border-primary/25 bg-primary/10 px-1.5 py-px text-[10px] font-medium text-primary">
                      Recommended for games
                    </span>
                  </div>
                  <p className="text-[11px] leading-snug text-muted-foreground">
                    Needed to snap or force borderless windows on elevated games.{" "}
                    {isElevated
                      ? "Already elevated."
                      : alwaysRunAsAdmin
                        ? "Prompts UAC once on continue."
                        : "Off for standard apps only."}
                  </p>
                </div>
              </div>
              <Switch
                id="welcome-admin"
                size="sm"
                checked={alwaysRunAsAdmin}
                onCheckedChange={setAlwaysRunAsAdmin}
              />
            </div>

            <div className="flex items-start justify-between gap-3 rounded-lg border bg-muted/20 px-3 py-2.5">
              <div className="flex min-w-0 items-start gap-2.5">
                <PowerIcon className="mt-0.5 size-4 shrink-0 text-muted-foreground" />
                <div className="min-w-0 space-y-0.5">
                  <label
                    htmlFor="welcome-startup"
                    className="cursor-pointer text-xs font-medium text-foreground"
                  >
                    Start Latch with Windows
                  </label>
                  <p className="text-[11px] leading-snug text-muted-foreground">
                    Starts quietly in the tray at sign-in (no login UAC prompt
                    when Admin is enabled).
                  </p>
                </div>
              </div>
              <Switch
                id="welcome-startup"
                size="sm"
                checked={startWithWindows}
                onCheckedChange={setStartWithWindows}
              />
            </div>

            <div className="flex items-start justify-between gap-3 rounded-lg border bg-muted/20 px-3 py-2.5">
              <div className="flex min-w-0 items-start gap-2.5">
                <ActivityIcon className="mt-0.5 size-4 shrink-0 text-muted-foreground" />
                <div className="min-w-0 space-y-0.5">
                  <div className="flex flex-wrap items-center gap-2">
                    <label
                      htmlFor="welcome-telemetry"
                      className="cursor-pointer text-xs font-medium text-foreground"
                    >
                      Share anonymous usage stats
                    </label>
                    <button
                      type="button"
                      onClick={() => setInspectingPayload(true)}
                      className="inline-flex items-center gap-1 rounded border border-border/80 bg-background/60 px-1.5 py-px text-[10px] font-medium text-muted-foreground transition-colors hover:border-primary/40 hover:text-foreground"
                    >
                      <CodeXmlIcon className="size-2.5 text-primary" />
                      Inspect payload
                    </button>
                  </div>
                  <p className="text-[11px] leading-snug text-muted-foreground">
                    Off until you turn this on. Nothing is sent before Get Started.
                  </p>
                </div>
              </div>
              <Switch
                id="welcome-telemetry"
                size="sm"
                checked={telemetryEnabled}
                onCheckedChange={setTelemetryEnabled}
              />
            </div>
          </div>
        )}

        <DialogFooter className="border-t pt-3">
          <Button
            type="button"
            onClick={() =>
              onComplete({
                alwaysRunAsAdmin,
                startWithWindows,
                telemetryEnabled,
              })
            }
          >
            {alwaysRunAsAdmin && !isElevated
              ? "Get Started & Elevate"
              : "Get Started"}
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}
