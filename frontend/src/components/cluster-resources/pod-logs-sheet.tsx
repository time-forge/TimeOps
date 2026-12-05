import { useMemo, useState } from "react"

import type { PodSummary } from "@/@types/models"
import { LogToggle, LogViewer } from "@/components/logs/log-viewer"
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
import { DEFAULT_LOG_TAIL } from "@/lib/logs"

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
  const [tailLines, setTailLines] = useState<number>(DEFAULT_LOG_TAIL)
  const [previous, setPrevious] = useState(false)
  const [timestamps, setTimestamps] = useState(false)
  const [follow, setFollow] = useState(true)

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

  const containers = pod.containers.map((name) => ({ value: name, label: name }))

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

      <LogViewer
        text={data?.text}
        isLoading={isLoading}
        error={error}
        isFetching={isFetching}
        onRefresh={() => void refetch()}
        live={follow}
        onLiveChange={setFollow}
        liveDisabled={previous}
        tailLines={tailLines}
        onTailLinesChange={setTailLines}
        timestamps={timestamps}
        onTimestampsChange={setTimestamps}
        fileName={`${pod.meta.name}${container ? `-${container}` : ""}`}
        leading={
          containers.length > 1 && (
            <Select
              items={containers}
              value={container}
              onValueChange={(v) => v && setContainer(v)}
            >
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
          )
        }
        trailing={
          <LogToggle
            on={previous}
            onClick={() => setPrevious(!previous)}
            title="Log of the previous container (after a restart)"
          >
            Previous
          </LogToggle>
        }
      />
    </>
  )
}
