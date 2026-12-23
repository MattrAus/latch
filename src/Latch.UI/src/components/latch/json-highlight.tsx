import { cn } from "@/lib/utils"

type JsonTokenKind =
  | "key"
  | "string"
  | "number"
  | "literal"
  | "punctuation"
  | "plain"

interface JsonToken {
  kind: JsonTokenKind
  text: string
}

const TOKEN_CLASS: Record<JsonTokenKind, string> = {
  key: "text-foreground/90",
  string: "text-emerald-600 dark:text-emerald-400",
  number: "text-primary",
  literal: "text-primary",
  punctuation: "text-muted-foreground",
  plain: "text-muted-foreground",
}

function tokenizeJson(source: string): JsonToken[] {
  const tokens: JsonToken[] = []
  let index = 0

  while (index < source.length) {
    const char = source[index]

    if (char === '"') {
      let end = index + 1
      while (end < source.length) {
        if (source[end] === "\\") {
          end += 2
          continue
        }
        if (source[end] === '"') {
          end += 1
          break
        }
        end += 1
      }

      const text = source.slice(index, end)
      let lookAhead = end
      while (lookAhead < source.length && /\s/.test(source[lookAhead] ?? "")) {
        lookAhead += 1
      }
      tokens.push({
        kind: source[lookAhead] === ":" ? "key" : "string",
        text,
      })
      index = end
      continue
    }

    if (/[-0-9]/.test(char)) {
      let end = index + 1
      while (end < source.length && /[0-9.eE+-]/.test(source[end] ?? "")) {
        end += 1
      }
      tokens.push({ kind: "number", text: source.slice(index, end) })
      index = end
      continue
    }

    if (source.startsWith("true", index) || source.startsWith("null", index)) {
      const text = source.startsWith("true", index) ? "true" : "null"
      tokens.push({ kind: "literal", text })
      index += text.length
      continue
    }

    if (source.startsWith("false", index)) {
      tokens.push({ kind: "literal", text: "false" })
      index += 5
      continue
    }

    if ("{}[],:".includes(char)) {
      tokens.push({ kind: "punctuation", text: char })
      index += 1
      continue
    }

    tokens.push({ kind: "plain", text: char })
    index += 1
  }

  return tokens
}

export function JsonHighlight({
  json,
  className,
}: {
  json: string
  className?: string
}) {
  const tokens = tokenizeJson(json)

  return (
    <pre
      className={cn(
        "overflow-auto font-mono text-[10.5px] leading-relaxed whitespace-pre-wrap break-all",
        className
      )}
    >
      {tokens.map((token, index) => (
        <span key={`${token.kind}-${index}`} className={TOKEN_CLASS[token.kind]}>
          {token.text}
        </span>
      ))}
    </pre>
  )
}
