import { useState } from "react"
import { AppWindowIcon } from "lucide-react"
import { cn } from "@/lib/utils"

type AppIconSize = "xs" | "sm" | "md" | "lg"

interface AppIconBadgeProps {
  iconDataUrl?: string | null
  appName?: string | null
  exeName?: string | null
  size?: AppIconSize
  active?: boolean
  monogramFallback?: boolean
  className?: string
}

export function formatFriendlyAppName(
  exeName?: string | null,
  appName?: string | null
): string {
  const trimmedApp = appName?.trim()
  if (trimmedApp) {
    return trimmedApp
  }

  const rawExe = exeName?.trim() ?? ""
  if (!rawExe) {
    return "Application"
  }

  const withoutExt = rawExe.replace(/\.exe$/i, "").trim()
  if (!withoutExt) {
    return rawExe
  }

  const spaced = withoutExt.replace(/[_-]+/g, " ").trim()
  if (!spaced) {
    return withoutExt
  }

  if (spaced === spaced.toLowerCase()) {
    return spaced.replace(/\b\w/g, (ch) => ch.toUpperCase())
  }

  return spaced.charAt(0).toUpperCase() + spaced.slice(1)
}

export function normalizeExeFilename(input: string): string {
  const trimmed = input.trim().replace(/^"+|"+$/g, "")
  if (!trimmed) return ""
  const slashIdx = Math.max(trimmed.lastIndexOf("\\"), trimmed.lastIndexOf("/"))
  const base = slashIdx >= 0 ? trimmed.slice(slashIdx + 1) : trimmed
  if (!base) return ""
  return base.toLowerCase().endsWith(".exe") ? base : `${base}.exe`
}

export function isLatchSelfExecutable(exeName?: string | null): boolean {
  if (!exeName) return false
  const normalized = normalizeExeFilename(exeName).toLowerCase()
  return normalized === "latch.exe" || normalized === "latch.app.exe"
}

function getSizeClasses(size: AppIconSize): {
  box: string
  img: string
  icon: string
  text: string
} {
  switch (size) {
    case "xs":
      return {
        box: "size-4 rounded-[3px]",
        img: "size-3.5",
        icon: "size-2.5",
        text: "text-[9px]",
      }
    case "sm":
      return {
        box: "size-5 rounded-[4px]",
        img: "size-3.5",
        icon: "size-3",
        text: "text-[10px]",
      }
    case "md":
      return {
        box: "size-7 rounded-[6px]",
        img: "size-4.5",
        icon: "size-3.5",
        text: "text-[11px]",
      }
    case "lg":
      return {
        box: "size-9 rounded-[8px]",
        img: "size-6",
        icon: "size-4",
        text: "text-xs",
      }
    default: {
      const _exhaustive: never = size
      return _exhaustive
    }
  }
}

export function AppIconBadge({
  iconDataUrl,
  appName,
  exeName,
  size = "sm",
  active = false,
  monogramFallback = false,
  className,
}: AppIconBadgeProps) {
  const [failedUrl, setFailedUrl] = useState<string | null>(null)
  const dims = getSizeClasses(size)
  const label = formatFriendlyAppName(exeName, appName)
  const hasValidIcon = Boolean(iconDataUrl) && iconDataUrl !== failedUrl

  return (
    <span
      aria-hidden="true"
      className={cn(
        "inline-flex shrink-0 items-center justify-center border transition-colors",
        dims.box,
        hasValidIcon
          ? active
            ? "border-primary/40 bg-primary/10"
            : "border-border/75 bg-muted/45"
          : active
            ? "border-primary/40 bg-primary/15 text-primary"
            : "border-border/80 bg-muted/60 text-muted-foreground",
        className
      )}
    >
      {hasValidIcon ? (
        <img
          src={iconDataUrl ?? undefined}
          alt=""
          draggable={false}
          onError={() => {
            if (iconDataUrl) setFailedUrl(iconDataUrl)
          }}
          className={cn("shrink-0 object-contain select-none", dims.img)}
        />
      ) : monogramFallback ? (
        <span className={cn("font-mono font-semibold", dims.text)}>
          {label.charAt(0).toUpperCase()}
        </span>
      ) : (
        <AppWindowIcon className={cn("shrink-0", dims.icon)} />
      )}
    </span>
  )
}
