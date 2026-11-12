import { useEffect, useMemo, useRef, useState } from "react"

import type { PodSummary } from "@/@types/models"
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
import {
  Sheet,
  SheetContent,
  SheetDescription,
  SheetHeader,
  SheetTitle,
} from "@/components/ui/sheet"
import { useGetPodLogs } from "@/hooks/api/use-cluster-resource"
import { useWorkspaceId } from "@/hooks/use-workspace-id"
import { stripAnsi } from "@/lib/cluster-resource"
import { cn } from "@/lib/utils"

/** Choices of lines to read (the Api's maximum is 5000). */
const TAIL_CHOICES = [100, 500, 1000, 5000] as const
const DEFAULT_TAIL = 500

/**
 * A pod's log (the reference's log dock, as a Sheet: see docs/ui.md "No bottom dock"). Reads the last lines and, while
 * Live, reads them again every 5 seconds (no streaming yet). The text is only shown: never stored.
 */
export function PodLogsSheet({
  clusterId,
  pod,
  onOpenChange,
}: {
  clusterId: string
  pod: PodSummary | null
  onOpenChange: (open: boolean) => void
}) {
  return (
    <Sheet open={pod !== null} onOpenChange={onOpenChange}>
      <SheetContent
        side="right"
        className="w-full gap-0 data-[side=right]:w-full data-[side=right]:sm:max-w-4xl"
      >
        {pod && <LogsBody clusterId={clusterId} pod={pod} />}
      </SheetContent>
    </Sheet>
  )
}

function LogsBody({ clusterId, pod }: { clusterId: string; pod: PodSummary }) {
  const workspaceId = useWorkspaceId()
  const [container, setContainer] = useState(pod.containers[0] ?? "")
  const [tailLines, setTailLines] = useState<number>(DEFAULT_TAIL)
  const [previous, setPrevious] = useState(false)
  const [timestamps, setTimestamps] = useState(false)
  const [wrap, setWrap] = useState(false)
  const [follow, setFollow] = useState(true)
  const [filter, setFilter] = useState("")
  const bottom = useRef<HTMLDivElement>(null)

  const query = useMemo(
    () => ({ container: container || undefined, tailLines, previous, timestamps }),
    [container, tailLines, previous, timestamps]
  )
  const { data, isLoading, error, isFetching, refetch } = useGetPodLogs(
    workspaceId,
    clusterId,
    pod.meta.namespace ?? undefined,
    pod.meta.name,
    query,
    follow && !previous
  )

  const lines = useMemo(() => {
    const all = stripAnsi(data?.text ?? "").split("\n")
    if (all.at(-1) === "") all.pop()
    const needle = filter.trim().toLowerCase()
    return needle ? all.filter((line) => line.toLowerCase().includes(needle)) : all
  }, [data, filter])

  useEffect(() => {
    if (follow) bottom.current?.scrollIntoView({ block: "end" })
  }, [lines, follow])

  const download = () => {
    const blob = new Blob([stripAnsi(data?.text ?? "")], { type: "text/plain" })
    const url = URL.createObjectURL(blob)
    const link = document.createElement("a")
    link.href = url
    link.download = `${pod.meta.name}${container ? `-${container}` : ""}.log`
    link.click()
    URL.revokeObjectURL(url)
  }

  const containers = pod.containers.map((name) => ({ value: name, label: name }))
  const tails = TAIL_CHOICES.map((n) => ({ value: String(n), label: `Last ${n} lines` }))

  return (
    <>
      <SheetHeader className="border-b">
        <SheetTitle className="font-mono text-sm">
          Logs: {pod.meta.namespace}/{pod.meta.name}
        </SheetTitle>
        <SheetDescription>
          {previous
            ? "The previous (crashed) container's log."
            : follow
              ? "Refreshed every 5 seconds."
              : "Paused."}{" "}
          Shown only; TimeOps does not store logs.
        </SheetDescription>
      </SheetHeader>

      <div className="flex flex-wrap items-center gap-2 border-b px-4 py-2 text-xs">
        {containers.length > 1 && (
          <Select items={containers} value={container} onValueChange={(v) => v && setContainer(v)}>
            <SelectTrigger size="sm" className="w-40 font-mono text-xs" aria-label="Container">
              <SelectValue />
            </SelectTrigger>
            <SelectContent>
              {containers.map((c) => (
                <SelectItem key={c.value} value={c.value} className="font-mono text-xs">
                  {c.label}
                </SelectItem>
              ))}
            </SelectContent>
          </Select>
        )}
        <Select
          items={tails}
          value={String(tailLines)}
          onValueChange={(v) => v && setTailLines(Number(v))}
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
            className="h-7 pl-8 text-xs"
            aria-label="Filter lines"
          />
        </div>
        <span className="font-mono text-muted-foreground">{lines.length} lines</span>
        <div className="ml-auto flex items-center gap-1">
          <Toggle
            on={previous}
            onClick={() => setPrevious(!previous)}
            title="Log of the previous container (after a restart)"
          >
            Previous
          </Toggle>
          <Toggle
            on={timestamps}
            onClick={() => setTimestamps(!timestamps)}
            title="Prefix each line with its timestamp"
          >
            Timestamps
          </Toggle>
          <Toggle on={wrap} onClick={() => setWrap(!wrap)} title="Wrap long lines">
            Wrap
          </Toggle>
          <Button
            variant="outline"
            size="sm"
            onClick={() => setFollow(!follow)}
            aria-pressed={follow}
            disabled={previous}
            className={cn(follow && !previous && "border-success/30 bg-success/10 text-success")}
          >
            <Icon name={follow ? "pause" : "play"} data-icon="inline-start" />
            {follow ? "Live" : "Paused"}
          </Button>
          <IconButton
            icon="refresh"
            label="Refresh now"
            variant="outline"
            spin={isFetching}
            onClick={() => void refetch()}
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

      <div className="min-h-0 flex-1 overflow-auto bg-muted/30 p-3">
        {isLoading || (error && !data) ? (
          <QueryState isLoading={isLoading} error={error} />
        ) : lines.length === 0 ? (
          <p className="text-xs text-muted-foreground">
            {filter ? "No line matches the filter." : "The log is empty."}
          </p>
        ) : (
          <pre
            className={cn(
              "font-mono text-[11px] leading-relaxed text-foreground",
              wrap ? "break-all whitespace-pre-wrap" : "whitespace-pre"
            )}
          >
            {lines.join("\n")}
          </pre>
        )}
        <div ref={bottom} />
      </div>
    </>
  )
}

function Toggle({
  on,
  onClick,
  title,
  children,
}: {
  on: boolean
  onClick: () => void
  title: string
  children: React.ReactNode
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
