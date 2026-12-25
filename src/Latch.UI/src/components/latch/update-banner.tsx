import {
  ArrowUpCircleIcon,
  CheckCircle2Icon,
  DownloadIcon,
  LoaderCircleIcon,
  RefreshCwIcon,
  XIcon,
} from "lucide-react"
import { Button } from "@/components/ui/button"
import {
  Tooltip,
  TooltipContent,
  TooltipTrigger,
} from "@/components/ui/tooltip"
import type { UpdatesDto } from "@/lib/bridge"
import { cn } from "@/lib/utils"

export function formatUpdateBytes(bytes: number | null | undefined): string | null {
  if (bytes == null || !Number.isFinite(bytes) || bytes <= 0) {
    return null
  }
  if (bytes >= 1024 * 1024) {
    return `${(bytes / (1024 * 1024)).toFixed(1)} MB`
  }
  return `${Math.max(1, Math.round(bytes / 1024))} KB`
}

export function formatDownloadTransfer(
  progressPercent: number,
  totalBytes: number | null | undefined
): string | null {
  const clamped = Math.max(0, Math.min(100, progressPercent))
  if (clamped >= 100) {
    return "Staging…"
  }
  if (totalBytes == null || !Number.isFinite(totalBytes) || totalBytes <= 0) {
    return null
  }
  const transferred = (clamped / 100) * totalBytes
  if (totalBytes >= 1024 * 1024) {
    const mb = 1024 * 1024
    return `${(transferred / mb).toFixed(1)} / ${(totalBytes / mb).toFixed(1)} MB`
  }
  return `${Math.round(transferred / 1024)} / ${Math.max(1, Math.round(totalBytes / 1024))} KB`
}

export type UpdateBannerState = "none" | "available" | "downloading" | "ready"

export function resolveUpdateBannerState(updates: UpdatesDto): UpdateBannerState {
  if (updates.downloadInProgress) {
    return "downloading"
  }
  if (updates.readyToRestartVersion) {
    return "ready"
  }
  if (updates.pendingVersion) {
    return "available"
  }
  return "none"
}

export function pendingUpdateTitle(
  updates: UpdatesDto,
  mode: UpdateBannerState
): string {
  if (mode === "ready") {
    return "Ready to restart"
  }
  if (mode === "downloading") {
    return "Downloading"
  }
  if (mode === "available" && updates.pendingIsDowngrade) {
    return "Return to stable"
  }
  return "Update available"
}

export function pendingInstallButtonLabel(updates: UpdatesDto): string {
  return updates.pendingIsDowngrade ? "Return to stable" : "Install"
}

export function pendingInstallAriaLabel(
  updates: UpdatesDto,
  version: string
): string {
  if (updates.pendingIsDowngrade && version) {
    return `Return to stable Latch v${version}`
  }
  if (version) {
    return `Install Latch v${version}`
  }
  return updates.pendingIsDowngrade ? "Return to stable" : "Install update"
}

interface UpdateBannerProps {
  updates: UpdatesDto
  isMaximized?: boolean
  onInstallUpdate: () => void
  onRequestRestart: (version: string) => void
  onOpenDetails: () => void
  onDismiss: () => void
}

