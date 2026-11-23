import type { ReactNode } from "react"

interface ReleaseNotesProps {
  markdown: string
  onOpenRepoUrl: (url: string) => void
}

type NoteBlock =
  | { kind: "heading"; level: 2 | 3; text: string }
  | { kind: "hr" }
  | { kind: "paragraph"; text: string }
  | { kind: "list"; items: { indent: boolean; text: string }[] }

const ALLOWED_REPO_PREFIX = "https://github.com/MattrAus/latch"

function isAllowedRepoUrl(url: string): boolean {
  return (
    url === ALLOWED_REPO_PREFIX || url.startsWith(`${ALLOWED_REPO_PREFIX}/`)
  )
}

function shortenRepoUrlLabel(url: string): string {
  const comparePrefix = `${ALLOWED_REPO_PREFIX}/compare/`
  if (url.startsWith(comparePrefix)) {
    return url.slice(comparePrefix.length)
  }
  const commitsPrefix = `${ALLOWED_REPO_PREFIX}/commits/`
  if (url.startsWith(commitsPrefix)) {
    return url.slice(commitsPrefix.length)
  }
  const pullPrefix = `${ALLOWED_REPO_PREFIX}/pull/`
  if (url.startsWith(pullPrefix)) {
    return `#${url.slice(pullPrefix.length)}`
  }
  return url.replace(/^https:\/\//, "")
}

function renderInlineMarkdown(
  text: string,
  onOpenRepoUrl: (url: string) => void
): ReactNode[] {
  const tokenPattern =
    /(\*\*[^*]+\*\*|`[^`]+`|\[([^\]]+)\]\((https:\/\/[^\s)]+)\)|https:\/\/github\.com\/MattrAus\/latch(?:\/[^\s)]*)?)/g

  const parts: ReactNode[] = []
  let lastIndex = 0
  let keyIdx = 0

  for (const match of text.matchAll(tokenPattern)) {
    const start = match.index ?? 0
    if (start > lastIndex) {
      parts.push(text.slice(lastIndex, start))
    }

    const full = match[0]
    if (full.startsWith("**") && full.endsWith("**")) {
      parts.push(
        <strong key={keyIdx++} className="font-semibold text-foreground">
          {full.slice(2, -2)}
        </strong>
      )
    } else if (full.startsWith("`") && full.endsWith("`")) {
      parts.push(
        <code
          key={keyIdx++}
          className="rounded border border-border/70 bg-muted/70 px-1 py-px font-mono text-[10.5px] text-foreground/90"
        >
          {full.slice(1, -1)}
        </code>
      )
    } else if (full.startsWith("[")) {
      const label = match[2] ?? full
      const href = match[3] ?? ""
      if (isAllowedRepoUrl(href)) {
        parts.push(
          <button
            key={keyIdx++}
            type="button"
            onClick={() => onOpenRepoUrl(href)}
            className="inline font-medium text-primary underline-offset-2 hover:underline"
          >
            {label}
          </button>
        )
      } else {
        parts.push(label)
      }
    } else if (isAllowedRepoUrl(full)) {
      parts.push(
        <button
          key={keyIdx++}
          type="button"
          onClick={() => onOpenRepoUrl(full)}
          className="inline font-mono text-[10.5px] font-medium text-primary underline-offset-2 hover:underline"
        >
          {shortenRepoUrlLabel(full)}
        </button>
      )
    } else {
      parts.push(full)
    }

    lastIndex = start + full.length
  }

  if (lastIndex < text.length) {
    parts.push(text.slice(lastIndex))
  }

  return parts
}

function parseMarkdownBlocks(markdown: string): NoteBlock[] {
  const lines = markdown.replace(/\r\n/g, "\n").split("\n")
  const blocks: NoteBlock[] = []
  let currentList: { indent: boolean; text: string }[] | null = null
  let currentParagraph: string[] = []

  const flushParagraph = () => {
    if (currentParagraph.length > 0) {
      blocks.push({ kind: "paragraph", text: currentParagraph.join(" ") })
      currentParagraph = []
    }
  }

  const flushList = () => {
    if (currentList && currentList.length > 0) {
      blocks.push({ kind: "list", items: currentList })
      currentList = null
    }
  }

  for (const rawLine of lines) {
    const trimmed = rawLine.trim()
    if (!trimmed) {
      flushParagraph()
      flushList()
      continue
    }

    if (/^(-{3,}|\*{3,}|_{3,})$/.test(trimmed)) {
      flushParagraph()
      flushList()
      blocks.push({ kind: "hr" })
      continue
    }

    const headingMatch = /^(#{1,4})\s+(.+)$/.exec(trimmed)
    if (headingMatch) {
      flushParagraph()
      flushList()
      const hashes = headingMatch[1]?.length ?? 3
      blocks.push({
        kind: "heading",
        level: hashes <= 2 ? 2 : 3,
        text: headingMatch[2] ?? "",
      })
      continue
    }

    const bulletMatch = /^(\s*)[-*]\s+(.+)$/.exec(rawLine)
    if (bulletMatch) {
      flushParagraph()
      const indent = (bulletMatch[1]?.length ?? 0) >= 2
      const itemText = (bulletMatch[2] ?? "").trim()
      if (!currentList) {
        currentList = []
      }
      currentList.push({ indent, text: itemText })
      continue
    }

    flushList()
    currentParagraph.push(trimmed)
  }

  flushParagraph()
  flushList()
  return blocks
}

export function ReleaseNotes({ markdown, onOpenRepoUrl }: ReleaseNotesProps) {
  const blocks = parseMarkdownBlocks(markdown)

  return (
    <div className="space-y-2 text-[11.5px] leading-relaxed text-muted-foreground">
      {blocks.map((block, index) => {
        switch (block.kind) {
          case "heading":
            return (
              <div
                key={index}
                className={
                  block.level === 2
                    ? "pt-0.5 text-xs font-semibold text-foreground"
                    : "pt-0.5 text-[11px] font-semibold tracking-wide text-foreground/90 uppercase"
                }
              >
                {renderInlineMarkdown(block.text, onOpenRepoUrl)}
              </div>
            )
          case "hr":
            return <hr key={index} className="border-border/60" />
          case "paragraph":
            return (
              <p key={index}>
                {renderInlineMarkdown(block.text, onOpenRepoUrl)}
              </p>
            )
          case "list":
            return (
              <ul key={index} className="space-y-1">
                {block.items.map((item, itemIdx) => (
                  <li
                    key={itemIdx}
                    className={
                      item.indent
                        ? "flex items-start gap-2 pl-3.5 text-[11px]"
                        : "flex items-start gap-2"
                    }
                  >
                    <span
                      aria-hidden="true"
                      className={
                        item.indent
                          ? "mt-[7px] size-1 shrink-0 rounded-full bg-muted-foreground/60"
                          : "mt-[6px] size-1.5 shrink-0 rounded-full bg-primary/80"
                      }
                    />
                    <span className="min-w-0 flex-1">
                      {renderInlineMarkdown(item.text, onOpenRepoUrl)}
                    </span>
                  </li>
                ))}
              </ul>
            )
          default: {
            const _exhaustive: never = block
            return _exhaustive
          }
        }
      })}
    </div>
  )
}
