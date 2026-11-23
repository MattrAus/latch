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

interface UpdateBannerProps {
  updates: UpdatesDto
  onInstallUpdate: () => void
  onRequestRestart: (version: string) => void
  onOpenDetails: () => void
  onDismiss: () => void
}

export function UpdateBanner({
  updates,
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

  return (
    <div
      role="region"
      aria-label="Application update"
      className="relative flex shrink-0 items-center justify-between gap-3 overflow-hidden border-t border-primary/25 bg-linear-to-r from-primary/[0.14] via-primary/[0.07] to-primary/[0.03] px-3.5 py-2 text-xs sm:px-4"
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
                Latch update installed
              </span>
              <span className="rounded-[4px] border border-primary/35 bg-primary/15 px-1.5 py-px font-mono text-[11px] font-semibold text-primary">
                v{version}
              </span>
              <span className="hidden text-muted-foreground sm:inline">
                Restart when you&apos;re ready to switch versions.
              </span>
            </>
          ) : mode === "downloading" ? (
            <>
              <span className="font-medium text-foreground">
                Installing Latch
              </span>
              {version ? (
                <span className="rounded-[4px] border border-primary/35 bg-primary/15 px-1.5 py-px font-mono text-[11px] font-semibold text-primary">
                  v{version}
                </span>
              ) : null}
              <span className="hidden text-muted-foreground sm:inline">
                {progress >= 100
                  ? "Staging package…"
                  : "Downloading in the background — keep working."}
              </span>
            </>
          ) : (
            <>
              <span className="font-medium text-primary">Update available</span>
              <span className="rounded-[4px] border border-primary/35 bg-primary/15 px-1.5 py-px font-mono text-[11px] font-semibold text-primary">
                v{version}
              </span>
              {sizeLabel ? (
                <span className="font-mono text-[11px] text-muted-foreground">
                  {sizeLabel}
                </span>
              ) : null}
              <span className="hidden text-muted-foreground md:inline">
                · Installs in-app and asks before restarting
              </span>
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
              className="hidden text-muted-foreground hover:bg-primary/12 hover:text-foreground sm:inline-flex"
            >
              Details
            </Button>
            <span className="rounded-[4px] border border-primary/30 bg-primary/12 px-2 py-0.5 font-mono text-[11px] font-semibold text-primary tabular-nums">
              {progress}%
            </span>
          </>
        ) : mode === "ready" ? (
          <>
            <Button
              size="xs"
              onClick={() => onRequestRestart(version)}
              className="shadow-2xs"
            >
              <RefreshCwIcon data-icon="inline-start" />
              Restart to apply
            </Button>
            <Button
              variant="ghost"
              size="xs"
              onClick={onOpenDetails}
              className="hidden text-muted-foreground hover:bg-primary/12 hover:text-foreground sm:inline-flex"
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
              className="shadow-2xs"
            >
              <DownloadIcon data-icon="inline-start" />
              Install v{version}
            </Button>
            <Button
              variant="ghost"
              size="xs"
              onClick={onOpenDetails}
              className="hidden text-muted-foreground hover:bg-primary/12 hover:text-foreground sm:inline-flex"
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
