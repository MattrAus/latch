import {
  ArrowUpRightIcon,
  CheckCircle2Icon,
  DownloadIcon,
  FileTextIcon,
  LoaderCircleIcon,
  RefreshCwIcon,
} from "lucide-react"
import { ReleaseNotes } from "@/components/latch/release-notes"
import {
  formatDownloadTransfer,
  formatUpdateBytes,
  pendingInstallButtonLabel,
  resolveUpdateBannerState,
} from "@/components/latch/update-banner"
import { Button } from "@/components/ui/button"
import {
  Dialog,
  DialogBody,
  DialogClose,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle,
} from "@/components/ui/dialog"
import type { SupportLinkTarget, UpdatesDto } from "@/lib/bridge"

interface ReleaseNotesDialogProps {
  open: boolean
  onOpenChange: (open: boolean) => void
  updates: UpdatesDto
  onOpenSupportLink: (target: SupportLinkTarget, url?: string) => void
  onApplyPendingUpdate: () => void
  onRequestRestart: (version: string) => void
}

export function ReleaseNotesDialog({
  open,
  onOpenChange,
  updates,
  onOpenSupportLink,
  onApplyPendingUpdate,
  onRequestRestart,
}: ReleaseNotesDialogProps) {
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

  return (
    <Dialog open={open} onOpenChange={onOpenChange}>
      <DialogContent className="gap-4 sm:max-w-lg" showCloseButton>
        <DialogHeader>
          <div className="flex items-center gap-3 pr-6">
            <div className="flex size-9 shrink-0 items-center justify-center rounded-lg border border-primary/35 bg-primary/15 text-primary">
              {updateMode === "ready" ? (
                <CheckCircle2Icon className="size-4" />
              ) : (
                <FileTextIcon className="size-4" />
              )}
            </div>
            <div className="min-w-0 space-y-0.5">
              <div className="flex flex-wrap items-center gap-2">
                <DialogTitle className="text-base">Release Notes</DialogTitle>
                {targetVersion ? (
                  <span className="rounded-[4px] border border-primary/35 bg-primary/15 px-1.5 py-px font-mono text-xs font-semibold text-primary">
                    v{targetVersion}
                  </span>
                ) : null}
                {sizeLabel && updateMode === "available" ? (
                  <span className="font-mono text-xs text-muted-foreground">
                    {sizeLabel}
                  </span>
                ) : null}
              </div>
              <DialogDescription className="text-xs">
                {targetVersion
                  ? `What's new in Latch v${targetVersion} from GitHub Releases.`
                  : "Official release notes from GitHub Releases."}
              </DialogDescription>
            </div>
          </div>
        </DialogHeader>

        <DialogBody className="max-h-[52vh] rounded-lg border bg-muted/20 p-3.5">
          {updates.releaseNotes ? (
            <ReleaseNotes
              markdown={updates.releaseNotes}
              onOpenRepoUrl={(url) => onOpenSupportLink("repoUrl", url)}
            />
          ) : (
            <p className="text-xs text-muted-foreground">
              No release notes were published for this build.
            </p>
          )}
        </DialogBody>

        {updateMode === "downloading" ? (
          <div className="space-y-1">
            <div className="flex items-center justify-between text-[11px] text-muted-foreground">
              <span>
                {downloadProgress >= 100
                  ? `Staging Latch v${targetVersion}…`
                  : `Downloading Latch v${targetVersion}…`}
              </span>
              <span className="font-mono font-medium text-primary tabular-nums">
                {transferLabel && downloadProgress < 100
                  ? `${transferLabel} · ${downloadProgress}%`
                  : `${downloadProgress}%`}
              </span>
            </div>
            <div className="h-1.5 w-full overflow-hidden rounded-full bg-primary/20">
              <div
                className="h-full rounded-full bg-primary transition-[width] duration-200 ease-out"
                style={{ width: `${Math.max(5, downloadProgress)}%` }}
              />
            </div>
          </div>
        ) : null}

        <DialogFooter className="items-center border-t pt-3 sm:justify-between">
          <Button
            variant="ghost"
            size="sm"
            onClick={() => onOpenSupportLink("releasePage")}
            className="text-muted-foreground hover:text-foreground"
          >
            View on GitHub
            <ArrowUpRightIcon data-icon="inline-end" className="size-3.5" />
          </Button>

          <div className="flex items-center gap-2">
            <DialogClose render={<Button variant="outline" size="sm" />}>
              Close
            </DialogClose>

            {updateMode === "downloading" ? (
              <Button size="sm" disabled>
                <LoaderCircleIcon
                  data-icon="inline-start"
                  className="animate-spin"
                />
                Installing…
              </Button>
            ) : updateMode === "ready" ? (
              <Button
                size="sm"
                onClick={() => {
                  onOpenChange(false)
                  onRequestRestart(targetVersion)
                }}
              >
                <RefreshCwIcon data-icon="inline-start" />
                Restart
              </Button>
            ) : updateMode === "available" ? (
              <Button
                size="sm"
                onClick={onApplyPendingUpdate}
                disabled={updates.checkInProgress}
                aria-label={
                  updates.pendingIsDowngrade && targetVersion
                    ? `Return to stable Latch v${targetVersion}`
                    : targetVersion
                      ? `Install Latch v${targetVersion}`
                      : "Install update"
                }
              >
                <DownloadIcon data-icon="inline-start" />
                {pendingInstallButtonLabel(updates)}
              </Button>
            ) : null}
          </div>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}
