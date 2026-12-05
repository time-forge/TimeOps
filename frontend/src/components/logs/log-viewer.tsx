import { useEffect, useMemo, useRef, useState, type ReactNode } from "react"

import { IconButton } from "@/components/shared/icon-button"
import { Icon } from "@/components/shared/icons"
import { QueryState } from "@/components/shared/query-state"
import { Button } from "@/components/ui/button"
import { Input } from "@/components/ui/input"
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from "@/components/ui/select"
import { LOG_TAIL_CHOICES, stripAnsi } from "@/lib/logs"
import { cn } from "@/lib/utils"

/**
 * The log body shared by pod and container logs: toolbar (source-specific controls first, lines, filter, timestamps,
 * wrap, Live, refresh, download) and the text. The text is only shown: never stored. The caller owns the query.
 */
export function LogViewer({
  text,
  isLoading,
  error,
  isFetching,
  onRefresh,
  live,
  onLiveChange,
  liveDisabled,
  tailLines,
  onTailLinesChange,
  timestamps,
  onTimestampsChange,
  fileName,
  truncated,
  leading,
  trailing,
}: {
  text: string | undefined
  isLoading: boolean
  error: unknown
  isFetching: boolean
  onRefresh: () => void
  live: boolean
  onLiveChange: (live: boolean) => void
  liveDisabled?: boolean
  tailLines: number
  onTailLinesChange: (lines: number) => void
  timestamps: boolean
  onTimestampsChange: (on: boolean) => void
  /** Download name, without `.log`. */
  fileName: string
  /** The Api cut the start (too long). */
  truncated?: boolean
  /** Controls of the source before the common ones (e.g. a container select). */
  leading?: ReactNode
  /** Toggles of the source before the common ones (e.g. Previous). */
  trailing?: ReactNode
}) {
  const [wrap, setWrap] = useState(false)
  const [filter, setFilter] = useState("")
  const scroller = useRef<HTMLDivElement>(null)

  const lines = useMemo(() => {
    const all = stripAnsi(text ?? "").split("\n")
    if (all.at(-1) === "") all.pop()
    const needle = filter.trim().toLowerCase()
    return needle ? all.filter((line) => line.toLowerCase().includes(needle)) : all
  }, [text, filter])

  useEffect(() => {
    // Scroll the log box only: scrollIntoView would also move the page when the viewer sits in a page, not a sheet.
    const box = scroller.current
    if (live && box) box.scrollTop = box.scrollHeight
  }, [lines, live])

  const download = () => {
    const blob = new Blob([stripAnsi(text ?? "")], { type: "text/plain" })
    const url = URL.createObjectURL(blob)
    const link = document.createElement("a")
    link.href = url
    link.download = `${fileName}.log`
    link.click()
    URL.revokeObjectURL(url)
  }

  const tails = LOG_TAIL_CHOICES.map((n) => ({ value: String(n), label: `Last ${n} lines` }))
  const following = live && !liveDisabled

  return (
    <>
      <div className="flex flex-wrap items-center gap-2 border-b px-4 py-2 text-xs">
        {leading}
        <Select
          items={tails}
          value={String(tailLines)}
          onValueChange={(v) => v && onTailLinesChange(Number(v))}
        >
          <SelectTrigger size="sm" className="w-36 text-xs" aria-label="Lines">
            <SelectValue />
          </SelectTrigger>
          <SelectContent>
            {tails.map((t) => (
              <SelectItem key={t.value} value={t.value} className="text-xs">
                {t.label}
              </SelectItem>
            ))}
          </SelectContent>
        </Select>
        <div className="relative w-48">
          <Icon
            name="search"
            className="absolute top-1/2 left-2.5 size-3.5 -translate-y-1/2 text-muted-foreground"
          />
          <Input
            value={filter}
            onChange={(e) => setFilter(e.target.value)}
            placeholder="Filter lines…"
            className="pl-8 text-xs"
            aria-label="Filter lines"
          />
        </div>
        <span className="font-mono text-muted-foreground">{lines.length} lines</span>
        {truncated && <span className="text-warning">start cut (over 1 MiB)</span>}
        <div className="ml-auto flex items-center gap-1">
          {trailing}
          <LogToggle
            on={timestamps}
            onClick={() => onTimestampsChange(!timestamps)}
            title="Prefix each line with its timestamp"
          >
            Timestamps
          </LogToggle>
          <LogToggle on={wrap} onClick={() => setWrap(!wrap)} title="Wrap long lines">
            Wrap
          </LogToggle>
          <Button
            variant="outline"
            size="sm"
            onClick={() => onLiveChange(!live)}
            aria-pressed={following}
            disabled={liveDisabled}
            className={cn(following && "border-success/30 bg-success/10 text-success")}
          >
            <Icon name={following ? "pause" : "play"} data-icon="inline-start" />
            {following ? "Live" : "Paused"}
          </Button>
          <IconButton
            icon="refresh"
            label="Refresh now"
            variant="outline"
            spin={isFetching}
            onClick={onRefresh}
          />
          <IconButton
            icon="download"
            label="Download log"
            title="Download as .log"
            variant="outline"
            onClick={download}
          />
        </div>
      </div>

      <div ref={scroller} className="min-h-0 flex-1 overflow-auto bg-muted/30 p-3">
        {isLoading || (error && text === undefined) ? (
          <QueryState isLoading={isLoading} error={error} />
        ) : lines.length === 0 ? (
          <p className="text-xs text-muted-foreground">
            {filter ? "No line matches the filter." : "The log is empty."}
          </p>
        ) : (
          <pre
            className={cn(
              "font-mono text-xs leading-relaxed text-foreground",
              wrap ? "break-all whitespace-pre-wrap" : "whitespace-pre"
            )}
          >
            {lines.join("\n")}
          </pre>
        )}
      </div>
    </>
  )
}

/** An on/off toolbar button of the log viewer. */
export function LogToggle({
  on,
  onClick,
  title,
  children,
}: {
  on: boolean
  onClick: () => void
  title: string
  children: ReactNode
}) {
  return (
    <Button
      variant="ghost"
      size="sm"
      onClick={onClick}
      aria-pressed={on}
      title={title}
      className={cn("text-xs", on ? "bg-primary/10 text-primary" : "text-muted-foreground")}
    >
      {children}
    </Button>
  )
}
