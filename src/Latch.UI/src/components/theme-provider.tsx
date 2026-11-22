import * as React from "react"
import {
  sendCommand,
  subscribeHostEvents,
  type SystemThemeDto,
} from "@/lib/bridge"

export type Theme = "dark" | "light" | "system"
export type ResolvedTheme = "dark" | "light"

type ThemeProviderProps = {
  children: React.ReactNode
  defaultTheme?: Theme
  storageKey?: string
  disableTransitionOnChange?: boolean
}

type ThemeProviderState = {
  theme: Theme
  resolvedTheme: ResolvedTheme
  systemTheme: SystemThemeDto
  setTheme: (theme: Theme) => void
}

type Rgb = readonly [number, number, number]
type Oklch = readonly [number, number, number]

const COLOR_SCHEME_QUERY = "(prefers-color-scheme: dark)"
const LEGACY_STORAGE_KEY = "latch-theme"
const DEFAULT_ACCENT_HEX = "#0078D4"
const THEME_VALUES: readonly Theme[] = ["dark", "light", "system"]

const ThemeProviderContext = React.createContext<
  ThemeProviderState | undefined
>(undefined)

function isTheme(value: string | null): value is Theme {
  if (value === null) {
    return false
  }

  return THEME_VALUES.includes(value as Theme)
}

function getBrowserPrefersDark(): boolean {
  if (typeof window === "undefined") {
    return true
  }

  return window.matchMedia(COLOR_SCHEME_QUERY).matches
}

