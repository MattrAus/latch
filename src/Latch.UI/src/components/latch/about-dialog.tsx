import { useState } from "react"
import {
  ArrowUpCircleIcon,
  BugIcon,
  CheckCircle2Icon,
  DownloadIcon,
  FolderOpenIcon,
  HeartIcon,
  LifeBuoyIcon,
  LightbulbIcon,
  LoaderCircleIcon,
  RefreshCwIcon,
  ShieldCheckIcon,
} from "lucide-react"
import {
  formatUpdateBytes,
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
import {
  InputGroup,
  InputGroupAddon,
  InputGroupButton,
  InputGroupInput,
} from "@/components/ui/input-group"
import { Label } from "@/components/ui/label"
import { Separator } from "@/components/ui/separator"
import { Switch } from "@/components/ui/switch"
import type {
  GeneralDto,
  PublisherDto,
  SupportLinkTarget,
  UpdatesDto,
} from "@/lib/bridge"

interface AboutDialogProps {
  open: boolean
  onOpenChange: (open: boolean) => void
  appVersion: string
  configPath: string
  isElevated: boolean
  general: GeneralDto
  updates: UpdatesDto
  publisher: PublisherDto
  onOpenConfigFolder: () => void
  onOpenSupportLink: (target: SupportLinkTarget) => void
  onCheckForUpdates: () => void
  onApplyPendingUpdate: () => void
  onRequestRestart: (version: string) => void
  onSaveUpdateSettings: (githubRepoUrl: string, checkOnStartup: boolean) => void
}

export function AboutDialog({
  open,
  onOpenChange,
  appVersion,
  configPath,
  isElevated,
  general,
  updates,
  publisher,
  onOpenConfigFolder,
  onOpenSupportLink,
  onCheckForUpdates,
  onApplyPendingUpdate,
  onRequestRestart,
  onSaveUpdateSettings,
}: AboutDialogProps) {
  const [repoDraft, setRepoDraft] = useState(updates.repoUrl)
  const [checkOnStartupDraft, setCheckOnStartupDraft] = useState(
    updates.checkOnStartup
  )

  const handleOpenChange = (nextOpen: boolean) => {
    if (nextOpen) {
      setRepoDraft(updates.repoUrl)
      setCheckOnStartupDraft(updates.checkOnStartup)
    }
    onOpenChange(nextOpen)
  }

  const configFolderHint = configPath.includes("\\")
    ? configPath.replace(/\\[^\\]+$/, "")
    : configPath

  const repoPlaceholder = updates.defaultRepoUrl

  const versionCore = appVersion.split("+")[0] ?? appVersion
  const isPreRelease =
    /^0\./.test(versionCore) ||
    /(?:^|[-.])(alpha|beta|rc)(?:[.-]|$)/i.test(versionCore)

  const updateMode = resolveUpdateBannerState(updates)
  const targetVersion =
    updates.readyToRestartVersion ?? updates.pendingVersion ?? ""
  const sizeLabel = formatUpdateBytes(updates.pendingSizeBytes)
  const downloadProgress = Math.max(
    0,
    Math.min(100, updates.downloadProgress ?? 0)
  )
  const isLatestMessage = updates.lastCheckMessage
    .toLowerCase()
    .startsWith("you're on the latest")

  return (
    <Dialog open={open} onOpenChange={handleOpenChange}>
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
                <span className="font-mono text-xs text-muted-foreground">
                  v{appVersion}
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
          <section className="space-y-1.5 rounded-md border bg-muted/20 p-3">
            <div className="flex items-center gap-1.5 font-medium text-foreground">
              <ShieldCheckIcon className="size-3.5 text-primary" />
              Anti-cheat friendly
            </div>
            <p className="leading-relaxed text-muted-foreground">
              Uses standard out-of-process Win32 window placement APIs with zero
              DLL injection. See{" "}
              <a
                className="text-primary underline-offset-2 hover:underline"
                href="https://github.com/MattrAus/latch/blob/main/docs/PRIVACY.md"
                target="_blank"
                rel="noreferrer"
              >
                Privacy
              </a>
              .
            </p>
          </section>

          <section className="space-y-2.5 rounded-md border bg-muted/20 p-3">
            <div className="flex items-center justify-between gap-2">
              <div className="flex items-center gap-1.5 font-medium text-foreground">
                <DownloadIcon className="size-3.5 text-primary" />
                Updates
              </div>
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
                          {updateMode === "ready"
                            ? "Update installed"
                            : updateMode === "downloading"
                              ? "Installing update"
                              : "Update available"}
                        </span>
                        {targetVersion ? (
                          <span className="rounded-[4px] border border-primary/35 bg-primary/15 px-1.5 py-px font-mono text-[11px] font-semibold text-primary">
                            v{targetVersion}
                          </span>
                        ) : null}
                        {updateMode === "available" && sizeLabel ? (
                          <span className="font-mono text-[11px] text-muted-foreground">
                            {sizeLabel}
                          </span>
                        ) : null}
                      </div>
                      <p className="text-[11px] leading-snug text-muted-foreground">
                        {updateMode === "ready"
                          ? "Staged locally — restart Latch whenever you're ready."
                          : updateMode === "downloading"
                            ? downloadProgress >= 100
                              ? "Staging update package…"
                              : "Downloading in the background…"
                            : "Installs in-app and asks before restarting."}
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
                      Install v{targetVersion}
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

                {updates.releaseNotes ? (
                  <div className="max-h-24 overflow-y-auto rounded border border-border/70 bg-background/55 px-2.5 py-1.5 text-[11px] leading-relaxed whitespace-pre-line text-muted-foreground">
                    {updates.releaseNotes}
                  </div>
                ) : null}
              </div>
            ) : updates.lastCheckMessage ? (
              <div className="flex items-center gap-1.5 text-muted-foreground">
                {isLatestMessage ? (
                  <CheckCircle2Icon className="size-3.5 shrink-0 text-primary" />
                ) : null}
                <span>{updates.lastCheckMessage}</span>
              </div>
            ) : (
              <p className="text-muted-foreground">
                Installed via Setup checks public GitHub Releases for new
                Velopack packages.
              </p>
            )}

            <div className="space-y-1.5">
              <Label htmlFor="update-repo" className="text-[11px]">
                GitHub repo
              </Label>
              <InputGroup className="h-7">
                <InputGroupInput
                  id="update-repo"
                  placeholder={repoPlaceholder}
                  value={repoDraft}
                  onChange={(e) => setRepoDraft(e.target.value)}
                />
                <InputGroupAddon align="inline-end">
                  <InputGroupButton
                    variant="secondary"
                    onClick={() =>
                      onSaveUpdateSettings(
                        repoDraft.trim(),
                        checkOnStartupDraft
                      )
                    }
                  >
                    Save
                  </InputGroupButton>
                </InputGroupAddon>
              </InputGroup>
            </div>
            <div className="flex items-center justify-between gap-2">
              <Label htmlFor="update-startup" className="text-[11px]">
                Check on startup
              </Label>
              <Switch
                id="update-startup"
                checked={checkOnStartupDraft}
                onCheckedChange={(checked) => {
                  setCheckOnStartupDraft(checked)
                  onSaveUpdateSettings(repoDraft.trim(), checked)
                }}
              />
            </div>
          </section>

          <section className="space-y-1">
            <div className="flex items-center justify-between gap-2">
              <div className="flex min-w-0 items-center gap-1.5 font-medium text-foreground">
                <FolderOpenIcon className="size-3.5 text-muted-foreground" />
                Configuration
              </div>
              <Button variant="outline" size="xs" onClick={onOpenConfigFolder}>
                Open folder
              </Button>
            </div>
            <p
              className="truncate font-mono text-[11px] text-muted-foreground"
              title={configPath}
            >
              {configFolderHint || configPath}
            </p>
          </section>

          <Separator />

          <section className="space-y-2.5">
            <div className="flex flex-wrap items-center gap-1.5">
              <Button
                variant="outline"
                size="xs"
                onClick={() => onOpenSupportLink("supportGuide")}
              >
                <LifeBuoyIcon data-icon="inline-start" />
                Support guide
              </Button>
              <Button
                variant="outline"
                size="xs"
                onClick={() => onOpenSupportLink("bugReport")}
              >
                <BugIcon data-icon="inline-start" />
                Report a bug
              </Button>
              <Button
                variant="outline"
                size="xs"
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
                  {general.donateLabel || "Sponsor Latch"}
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
          <a
            className="underline-offset-2 hover:text-foreground hover:underline"
            href="https://github.com/MattrAus/latch/blob/main/LICENSE"
            target="_blank"
            rel="noreferrer"
          >
            MIT License
          </a>
        </footer>
      </DialogContent>
    </Dialog>
  )
}
