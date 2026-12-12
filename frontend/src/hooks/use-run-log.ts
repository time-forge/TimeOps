import { useEffect, useRef, useState } from "react"
import { HubConnectionState } from "@microsoft/signalr"
import { useQueryClient } from "@tanstack/react-query"

import type { RunLogLine, RunStep } from "@/@types/models"
import { APP_QUERY_KEYS } from "@/hooks/api/use-app"
import { BUILD_QUERY_KEYS } from "@/hooks/api/use-build"
import { DOCKER_QUERY_KEYS } from "@/hooks/api/use-docker"
import { RUN_QUERY_KEYS } from "@/hooks/api/use-run"
import { createHubConnection } from "@/lib/signalr"
import { appRunService } from "@/services/api/app-service"
import { buildService } from "@/services/api/build-service"
import { dockerAppRunService } from "@/services/api/docker-service"
import { runService } from "@/services/api/run-service"

const HUB = "/hubs/runs"
const EVENTS = { log: "RunLog", step: "RunStep" } as const

/** Provisioning runs and application runs share the hub, line and step events; status and REST differ. */
export type RunKind = "provisioning" | "application" | "docker" | "build"

const KINDS = {
  provisioning: {
    subscribe: "Subscribe",
    status: "RunStatus",
    getLogs: runService.getLogs,
    detailKey: RUN_QUERY_KEYS.UseGetRunById,
    listKey: RUN_QUERY_KEYS.UseGetRunList,
    alsoInvalidate: [],
  },
  application: {
    subscribe: "SubscribeApp",
    status: "AppRunStatus",
    getLogs: appRunService.getLogs,
    detailKey: APP_QUERY_KEYS.UseGetAppRunById,
    listKey: APP_QUERY_KEYS.UseGetAppRunList,
    // The application's revision and inventory change when a run ends.
    alsoInvalidate: [["UseGetAppById"], ["UseGetAppList"]],
  },
  docker: {
    subscribe: "SubscribeDocker",
    status: "DockerAppRunStatus",
    getLogs: dockerAppRunService.getLogs,
    detailKey: DOCKER_QUERY_KEYS.UseGetDockerAppRunById,
    listKey: DOCKER_QUERY_KEYS.UseGetDockerAppRunList,
    // The application's revision and containers change when a run ends.
    alsoInvalidate: [["UseGetDockerAppById"], ["UseGetDockerAppList"]],
  },
  // Builds have a hub of their own (the feature may move to an application of its own); same line and step events.
  build: {
    hub: "/hubs/builds",
    subscribe: "Subscribe",
    status: "BuildStatus",
    getLogs: buildService.getLogs,
    detailKey: BUILD_QUERY_KEYS.UseGetBuildById,
    listKey: BUILD_QUERY_KEYS.UseGetBuildList,
    alsoInvalidate: [],
  },
} as const

/** The part of a run detail this hook updates (both detail shapes have it). */
type LiveDetail = { run: unknown; steps: RunStep[] }

/**
 * A run's log, every line exactly once and in order:
 * 1. live: connect, listen, `Subscribe` (returns lines not stored yet), then load stored lines over REST — subscribing
 *    first leaves no gap between what REST returned and what the hub sends;
 * 2. lines are kept by `seq` (a set, sorted), so duplicates and out-of-order arrivals are harmless;
 * 3. after subscribing (and on reconnect) the run itself is reloaded too, so steps/status that changed before the
 *    subscription are not missed; when the run ends, the lines stay (only a REST top-up runs).
 * Step and status events update the run's query cache.
 */
export function useRunLog(
  workspaceId: string | undefined,
  runId: string,
  live: boolean,
  kind: RunKind = "provisioning"
) {
  const queryClient = useQueryClient()
  const store = useRef<{ runId: string; bySeq: Map<number, RunLogLine> }>({
    runId,
    bySeq: new Map(),
  })
  const [state, setState] = useState<{ runId: string; lines: RunLogLine[] }>({ runId, lines: [] })

  useEffect(() => {
    if (!workspaceId) return
    if (store.current.runId !== runId) store.current = { runId, bySeq: new Map() }
    const bySeq = store.current.bySeq
    let disposed = false

    const merge = (incoming: RunLogLine[]) => {
      // A disposed effect must not touch the shared store: it could not render the lines, and the next effect
      // (same run) would then see them as already known and never render them either.
      if (disposed) return
      let added = false
      for (const line of incoming) {
        if (!bySeq.has(line.seq)) {
          bySeq.set(line.seq, line)
          added = true
        }
      }
      if (!added) return
      const lines = [...bySeq.values()].sort((a, b) => a.seq - b.seq)
      setState({ runId, lines })
    }
    const config = KINDS[kind]
    const loadStored = async () => merge(await config.getLogs(workspaceId, runId, 0))

    if (!live) {
      loadStored().catch(() => undefined)
      return () => {
        disposed = true
      }
    }

    const detailKey = config.detailKey(workspaceId, runId)
    const hub = createHubConnection("hub" in config ? config.hub : HUB)
    hub.on(EVENTS.log, (id: string, line: RunLogLine) => id === runId && merge([line]))
    hub.on(EVENTS.step, (id: string, step: RunStep) => {
      if (id !== runId) return
      queryClient.setQueryData<LiveDetail>(detailKey, (detail) =>
        detail
          ? {
              ...detail,
              steps: [...detail.steps.filter((s) => s.id !== step.id), step].sort(
                (a, b) => a.sequence - b.sequence
              ),
            }
          : detail
      )
    })
    hub.on(config.status, (id: string, run: { status: string }) => {
      if (id !== runId) return
      queryClient.setQueryData<LiveDetail>(detailKey, (detail) =>
        detail ? { ...detail, run } : detail
      )
      void queryClient.invalidateQueries({ queryKey: config.listKey(workspaceId) })
      // Results written when the run ends (application objects, revision, inventory) come with a refetch.
      if (run.status !== "queued" && run.status !== "running") {
        void queryClient.invalidateQueries({ queryKey: detailKey })
        for (const key of config.alsoInvalidate)
          void queryClient.invalidateQueries({ queryKey: key })
      }
    })

    let subscribing: Promise<void> | null = null
    const subscribe = () => {
      subscribing ??= (async () => {
        try {
          merge(await hub.invoke<RunLogLine[]>(config.subscribe, workspaceId, runId, 0))
          await loadStored()
          // Persisted state too: steps/status that changed before we subscribed (a fast run may already be done).
          await queryClient.invalidateQueries({ queryKey: detailKey })
        } finally {
          subscribing = null
        }
      })()
      return subscribing
    }
    hub.onreconnected(() => void subscribe().catch(() => undefined))
    // Automatic reconnect gave up: at least show what was stored.
    hub.onclose(() => void (!disposed && loadStored().catch(() => undefined)))

    hub
      .start()
      .then(() => (disposed ? undefined : subscribe()))
      .catch(() => loadStored().catch(() => undefined))

    return () => {
      disposed = true
      if (hub.state !== HubConnectionState.Disconnected) void hub.stop().catch(() => undefined)
    }
  }, [workspaceId, runId, live, kind, queryClient])

  return state.runId === runId ? state.lines : []
}