function normalizeHex(raw: string | null | undefined): string {
  if (!raw) {
    return DEFAULT_ACCENT_HEX
  }

  const trimmed = raw.trim().replace(/^#/, "")
  if (/^[0-9a-fA-F]{6}$/.test(trimmed)) {
    return `#${trimmed.toUpperCase()}`
  }

  return DEFAULT_ACCENT_HEX
}

function getInitialSystemTheme(): {
  hasHostBootstrap: boolean
  systemTheme: SystemThemeDto
} {
  if (typeof window === "undefined") {
    return {
      hasHostBootstrap: false,
      systemTheme: { isDark: true, accentHex: DEFAULT_ACCENT_HEX },
    }
  }

  const params = new URLSearchParams(window.location.search)
  const sysDarkParam = params.get("sysDark")
  const accentParam = params.get("accent")

  if (sysDarkParam !== null || accentParam !== null) {
    return {
      hasHostBootstrap: sysDarkParam !== null,
      systemTheme: {
        isDark:
          sysDarkParam !== null
            ? sysDarkParam === "1"
            : getBrowserPrefersDark(),
        accentHex: normalizeHex(accentParam),
      },
    }
  }

  return {
    hasHostBootstrap: false,
    systemTheme: {
      isDark: getBrowserPrefersDark(),
      accentHex: DEFAULT_ACCENT_HEX,
    },
  }
}

function parseHexToRgb(hex: string): Rgb {
  const clean = normalizeHex(hex).slice(1)
  const r = Number.parseInt(clean.slice(0, 2), 16)
  const g = Number.parseInt(clean.slice(2, 4), 16)
  const b = Number.parseInt(clean.slice(4, 6), 16)
  return [r, g, b]
}

function srgbChannelToLinear(value255: number): number {
  const s = value255 / 255
  return s <= 0.04045 ? s / 12.92 : ((s + 0.055) / 1.055) ** 2.4
}

function linearChannelToSrgb(linear: number): number {
  const clamped = Math.min(1, Math.max(0, linear))
  const s =
    clamped <= 0.0031308
      ? 12.92 * clamped
      : 1.055 * clamped ** (1 / 2.4) - 0.055
  return Math.round(Math.min(255, Math.max(0, s * 255)))
}

function formatRgbHex([r, g, b]: Rgb): string {
  const toHex = (n: number) => n.toString(16).padStart(2, "0")
  return `#${toHex(r)}${toHex(g)}${toHex(b)}`
}

function relativeLuminance([r, g, b]: Rgb): number {
  return (
    0.2126 * srgbChannelToLinear(r) +
    0.7152 * srgbChannelToLinear(g) +
    0.0722 * srgbChannelToLinear(b)
  )
}

function contrastRatio(lumA: number, lumB: number): number {
  const lighter = Math.max(lumA, lumB)
  const darker = Math.min(lumA, lumB)
  return (lighter + 0.05) / (darker + 0.05)
}

function rgbToOklch([r255, g255, b255]: Rgb): Oklch {
  const r = srgbChannelToLinear(r255)
  const g = srgbChannelToLinear(g255)
  const b = srgbChannelToLinear(b255)

  const l = 0.4122214708 * r + 0.5363325363 * g + 0.0514459929 * b
  const m = 0.2119034982 * r + 0.6806995451 * g + 0.1073969566 * b
  const s = 0.0883024619 * r + 0.2817188376 * g + 0.6299787005 * b

  const lRoot = Math.cbrt(l)
  const mRoot = Math.cbrt(m)
  const sRoot = Math.cbrt(s)

  const okL =
    0.2104542553 * lRoot + 0.793617785 * mRoot - 0.0040720468 * sRoot
  const okA =
    1.9779984951 * lRoot - 2.428592205 * mRoot + 0.4505937099 * sRoot
  const okB =
    0.0259040371 * lRoot + 0.7827717662 * mRoot - 0.808675766 * sRoot

  const chroma = Math.hypot(okA, okB)
  const hueRad = Math.atan2(okB, okA)
  const hueDeg = ((hueRad * 180) / Math.PI + 360) % 360
  return [okL, chroma, hueDeg]
}

function oklchToLinearRgb(okL: number, chroma: number, hueDeg: number): Rgb {
  const hueRad = (hueDeg * Math.PI) / 180
  const okA = chroma * Math.cos(hueRad)
  const okB = chroma * Math.sin(hueRad)

  const lRoot = okL + 0.3963377774 * okA + 0.2158037573 * okB
  const mRoot = okL - 0.1055613458 * okA - 0.0638541728 * okB
  const sRoot = okL - 0.0894841775 * okA - 1.291485548 * okB

  const l = lRoot * lRoot * lRoot
  const m = mRoot * mRoot * mRoot
  const s = sRoot * sRoot * sRoot

  const r = 4.0767416621 * l - 3.3077115913 * m + 0.2309699292 * s
  const g = -1.2684380046 * l + 2.6097574011 * m - 0.3413193965 * s
  const b = -0.0041960863 * l - 0.7034186147 * m + 1.707614701 * s
  return [r, g, b]
}

function isInSrgbGamut([r, g, b]: Rgb): boolean {
  const eps = 0.0005
  return (
    r >= -eps &&
    r <= 1 + eps &&
    g >= -eps &&
    g <= 1 + eps &&
    b >= -eps &&
    b <= 1 + eps
  )
}

function oklchToGamutRgb(okL: number, targetChroma: number, hueDeg: number): Rgb {
  const clampedL = Math.min(0.97, Math.max(0.08, okL))
  const direct = oklchToLinearRgb(clampedL, targetChroma, hueDeg)
  if (isInSrgbGamut(direct)) {
    return [
      linearChannelToSrgb(direct[0]),
      linearChannelToSrgb(direct[1]),
      linearChannelToSrgb(direct[2]),
    ]
  }

  let low = 0
  let high = targetChroma
  for (let i = 0; i < 14; i++) {
    const mid = (low + high) / 2
    if (isInSrgbGamut(oklchToLinearRgb(clampedL, mid, hueDeg))) {
      low = mid
    } else {
      high = mid
    }
  }

  const fitted = oklchToLinearRgb(clampedL, low, hueDeg)
  return [
    linearChannelToSrgb(fitted[0]),
    linearChannelToSrgb(fitted[1]),
    linearChannelToSrgb(fitted[2]),
  ]
}

function computeAccentTokens(accentHex: string, mode: ResolvedTheme) {
  const baseRgb = parseHexToRgb(accentHex)
  const [baseL, baseC, baseH] = rgbToOklch(baseRgb)
  const effectiveC = baseC < 0.015 ? baseC : Math.min(0.24, Math.max(baseC, 0.09))

  let primaryRgb: Rgb
  let ringRgb: Rgb
  let chart2Rgb: Rgb
  let chart3Rgb: Rgb
  let chart4Rgb: Rgb
  let chart5Rgb: Rgb

  switch (mode) {
    case "dark": {
      const darkSurfaceLum = 0.0097 // #191919
      let targetL = Math.min(0.81, Math.max(0.7, baseL + 0.14))
      primaryRgb = oklchToGamutRgb(targetL, effectiveC, baseH)

      while (
        contrastRatio(relativeLuminance(primaryRgb), darkSurfaceLum) < 4.8 &&
        targetL < 0.86
      ) {
        targetL += 0.02
        primaryRgb = oklchToGamutRgb(targetL, effectiveC, baseH)
      }

      ringRgb = oklchToGamutRgb(Math.min(0.83, targetL + 0.02), effectiveC, baseH)
      chart2Rgb = oklchToGamutRgb(Math.max(0.6, targetL - 0.08), effectiveC, baseH)
      chart3Rgb = oklchToGamutRgb(Math.max(0.5, targetL - 0.16), effectiveC, baseH)
      chart4Rgb = oklchToGamutRgb(Math.min(0.86, targetL + 0.06), effectiveC * 0.85, baseH)
      chart5Rgb = oklchToGamutRgb(Math.max(0.42, targetL - 0.24), effectiveC * 0.85, baseH)
      break
    }
    case "light": {
      const lightSurfaceLum = 1.0 // #ffffff
      let targetL = Math.max(0.42, Math.min(0.55, baseL))
      primaryRgb = oklchToGamutRgb(targetL, effectiveC, baseH)

      while (
        contrastRatio(lightSurfaceLum, relativeLuminance(primaryRgb)) < 4.5 &&
        targetL > 0.34
      ) {
        targetL -= 0.02
        primaryRgb = oklchToGamutRgb(targetL, effectiveC, baseH)
      }

      ringRgb = oklchToGamutRgb(Math.min(0.6, targetL + 0.04), effectiveC, baseH)
      chart2Rgb = oklchToGamutRgb(Math.min(0.64, targetL + 0.09), effectiveC, baseH)
      chart3Rgb = oklchToGamutRgb(Math.max(0.36, targetL - 0.08), effectiveC, baseH)
      chart4Rgb = oklchToGamutRgb(Math.min(0.72, targetL + 0.16), effectiveC * 0.85, baseH)
      chart5Rgb = oklchToGamutRgb(Math.max(0.3, targetL - 0.14), effectiveC * 0.85, baseH)
      break
    }
    default: {
      const _exhaustive: never = mode
      return _exhaustive
    }
  }

  const primaryLum = relativeLuminance(primaryRgb)
  const primaryForeground = primaryLum > 0.34 ? "#0a0a0c" : "#ffffff"
  const primaryHex = formatRgbHex(primaryRgb)
  const ringHex = formatRgbHex(ringRgb)

  return {
    primary: primaryHex,
    primaryForeground,
    ring: ringHex,
    chart1: primaryHex,
    chart2: formatRgbHex(chart2Rgb),
    chart3: formatRgbHex(chart3Rgb),
    chart4: formatRgbHex(chart4Rgb),
    chart5: formatRgbHex(chart5Rgb),
  }
}

function applyAccentCssVariables(
  root: HTMLElement,
  accentHex: string,
  mode: ResolvedTheme
) {
  const tokens = computeAccentTokens(accentHex, mode)
  root.style.setProperty("--primary", tokens.primary)
  root.style.setProperty("--primary-foreground", tokens.primaryForeground)
  root.style.setProperty("--ring", tokens.ring)
  root.style.setProperty("--sidebar-primary", tokens.primary)
  root.style.setProperty("--sidebar-primary-foreground", tokens.primaryForeground)
  root.style.setProperty("--sidebar-ring", tokens.ring)
  root.style.setProperty("--chart-1", tokens.chart1)
  root.style.setProperty("--chart-2", tokens.chart2)
  root.style.setProperty("--chart-3", tokens.chart3)
  root.style.setProperty("--chart-4", tokens.chart4)
  root.style.setProperty("--chart-5", tokens.chart5)
}

function disableTransitionsTemporarily() {
  const style = document.createElement("style")
  style.appendChild(
    document.createTextNode(
      "*,*::before,*::after{-webkit-transition:none!important;transition:none!important}"
    )
  )
  document.head.appendChild(style)

  return () => {
    window.getComputedStyle(document.body)
    requestAnimationFrame(() => {
      requestAnimationFrame(() => {
        style.remove()
      })
    })
  }
}

function resolveEffectiveTheme(
  theme: Theme,
  systemIsDark: boolean
): ResolvedTheme {
  switch (theme) {
    case "dark":
      return "dark"
    case "light":
      return "light"
    case "system":
      return systemIsDark ? "dark" : "light"
    default: {
      const _exhaustive: never = theme
      return _exhaustive
    }
  }
}

export function ThemeProvider({
  children,
  defaultTheme = "system",
  storageKey = "latch-appearance-mode",
  disableTransitionOnChange = true,
  ...props
}: ThemeProviderProps) {
  const initialBootstrap = React.useMemo(() => getInitialSystemTheme(), [])
  const hasHostThemeRef = React.useRef<boolean>(initialBootstrap.hasHostBootstrap)

  const [systemTheme, setSystemTheme] = React.useState<SystemThemeDto>(
    initialBootstrap.systemTheme
  )

  const [theme, setThemeState] = React.useState<Theme>(() => {
    try {
      localStorage.removeItem(LEGACY_STORAGE_KEY)
      const storedTheme = localStorage.getItem(storageKey)
      if (isTheme(storedTheme)) {
        return storedTheme
      }
    } catch {
      // Ignore storage errors in restricted contexts.
    }

    return defaultTheme
  })

  const setTheme = React.useCallback(
    (nextTheme: Theme) => {
      try {
        localStorage.setItem(storageKey, nextTheme)
      } catch {
        // Ignore storage errors.
      }
      setThemeState(nextTheme)
    },
    [storageKey]
  )

  // Listen to live Windows systemTheme updates pushed over the WebView2 bridge
  React.useEffect(() => {
    return subscribeHostEvents((evt) => {
      if (evt.type === "state" && evt.data.systemTheme) {
        hasHostThemeRef.current = true
        const nextAccent = normalizeHex(evt.data.systemTheme.accentHex)
        const nextIsDark = Boolean(evt.data.systemTheme.isDark)

        setSystemTheme((prev) => {
          if (prev.isDark === nextIsDark && prev.accentHex === nextAccent) {
            return prev
          }
          return { isDark: nextIsDark, accentHex: nextAccent }
        })
      }
    })
  }, [])

  // Fallback to matchMedia("(prefers-color-scheme: dark)") when running outside the Win32 host
  React.useEffect(() => {
    const mediaQuery = window.matchMedia(COLOR_SCHEME_QUERY)
    const handleChange = () => {
      if (!hasHostThemeRef.current) {
        setSystemTheme((prev) => ({
          ...prev,
          isDark: mediaQuery.matches,
        }))
      }
    }

    mediaQuery.addEventListener("change", handleChange)
    return () => {
      mediaQuery.removeEventListener("change", handleChange)
    }
  }, [])

  const resolvedTheme = React.useMemo<ResolvedTheme>(
    () => resolveEffectiveTheme(theme, systemTheme.isDark),
    [theme, systemTheme.isDark]
  )

  // Apply .dark / .light class, dynamic contrast-safe Windows accent CSS vars, and native titlebar sync
  React.useLayoutEffect(() => {
    const root = document.documentElement
    const classChanged = !root.classList.contains(resolvedTheme)
    const restoreTransitions =
      disableTransitionOnChange && classChanged
        ? disableTransitionsTemporarily()
        : null

    root.classList.remove("light", "dark")
    root.classList.add(resolvedTheme)
    root.style.colorScheme = resolvedTheme

    applyAccentCssVariables(root, systemTheme.accentHex, resolvedTheme)

    sendCommand({
      type: "syncWindowTheme",
      mode: theme,
      isDark: resolvedTheme === "dark",
    })

    if (restoreTransitions) {
      restoreTransitions()
    }
  }, [theme, resolvedTheme, systemTheme.accentHex, disableTransitionOnChange])

  React.useEffect(() => {
    const handleStorageChange = (event: StorageEvent) => {
      if (event.storageArea !== localStorage || event.key !== storageKey) {
        return
      }

      if (isTheme(event.newValue)) {
        setThemeState(event.newValue)
        return
      }

      setThemeState(defaultTheme)
    }

    window.addEventListener("storage", handleStorageChange)
    return () => {
      window.removeEventListener("storage", handleStorageChange)
    }
  }, [defaultTheme, storageKey])

  const value = React.useMemo(
    () => ({
      theme,
      resolvedTheme,
      systemTheme,
      setTheme,
    }),
    [theme, resolvedTheme, systemTheme, setTheme]
  )

  return (
    <ThemeProviderContext.Provider {...props} value={value}>
      {children}
    </ThemeProviderContext.Provider>
  )
}

export const useTheme = () => {
  const context = React.useContext(ThemeProviderContext)

  if (context === undefined) {
    throw new Error("useTheme must be used within a ThemeProvider")
  }

  return context
}
