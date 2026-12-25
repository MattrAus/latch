import {
  ArrowUpCircleIcon,
  BugIcon,
  CheckCircle2Icon,
  DownloadIcon,
  HeartIcon,
  LifeBuoyIcon,
  LightbulbIcon,
  LoaderCircleIcon,
  MoreHorizontalIcon,
  RefreshCwIcon,
} from "lucide-react"
import {
  formatDownloadTransfer,
  formatUpdateBytes,
  pendingInstallButtonLabel,
  pendingUpdateTitle,
  resolveUpdateBannerState,
} from "@/components/latch/update-banner"
import { Button } from "@/components/ui/button"
import {
  Dialog,
  DialogBody,
  DialogContent,
  DialogDescription,
  DialogHeader,
  DialogTitle,
} from "@/components/ui/dialog"
import { Label } from "@/components/ui/label"
import {
  Popover,
  PopoverContent,
  PopoverTrigger,
} from "@/components/ui/popover"
import { Separator } from "@/components/ui/separator"
import { Switch } from "@/components/ui/switch"
import type {
  PublisherDto,
  SupportLinkTarget,
  UpdatesDto,
} from "@/lib/bridge"

interface AboutDialogProps {
  open: boolean
  onOpenChange: (open: boolean) => void
  appVersion: string
  isElevated: boolean
  updates: UpdatesDto
  publisher: PublisherDto
  onOpenSupportLink: (target: SupportLinkTarget, url?: string) => void
  onOpenReleaseNotes: () => void
  onCheckForUpdates: () => void
  onApplyPendingUpdate: () => void
  onRequestRestart: (version: string) => void
  onSaveUpdateSettings: (
    checkOnStartup: boolean,
    receiveBetaUpdates: boolean
  ) => void
}

