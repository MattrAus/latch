import { useRef, useState, type KeyboardEvent, type ReactNode } from "react"
import { motion } from "motion/react"
import { cn } from "@/lib/utils"

export interface SegmentedTabItem<T extends string> {
  value: T
  label: string
  icon?: ReactNode
  count?: number
}

interface SegmentedTabsProps<T extends string> {
  items: readonly SegmentedTabItem<T>[]
  value: T
  onValueChange: (value: T) => void
  layoutGroupId?: string
  className?: string
  "aria-label"?: string
}

/**
 * Fluid segmented tab control inspired by 21st.dev `micka_design/tabs-base`:
 * spring-animated active pill + cursor-following hover highlight.
 */
export function SegmentedTabs<T extends string>({
  items,
  value,
  onValueChange,
  layoutGroupId = "segmented-tabs",
  className,
  "aria-label": ariaLabel = "Navigation",
}: SegmentedTabsProps<T>) {
  const [hoveredValue, setHoveredValue] = useState<T | null>(null)
  const tabRefs = useRef<Array<HTMLButtonElement | null>>([])

  const handleKeyDown = (e: KeyboardEvent<HTMLDivElement>) => {
    const currentIndex = items.findIndex((item) => item.value === value)
    if (currentIndex === -1) return

    let nextIndex: number | null = null
    if (e.key === "ArrowRight") {
      nextIndex = (currentIndex + 1) % items.length
    } else if (e.key === "ArrowLeft") {
      nextIndex = (currentIndex - 1 + items.length) % items.length
    } else if (e.key === "Home") {
      nextIndex = 0
    } else if (e.key === "End") {
      nextIndex = items.length - 1
    }

    if (nextIndex !== null) {
      e.preventDefault()
      const nextItem = items[nextIndex]
      if (nextItem) {
        onValueChange(nextItem.value)
        tabRefs.current[nextIndex]?.focus()
      }
    }
  }

  return (
    <div
      role="tablist"
      aria-label={ariaLabel}
      onKeyDown={handleKeyDown}
      onMouseLeave={() => setHoveredValue(null)}
      className={cn(
        "relative inline-flex h-8 items-center rounded-lg border border-border/80 bg-muted/60 p-0.5",
        className
      )}
    >
      {items.map((item, idx) => {
        const isActive = item.value === value
        const isHovered = item.value === hoveredValue

        return (
          <button
            key={item.value}
            ref={(el) => {
              tabRefs.current[idx] = el
            }}
            type="button"
            role="tab"
            aria-selected={isActive}
            tabIndex={isActive ? 0 : -1}
            onClick={() => onValueChange(item.value)}
            onMouseEnter={() => setHoveredValue(item.value)}
            className={cn(
              "relative z-10 inline-flex h-full items-center gap-1.5 rounded-[6px] px-2 text-xs font-medium whitespace-nowrap transition-colors outline-none focus-visible:ring-2 focus-visible:ring-ring/60 min-[820px]:px-2.5",
              isActive
                ? "text-foreground"
                : "text-muted-foreground hover:text-foreground/90"
            )}
          >
            {isHovered && !isActive ? (
              <motion.span
                layoutId={`${layoutGroupId}-hover`}
                transition={{ type: "spring", stiffness: 520, damping: 40 }}
                className="pointer-events-none absolute inset-0 -z-10 rounded-[6px] bg-foreground/[0.045]"
              />
            ) : null}

            {isActive ? (
              <motion.span
                layoutId={`${layoutGroupId}-active`}
                transition={{ type: "spring", stiffness: 500, damping: 38 }}
                className="pointer-events-none absolute inset-0 -z-10 rounded-[6px] border border-border/80 bg-background shadow-2xs"
              />
            ) : null}

            {item.icon ? (
              <span className="flex shrink-0 items-center [&_svg]:size-3.5">
                {item.icon}
              </span>
            ) : null}
            <span>{item.label}</span>
            {typeof item.count === "number" && item.count > 0 ? (
              <span
                className={cn(
                  "inline-flex min-w-4 shrink-0 items-center justify-center rounded-full px-1.5 py-px font-mono text-[10px] font-medium leading-none tabular-nums",
                  isActive
                    ? "border border-primary/25 bg-primary/12 text-primary"
                    : "border border-transparent bg-muted/90 text-muted-foreground"
                )}
              >
                {item.count}
              </span>
            ) : null}
          </button>
        )
      })}
    </div>
  )
}
