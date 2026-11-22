import { useState } from "react"
import {
  DownloadIcon,
  ExternalLinkIcon,
  FolderOpenIcon,
  HeartHandshakeIcon,
  LoaderCircleIcon,
  PencilIcon,
  RefreshCwIcon,
  ShieldCheckIcon,
} from "lucide-react"
import { Button } from "@/components/ui/button"
import {
  Dialog,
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
import type { GeneralDto, UpdatesDto } from "@/lib/bridge"

interface AboutDialogProps {
  open: boolean
  onOpenChange: (open: boolean) => void
  appVersion: string
  configPath: string
  isElevated: boolean
  general: GeneralDto
  updates: UpdatesDto
  onOpenConfigFolder: () => void
  onOpenDonate: () => void
  onSaveDonateUrl: (url: string) => void
  onCheckForUpdates: () => void
  onApplyPendingUpdate: () => void
  onSaveGitHubToken: (token: string) => void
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
  onOpenConfigFolder,
  onOpenDonate,
  onSaveDonateUrl,
  onCheckForUpdates,
  onApplyPendingUpdate,
  onSaveGitHubToken,
  onSaveUpdateSettings,
}: AboutDialogProps) {
  const [editingDonate, setEditingDonate] = useState(false)
  const [urlDraft, setUrlDraft] = useState(general.donateUrl)
  const [repoDraft, setRepoDraft] = useState(updates.repoUrl)
  const [checkOnStartupDraft, setCheckOnStartupDraft] = useState(
    updates.checkOnStartup
  )
  const [tokenDraft, setTokenDraft] = useState("")
  const [showTokenField, setShowTokenField] = useState(false)

  const handleOpenChange = (nextOpen: boolean) => {
    if (!nextOpen) {
      setEditingDonate(false)
      setShowTokenField(false)
      setTokenDraft("")
    } else {
      setRepoDraft(updates.repoUrl)
      setCheckOnStartupDraft(updates.checkOnStartup)
    }
    onOpenChange(nextOpen)
  }

  const hasSavedDonateUrl =
    general.donateUrl.startsWith("https://") ||
    general.donateUrl.startsWith("http://")

  const configFolderHint = configPath.includes("\\")
    ? configPath.replace(/\\[^\\]+$/, "")
    : configPath

  const repoPlaceholder = updates.defaultRepoUrl

  const versionCore = appVersion.split("+")[0] ?? appVersion
  const isPreRelease =
    /^0\./.test(versionCore) ||
    /(?:^|[-.])(alpha|beta|rc)(?:[.-]|$)/i.test(versionCore)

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
                  <span className="rounded-[4px] border border-amber-500/30 bg-amber-500/10 px-1.5 py-px text-[10px] text-amber-700 dark:text-amber-400">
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

        <div className="space-y-3.5 text-xs">
          <section className="space-y-1.5 rounded-md border bg-muted/20 p-3">
            <div className="flex items-center gap-1.5 font-medium text-foreground">
              <ShieldCheckIcon className="size-3.5 text-primary" />
              Anti-cheat friendly
            </div>
            <p className="leading-relaxed text-muted-foreground">
              Uses standard out-of-process Win32 window placement APIs with zero
              DLL injection.
            </p>
          </section>

          <section className="space-y-2 rounded-md border bg-muted/20 p-3">
            <div className="flex items-center justify-between gap-2">
              <div className="flex items-center gap-1.5 font-medium text-foreground">
                <DownloadIcon className="size-3.5 text-muted-foreground" />
                Updates
              </div>
              <div className="flex items-center gap-1">
                {updates.pendingVersion ? (
                  <Button
                    size="xs"
                    onClick={onApplyPendingUpdate}
                    disabled={updates.checkInProgress}
                  >
                    Install v{updates.pendingVersion}
                  </Button>
                ) : null}
                <Button
                  variant="outline"
                  size="xs"
                  onClick={onCheckForUpdates}
                  disabled={updates.checkInProgress}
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
            </div>
            {updates.lastCheckMessage ? (
              <p className="text-muted-foreground">{updates.lastCheckMessage}</p>
            ) : (
              <p className="text-muted-foreground">
                Installed via Setup checks GitHub Releases for new Velopack
                packages. Private repos need a read-only PAT below.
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
            <div className="space-y-1.5">
              <div className="flex items-center justify-between gap-2">
                <Label className="text-[11px]">
                  GitHub PAT{" "}
                  {updates.hasGitHubToken ? (
                    <span className="text-primary">(saved)</span>
                  ) : null}
                </Label>
                <Button
                  variant="ghost"
                  size="xs"
                  onClick={() => setShowTokenField((v) => !v)}
                >
                  {showTokenField ? "Hide" : "Set token"}
                </Button>
              </div>
              {showTokenField ? (
                <InputGroup className="h-7">
                  <InputGroupInput
                    type="password"
                    autoComplete="off"
                    placeholder="ghp_… or fine-grained token (Contents: Read)"
                    value={tokenDraft}
                    onChange={(e) => setTokenDraft(e.target.value)}
                    onKeyDown={(e) => {
                      if (e.key === "Enter") {
                        onSaveGitHubToken(tokenDraft.trim())
                        setTokenDraft("")
                        setShowTokenField(false)
                      }
                    }}
                  />
                  <InputGroupAddon align="inline-end">
                    <InputGroupButton
                      variant="secondary"
                      onClick={() => {
                        onSaveGitHubToken(tokenDraft.trim())
                        setTokenDraft("")
                        setShowTokenField(false)
                      }}
                    >
                      Save
                    </InputGroupButton>
                  </InputGroupAddon>
                </InputGroup>
              ) : (
                <p className="text-[11px] text-muted-foreground">
                  Stored encrypted in %AppData%\\Latch (never in config.json).
                </p>
              )}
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

          <section className="space-y-1.5">
            <div className="flex items-center justify-between gap-2">
              <div className="flex items-center gap-1.5 font-medium text-foreground">
                <HeartHandshakeIcon className="size-3.5 text-muted-foreground" />
                Support Latch
              </div>
              <div className="flex items-center gap-1">
                {hasSavedDonateUrl && !editingDonate ? (
                  <Button size="xs" onClick={onOpenDonate}>
                    <ExternalLinkIcon data-icon="inline-start" />
                    {general.donateLabel || "Donate"}
                  </Button>
                ) : null}
                <Button
                  variant="ghost"
                  size="icon-xs"
                  onClick={() => {
                    setUrlDraft(general.donateUrl)
                    setEditingDonate((v) => !v)
                  }}
                >
                  <PencilIcon />
                  <span className="sr-only">Edit support URL</span>
                </Button>
              </div>
            </div>
            {editingDonate ? (
              <InputGroup className="h-7">
                <InputGroupInput
                  placeholder="https://github.com/sponsors/..."
                  value={urlDraft}
                  onChange={(e) => setUrlDraft(e.target.value)}
                  onKeyDown={(e) => {
                    if (e.key === "Enter") {
                      onSaveDonateUrl(urlDraft.trim())
                      setEditingDonate(false)
                    }
                  }}
                />
                <InputGroupAddon align="inline-end">
                  <InputGroupButton
                    variant="secondary"
                    onClick={() => {
                      onSaveDonateUrl(urlDraft.trim())
                      setEditingDonate(false)
                    }}
                  >
                    Save
                  </InputGroupButton>
                </InputGroupAddon>
              </InputGroup>
            ) : (
              <p className="text-muted-foreground">
                Optional sponsor link for supporting ongoing development.
              </p>
            )}
          </section>
        </div>
      </DialogContent>
    </Dialog>
  )
}