export function UpdateBanner({
  updates,
  isMaximized = false,
  onInstallUpdate,
  onRequestRestart,
  onOpenDetails,
  onDismiss,
}: UpdateBannerProps) {
  const mode = resolveUpdateBannerState(updates)
  if (mode === "none") {
    return null
  }

  const version =
    updates.readyToRestartVersion ?? updates.pendingVersion ?? ""
  const sizeLabel = formatUpdateBytes(updates.pendingSizeBytes)
  const progress = Math.max(0, Math.min(100, updates.downloadProgress ?? 0))
  const transferLabel = formatDownloadTransfer(
    progress,
    updates.pendingSizeBytes
  )

  const versionBadge = version ? (
    <button
      type="button"
      onClick={onOpenDetails}
      title={`View Latch v${version} release notes`}
      aria-label={`View Latch v${version} release notes`}
      className="cursor-pointer rounded-[4px] border border-primary/35 bg-primary/15 px-1.5 py-px font-mono text-[11px] font-semibold text-primary transition-colors hover:border-primary/60 hover:bg-primary/25 focus-visible:outline-none focus-visible:ring-1 focus-visible:ring-ring"
    >
      v{version}
    </button>
  ) : null

  return (
    <div
      role="region"
      aria-label="Application update"
      className={cn(
        "relative flex shrink-0 items-center justify-between gap-3 overflow-hidden border-t border-primary/25 bg-linear-to-r from-primary/[0.14] via-primary/[0.07] to-primary/[0.03] px-3.5 text-xs sm:px-4",
        isMaximized ? "py-2" : "pt-2 pb-2.5"
      )}
    >
      <div className="flex min-w-0 items-center gap-2.5">
        <div
          aria-hidden="true"
          className="flex size-6 shrink-0 items-center justify-center rounded-md border border-primary/35 bg-primary/15 text-primary shadow-2xs"
        >
          {mode === "downloading" ? (
            <LoaderCircleIcon className="size-3.5 animate-spin" />
          ) : mode === "ready" ? (
            <CheckCircle2Icon className="size-3.5" />
          ) : (
            <ArrowUpCircleIcon className="size-3.5" />
          )}
        </div>

        <div className="flex min-w-0 flex-wrap items-center gap-x-2 gap-y-0.5">
          {mode === "ready" ? (
            <>
              <span className="font-medium text-foreground">
                Ready to restart
              </span>
              {versionBadge}
              <span className="hidden text-muted-foreground sm:inline">
                Apply when you&apos;re ready
              </span>
            </>
          ) : mode === "downloading" ? (
            <>
              <span className="font-medium text-foreground">Downloading</span>
              {versionBadge}
              {transferLabel ? (
                <span className="text-muted-foreground">
                  <span aria-hidden="true">· </span>
                  <span className="font-mono text-[11px] tabular-nums">
                    {transferLabel}
                  </span>
                </span>
              ) : null}
            </>
          ) : (
            <>
              <span className="font-medium text-primary">
                {pendingUpdateTitle(updates, mode)}
              </span>
              {versionBadge}
              {sizeLabel ? (
                <span className="text-muted-foreground">
                  <span aria-hidden="true">· </span>
                  <span className="font-mono text-[11px] tabular-nums">
                    {sizeLabel}
                  </span>
                </span>
              ) : null}
            </>
          )}
        </div>
      </div>

      <div className="flex shrink-0 items-center gap-1.5">
        {mode === "downloading" ? (
          <>
            <Button
              variant="ghost"
              size="xs"
              onClick={onOpenDetails}
              className="text-muted-foreground hover:bg-primary/12 hover:text-foreground"
            >
              Details
            </Button>
            <span
              aria-label={`${progress} percent complete`}
              className="rounded-[4px] border border-primary/30 bg-primary/12 px-2 py-0.5 font-mono text-[11px] font-semibold text-primary tabular-nums"
            >
              {progress}%
            </span>
          </>
        ) : mode === "ready" ? (
          <>
            <Button
              size="xs"
              onClick={() => onRequestRestart(version)}
              aria-label={`Restart to apply Latch v${version}`}
              className="shadow-2xs"
            >
              <RefreshCwIcon data-icon="inline-start" />
              Restart
            </Button>
            <Button
              variant="ghost"
              size="xs"
              onClick={onOpenDetails}
              className="text-muted-foreground hover:bg-primary/12 hover:text-foreground"
            >
              Details
            </Button>
            <Tooltip>
              <TooltipTrigger
                render={
                  <Button
                    variant="ghost"
                    size="icon-xs"
                    aria-label="Remind me later"
                    onClick={onDismiss}
                    className="text-muted-foreground hover:bg-primary/15 hover:text-foreground"
                  />
                }
              >
                <XIcon />
              </TooltipTrigger>
              <TooltipContent side="top">
                Hide banner (stays in titlebar)
              </TooltipContent>
            </Tooltip>
          </>
        ) : (
          <>
            <Button
              size="xs"
              onClick={onInstallUpdate}
              disabled={updates.checkInProgress}
              aria-label={pendingInstallAriaLabel(updates, version)}
              className="shadow-2xs"
            >
              <DownloadIcon data-icon="inline-start" />
              {pendingInstallButtonLabel(updates)}
            </Button>
            <Button
              variant="ghost"
              size="xs"
              onClick={onOpenDetails}
              className="text-muted-foreground hover:bg-primary/12 hover:text-foreground"
            >
              Details
            </Button>
            <Tooltip>
              <TooltipTrigger
                render={
                  <Button
                    variant="ghost"
                    size="icon-xs"
                    aria-label="Dismiss update banner"
                    onClick={onDismiss}
                    className="text-muted-foreground hover:bg-primary/15 hover:text-foreground"
                  />
                }
              >
                <XIcon />
              </TooltipTrigger>
              <TooltipContent side="top">
                Hide banner (stays in titlebar)
              </TooltipContent>
            </Tooltip>
          </>
        )}
      </div>

      {mode === "downloading" ? (
        <div
          aria-hidden="true"
          className="absolute inset-x-0 top-0 h-[2px] bg-primary/20"
        >
          <div
            className="h-full bg-primary transition-[width] duration-200 ease-out"
            style={{ width: `${Math.max(4, progress)}%` }}
          />
        </div>
      ) : null}
    </div>
  )
}

interface TitlebarUpdatePillProps {
  updates: UpdatesDto
  onClick: () => void
  className?: string
}

export function TitlebarUpdatePill({
  updates,
  onClick,
  className,
}: TitlebarUpdatePillProps) {
  const mode = resolveUpdateBannerState(updates)
  if (mode === "none") {
    return null
  }

  const version = updates.readyToRestartVersion ?? updates.pendingVersion ?? ""
  const progress = Math.max(0, Math.min(100, updates.downloadProgress ?? 0))

  return (
    <Tooltip>
      <TooltipTrigger
        render={
          <button
            type="button"
            onClick={onClick}
            className={cn(
              "inline-flex h-6 items-center gap-1.5 rounded-full border border-primary/35 bg-primary/12 px-2 text-[11px] font-medium text-primary transition-colors hover:border-primary/55 hover:bg-primary/20 focus-visible:outline-none focus-visible:ring-1 focus-visible:ring-ring",
              className
            )}
          />
        }
      >
        {mode === "downloading" ? (
          <>
            <LoaderCircleIcon className="size-3 animate-spin" />
            <span className="font-mono tabular-nums">{progress}%</span>
          </>
        ) : mode === "ready" ? (
          <>
            <RefreshCwIcon className="size-3" />
            <span className="hidden min-[920px]:inline">Restart</span>
            <span className="font-mono">v{version}</span>
          </>
        ) : (
          <>
            <ArrowUpCircleIcon className="size-3" />
            <span className="hidden min-[920px]:inline">Update</span>
            <span className="font-mono">v{version}</span>
          </>
        )}
      </TooltipTrigger>
      <TooltipContent side="bottom">
        {mode === "ready"
          ? `Latch v${version} is installed — click to restart`
          : mode === "downloading"
            ? `Installing Latch v${version} (${progress}%)`
            : `Update available: Latch v${version}`}
      </TooltipContent>
    </Tooltip>
  )
}
