import { useMemo, useState, type ReactNode } from "react"

import { LogViewer } from "@/components/logs/log-viewer"
import { useGetDockerContainerLogs } from "@/hooks/api/use-docker"
import { useWorkspaceId } from "@/hooks/use-workspace-id"
import { DEFAULT_LOG_TAIL } from "@/lib/logs"

/**
 * A container's log on a Docker host (any container, by name or id): the shared `LogViewer` over the host-level logs
 * endpoint. Reads the last lines over SSH and, while Live, again every 10 seconds. Shown only: never stored. The caller
 * gives it a height (it fills its parent) and may add controls before the common ones (`leading`).
 */
export function DockerContainerLogs({
  dockerHostId,
  container,
  running,
  leading,
}: {
  dockerHostId: string
  container: string
  /** Live only makes sense for a running container. */
  running: boolean
  leading?: ReactNode
}) {
  const workspaceId = useWorkspaceId()
  const [tailLines, setTailLines] = useState<number>(DEFAULT_LOG_TAIL)
  const [timestamps, setTimestamps] = useState(false)
  const [live, setLive] = useState(true)
  const query = useMemo(() => ({ tailLines, timestamps }), [tailLines, timestamps])
  const { data, isLoading, error, isFetching, refetch } = useGetDockerContainerLogs(
    workspaceId,
    dockerHostId,
    container,
    query,
    live && running
  )

  return (
    <LogViewer
      text={data?.text}
      isLoading={isLoading}
      error={error}
      isFetching={isFetching}
      onRefresh={() => void refetch()}
      live={live}
      onLiveChange={setLive}
      liveDisabled={!running}
      tailLines={tailLines}
      onTailLinesChange={setTailLines}
      timestamps={timestamps}
      onTimestampsChange={setTimestamps}
      fileName={container}
      truncated={data?.truncated}
      leading={leading}
    />
  )
}
