import { useEffect } from "react"
import { HubConnectionState } from "@microsoft/signalr"
import { useQueryClient } from "@tanstack/react-query"

import type { PipelineRun, PipelineRunDetail, PipelineRunStep } from "@/@types/models"
import { PIPELINE_QUERY_KEYS } from "@/hooks/api/use-pipeline"
import { createHubConnection } from "@/lib/signalr"

const HUB = "/hubs/pipelines"
const EVENTS = { status: "PipelineRunStatus", step: "PipelineRunStep" } as const

/**
 * Keeps a running pipeline run's query cache up to date: listen, then `Subscribe`, which returns the run as it is now (also
 * after a reconnect), so a change in between is not missed. The log of a step's build comes from `useRunLog`.
 */
export function usePipelineRunLive(workspaceId: string | undefined, runId: string, live: boolean) {
  const queryClient = useQueryClient()

  useEffect(() => {
    if (!workspaceId || !live) return
    let disposed = false
    const key = PIPELINE_QUERY_KEYS.UseGetPipelineRunById(workspaceId, runId)
    const reload = () => queryClient.invalidateQueries({ queryKey: key })
    const hub = createHubConnection(HUB)
    hub.on(EVENTS.status, (id: string, run: PipelineRun) => {
      if (id !== runId) return
      queryClient.setQueryData<PipelineRunDetail>(key, (detail) =>
        detail ? { ...detail, run } : detail
      )
    })
    hub.on(EVENTS.step, (id: string, step: PipelineRunStep) => {
      if (id !== runId) return
      queryClient.setQueryData<PipelineRunDetail>(key, (detail) =>
        detail
          ? { ...detail, steps: detail.steps.map((s) => (s.id === step.id ? step : s)) }
          : detail
      )
    })
    const subscribe = async () => {
      const current = await hub.invoke<PipelineRunDetail>("Subscribe", workspaceId, runId)
      if (!disposed) queryClient.setQueryData(key, current)
    }
    hub.onreconnected(() => void subscribe().catch(() => undefined))
    hub.onclose(() => void (!disposed && reload()))
    hub
      .start()
      .then(() => (disposed ? undefined : subscribe()))
      .catch(() => void (!disposed && reload()))

    return () => {
      disposed = true
      if (hub.state !== HubConnectionState.Disconnected) void hub.stop().catch(() => undefined)
    }
  }, [workspaceId, runId, live, queryClient])
}
