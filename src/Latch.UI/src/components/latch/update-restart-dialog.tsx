import { useState } from "react"
import { LoaderCircleIcon, RefreshCwIcon, SparklesIcon } from "lucide-react"
import {
  AlertDialog,
  AlertDialogAction,
  AlertDialogCancel,
  AlertDialogContent,
  AlertDialogDescription,
  AlertDialogFooter,
  AlertDialogHeader,
  AlertDialogTitle,
} from "@/components/ui/alert-dialog"

interface UpdateRestartDialogProps {
  version: string | null
  isDowngrade?: boolean
  onOpenChange: (open: boolean) => void
  onConfirmRestart: () => void
}

export function UpdateRestartDialog({
  version,
  isDowngrade = false,
  onOpenChange,
  onConfirmRestart,
}: UpdateRestartDialogProps) {
  const [restarting, setRestarting] = useState(false)
  const open = Boolean(version)

  const handleConfirm = () => {
    setRestarting(true)
    onConfirmRestart()
  }

  return (
    <AlertDialog
      open={open}
      onOpenChange={(nextOpen) => {
        if (!nextOpen && !restarting) {
          onOpenChange(false)
        }
      }}
    >
      <AlertDialogContent className="sm:max-w-[400px]">
        <AlertDialogHeader className="gap-3 sm:place-items-start sm:text-left">
          <div className="flex items-center gap-2.5">
            <div className="flex size-9 shrink-0 items-center justify-center rounded-lg border border-primary/35 bg-primary/15 text-primary">
              <SparklesIcon className="size-4" />
            </div>
            <div className="space-y-0.5">
              <div className="flex items-center gap-2">
                <AlertDialogTitle className="text-base font-semibold">
                  {isDowngrade
                    ? "Restart to return to stable?"
                    : "Restart to finish updating?"}
                </AlertDialogTitle>
              </div>
              {version ? (
                <div className="flex items-center gap-1.5 text-xs text-muted-foreground">
                  <span>Ready to launch</span>
                  <span className="rounded-[4px] border border-primary/35 bg-primary/15 px-1.5 py-px font-mono text-[11px] font-semibold text-primary">
                    Latch v{version}
                  </span>
                </div>
              ) : null}
            </div>
          </div>

          <AlertDialogDescription className="text-xs leading-relaxed">
            {isDowngrade ? (
              <>
                The stable release has been downloaded and staged in the
                background. Restart Latch now to return to stable, or choose{" "}
                <span className="font-medium text-foreground">Later</span> to
                keep working. Your layouts, launch rules, and snapped windows
                stay untouched.
              </>
            ) : (
              <>
                The update has been downloaded and installed in the background.
                Restart Latch now to switch to the new version, or choose{" "}
                <span className="font-medium text-foreground">Later</span> to
                keep working. Your layouts, launch rules, and snapped windows
                stay untouched.
              </>
            )}
          </AlertDialogDescription>
        </AlertDialogHeader>

        <AlertDialogFooter>
          <AlertDialogCancel size="sm" disabled={restarting}>
            Later
          </AlertDialogCancel>
          <AlertDialogAction
            size="sm"
            disabled={restarting}
            onClick={handleConfirm}
          >
            {restarting ? (
              <LoaderCircleIcon
                data-icon="inline-start"
                className="animate-spin"
              />
            ) : (
              <RefreshCwIcon data-icon="inline-start" />
            )}
            {restarting ? "Restarting…" : "Restart Latch"}
          </AlertDialogAction>
        </AlertDialogFooter>
      </AlertDialogContent>
    </AlertDialog>
  )
}