export function AboutDialog({
  open,
  onOpenChange,
  appVersion,
  isElevated,
  updates,
  publisher,
  onOpenSupportLink,
  onOpenReleaseNotes,
  onCheckForUpdates,
  onApplyPendingUpdate,
  onRequestRestart,
  onSaveUpdateSettings,
}: AboutDialogProps) {
  const versionCore = appVersion.split("+")[0] ?? appVersion
  const isPreRelease = /(?:^|[-.])(alpha|beta|rc)(?:[.-]|$)/i.test(versionCore)

  const updateMode = resolveUpdateBannerState(updates)
  const targetVersion =
    updates.readyToRestartVersion ?? updates.pendingVersion ?? ""
  const sizeLabel = formatUpdateBytes(updates.pendingSizeBytes)
  const downloadProgress = Math.max(
    0,
    Math.min(100, updates.downloadProgress ?? 0)
  )
  const transferLabel = formatDownloadTransfer(
    downloadProgress,
    updates.pendingSizeBytes
  )
  const lastCheckLower = updates.lastCheckMessage.toLowerCase()
  const isLatestMessage = lastCheckLower.startsWith("you're on the latest")
  const isPrivateFeedMessage = lastCheckLower.startsWith("updates aren't public yet")

  return (
    <Dialog open={open} onOpenChange={onOpenChange}>
      <DialogContent className="sm:max-w-md" showCloseButton>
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
              <div className="flex items-center gap-2">
                <DialogTitle className="text-base">Latch</DialogTitle>
                <span
                  className="font-mono text-xs text-muted-foreground"
                  title={appVersion}
                >
                  v{versionCore}
                </span>
                {isPreRelease ? (
                  <span className="rounded-[4px] border border-primary/30 bg-primary/12 px-1.5 py-px text-[10px] font-medium text-primary">
                    Pre-release
                  </span>
                ) : null}
                <span className="rounded-[4px] border bg-muted/50 px-1.5 py-px text-[10px] text-muted-foreground">
                  {isElevated ? "Administrator" : "Standard"}
                </span>
              </div>
              <DialogDescription className="text-xs">
                Screen zones and borderless framing for Windows.
              </DialogDescription>
            </div>
          </div>
        </DialogHeader>

        <DialogBody className="space-y-3.5 text-xs">
          <section className="space-y-2.5 rounded-md border bg-muted/20 p-3">
            <div className="flex items-center justify-between gap-2">
              <div className="flex items-center gap-1.5 font-medium text-foreground">
                <DownloadIcon className="size-3.5 text-primary" />
                Updates
                {updates.receiveBetaUpdates || isPreRelease ? (
                  <span className="rounded-[4px] border border-primary/30 bg-primary/12 px-1.5 py-px text-[10px] font-medium text-primary">
                    {updates.receiveBetaUpdates ? "Beta" : "Beta build"}
                  </span>
                ) : null}
              </div>
              <div className="flex items-center gap-1.5">
                <Button
                  variant="outline"
                  size="xs"
                  onClick={onCheckForUpdates}
                  disabled={
                    updates.checkInProgress || updates.downloadInProgress
                  }
                >
                  {updates.checkInProgress ? (
                    <LoaderCircleIcon
                      data-icon="inline-start"
                      className="animate-spin"
                    />
                  ) : (
                    <RefreshCwIcon data-icon="inline-start" />
                  )}
                  Check
                </Button>
                <Popover>
                  <PopoverTrigger
                    render={
                      <Button
                        type="button"
                        variant="outline"
                        size="icon-xs"
                        aria-label="Advanced update options"
                        title="Advanced update options"
                      />
                    }
                  >
                    <MoreHorizontalIcon />
                  </PopoverTrigger>
                  <PopoverContent
                    align="end"
                    side="bottom"
                    sideOffset={6}
                    className="w-64 gap-2 p-3 text-xs"
                  >
                    <div className="text-[10px] font-semibold tracking-wider text-muted-foreground uppercase">
                      Advanced
                    </div>
                    <div className="flex items-start justify-between gap-3">
                      <div className="min-w-0 space-y-0.5">
                        <Label htmlFor="update-beta" className="text-[11px]">
                          Receive beta updates
                        </Label>
                        <p className="text-[10px] leading-snug text-muted-foreground">
                          Pre-release builds from the beta branch.
                        </p>
                      </div>
                      <Switch
                        id="update-beta"
                        size="sm"
                        checked={updates.receiveBetaUpdates}
                        disabled={updates.downloadInProgress}
                        onCheckedChange={(checked) =>
                          onSaveUpdateSettings(updates.checkOnStartup, checked)
                        }
                      />
                    </div>
                  </PopoverContent>
                </Popover>
              </div>
            </div>

            {updateMode !== "none" ? (
              <div className="space-y-2 rounded-md border border-primary/35 bg-linear-to-br from-primary/[0.14] via-primary/[0.07] to-transparent p-2.5">
                <div className="flex items-start justify-between gap-2.5">
                  <div className="flex min-w-0 items-start gap-2">
                    <div className="mt-0.5 flex size-6 shrink-0 items-center justify-center rounded-md border border-primary/35 bg-primary/15 text-primary">
                      {updateMode === "downloading" ? (
                        <LoaderCircleIcon className="size-3.5 animate-spin" />
                      ) : updateMode === "ready" ? (
                        <CheckCircle2Icon className="size-3.5" />
                      ) : (
                        <ArrowUpCircleIcon className="size-3.5" />
                      )}
                    </div>
                    <div className="min-w-0 space-y-0.5">
                      <div className="flex flex-wrap items-center gap-1.5">
                        <span className="font-semibold text-foreground">
                          {pendingUpdateTitle(updates, updateMode)}
                        </span>
                        {targetVersion ? (
                          <button
                            type="button"
                            onClick={onOpenReleaseNotes}
                            title={`View Latch v${targetVersion} release notes`}
                            className="cursor-pointer rounded-[4px] border border-primary/35 bg-primary/15 px-1.5 py-px font-mono text-[11px] font-semibold text-primary transition-colors hover:border-primary/60 hover:bg-primary/25"
                          >
                            v{targetVersion}
                          </button>
                        ) : null}
                        {updateMode === "downloading" && transferLabel ? (
                          <span className="font-mono text-[11px] text-muted-foreground tabular-nums">
                            {transferLabel}
                          </span>
                        ) : updateMode === "available" && sizeLabel ? (
                          <span className="font-mono text-[11px] text-muted-foreground tabular-nums">
                            {sizeLabel}
                          </span>
                        ) : null}
                      </div>
                      <p className="text-[11px] leading-snug text-muted-foreground">
                        {updateMode === "ready"
                          ? "Staged locally — restart whenever you're ready."
                          : updateMode === "downloading"
                            ? downloadProgress >= 100
                              ? "Staging update package…"
                              : "Downloading in the background…"
                            : "Installs in-app and asks before restarting."}{" "}
                        <button
                          type="button"
                          onClick={onOpenReleaseNotes}
                          className="font-medium text-primary underline-offset-2 hover:underline"
                        >
                          Release notes
                        </button>
                      </p>
                    </div>
                  </div>

                  {updateMode === "downloading" ? (
                    <span className="shrink-0 rounded-[4px] border border-primary/30 bg-primary/12 px-1.5 py-0.5 font-mono text-[11px] font-semibold text-primary tabular-nums">
                      {downloadProgress}%
                    </span>
                  ) : updateMode === "ready" ? (
                    <Button
                      size="xs"
                      onClick={() => onRequestRestart(targetVersion)}
                      className="shrink-0 shadow-2xs"
                    >
                      <RefreshCwIcon data-icon="inline-start" />
                      Restart
                    </Button>
                  ) : (
                    <Button
                      size="xs"
                      onClick={onApplyPendingUpdate}
                      disabled={updates.checkInProgress}
                      className="shrink-0 shadow-2xs"
                    >
                      <DownloadIcon data-icon="inline-start" />
                      {pendingInstallButtonLabel(updates)}
                    </Button>
                  )}
                </div>

                {updateMode === "downloading" ? (
                  <div className="h-1.5 w-full overflow-hidden rounded-full bg-primary/20">
                    <div
                      className="h-full rounded-full bg-primary transition-[width] duration-200 ease-out"
                      style={{ width: `${Math.max(5, downloadProgress)}%` }}
                    />
                  </div>
                ) : null}
              </div>
            ) : updates.lastCheckMessage ? (
              <div className="flex items-start gap-1.5 text-muted-foreground">
                {isLatestMessage ? (
                  <CheckCircle2Icon className="mt-0.5 size-3.5 shrink-0 text-primary" />
                ) : null}
                <span>
                  {isPrivateFeedMessage
                    ? "In-app updates start after the first public release. Until then, install newer builds from a local Setup package."
                    : updates.lastCheckMessage}
                </span>
              </div>
            ) : (
              <p className="text-muted-foreground">
                Checks GitHub Releases for updates. While the repo stays private,
                this stays quiet until the first public release.
              </p>
            )}

            <div className="flex items-center justify-between gap-2 pt-0.5">
              <Label htmlFor="update-startup" className="text-[11px]">
                Check for updates on startup
              </Label>
              <Switch
                id="update-startup"
                size="sm"
                checked={updates.checkOnStartup}
                onCheckedChange={(checked) =>
                  onSaveUpdateSettings(checked, updates.receiveBetaUpdates)
                }
              />
            </div>
          </section>

          <Separator />

          <section className="space-y-2.5">
            <div className="grid grid-cols-3 gap-2">
              <Button
                variant="outline"
                size="xs"
                className="h-7 w-full"
                onClick={() => onOpenSupportLink("supportGuide")}
              >
                <LifeBuoyIcon data-icon="inline-start" />
                Support guide
              </Button>
              <Button
                variant="outline"
                size="xs"
                className="h-7 w-full"
                onClick={() => onOpenSupportLink("bugReport")}
              >
                <BugIcon data-icon="inline-start" />
                Report a bug
              </Button>
              <Button
                variant="outline"
                size="xs"
                className="h-7 w-full"
                onClick={() => onOpenSupportLink("featureRequest")}
              >
                <LightbulbIcon data-icon="inline-start" />
                Feature request
              </Button>
            </div>

            <div className="flex items-center justify-between gap-3 rounded-md border border-primary/25 bg-primary/[0.06] px-3 py-2">
              <div className="min-w-0 space-y-0.5">
                <div className="flex items-center gap-1.5 font-medium text-foreground">
                  <HeartIcon className="size-3.5 text-primary" />
                  Support Latch
                </div>
                <p className="text-[11px] leading-snug text-muted-foreground">
                  Free &amp; open-source MIT software. Support ongoing builds on
                  GitHub Sponsors.
                </p>
              </div>
              <Button
                size="xs"
                onClick={() => onOpenSupportLink("sponsor")}
                className="shrink-0 shadow-2xs"
              >
                <HeartIcon data-icon="inline-start" />
                Sponsor
              </Button>
            </div>
          </section>
        </DialogBody>

        <footer className="-mx-6 -mb-6 shrink-0 border-t bg-muted/25 px-6 py-2.5 text-center text-[11px] text-muted-foreground">
          {publisher.copyright} ·{" "}
          <button
            type="button"
            onClick={() => onOpenSupportLink("license")}
            className="underline-offset-2 hover:text-foreground hover:underline"
          >
            MIT License
          </button>{" "}
          ·{" "}
          <button
            type="button"
            onClick={() => onOpenSupportLink("privacy")}
            className="underline-offset-2 hover:text-foreground hover:underline"
          >
            Privacy
          </button>
        </footer>
      </DialogContent>
    </Dialog>
  )
}
