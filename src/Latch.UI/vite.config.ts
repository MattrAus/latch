import { readFileSync } from "node:fs"
import { resolve } from "node:path"
import tailwindcss from "@tailwindcss/vite"
import react from "@vitejs/plugin-react"
import { defineConfig } from "vite"

function readLatchVersion(): string {
  const propsPath = resolve(import.meta.dirname, "../../Directory.Build.props")
  const xml = readFileSync(propsPath, "utf8")
  const match = xml.match(/<Version>([^<]+)<\/Version>/)
  const version = match?.[1]?.trim()
  if (!version) {
    throw new Error("Directory.Build.props is missing <Version>")
  }
  return version
}

export default defineConfig({
  base: "./",
  plugins: [react(), tailwindcss()],
  define: {
    __LATCH_VERSION__: JSON.stringify(readLatchVersion()),
  },
  resolve: {
    alias: {
      "@": resolve(import.meta.dirname, "./src"),
    },
  },
  build: {
    chunkSizeWarningLimit: 1000,
  },
})
