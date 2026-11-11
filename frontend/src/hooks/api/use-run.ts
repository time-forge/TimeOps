import { keepPreviousData, useMutation, useQuery, useQueryClient } from "@tanstack/react-query"

import type { Run, RunListQuery, StartRunRequest } from "@/@types/models"
import type { ActionOptions } from "@/lib/action"
import { runService } from "@/services/api/run-service"

export const RUN_QUERY_KEYS = {
  /** Without a query: the prefix of every page and filter of the workspace (for invalidation). */
  UseGetRunList: (workspaceId?: string, query?: RunListQuery) =>
    query ? ["UseGetRunList", workspaceId, query] : ["UseGetRunList", workspaceId],
  UseGetRunById: (workspaceId?: string, runId?: string) => ["UseGetRunById", workspaceId, runId],
}

const ACTIVE_POLL_MS = 3000
export const isActive = (run: Pick<Run, "status">) =>
  run.status === "queued" || run.status === "running"

/**
 * One page of runs (newest first, filtered on the Api). Polls while a run on the page is active (the run page itself
 * follows SignalR); keeps the previous page on screen while the next one loads.
 */
export const useGetRunList = (workspaceId: string | undefined, query: RunListQuery) =>
  useQuery({
    queryKey: RUN_QUERY_KEYS.UseGetRunList(workspaceId, query),
    queryFn: () => runService.getList(workspaceId!, query),
    enabled: Boolean(workspaceId),
    placeholderData: keepPreviousData,
    refetchInterval: (q) => (q.state.data?.items.some(isActive) ? ACTIVE_POLL_MS : false),
  })

export const useGetRunById = (workspaceId?: string, runId?: string) =>
  useQuery({
    queryKey: RUN_QUERY_KEYS.UseGetRunById(workspaceId, runId),
    queryFn: () => runService.getById(workspaceId!, runId!),
    enabled: Boolean(workspaceId && runId),
    retry: false,
  })

export const useStartRun = (workspaceId?: string, options?: ActionOptions) => {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: ({ serverId, request }: { serverId: string; request: StartRunRequest }) =>
      runService.start(workspaceId!, serverId, request),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["UseGetRunList"] }),
    meta: options?.meta,
  })
}

export const useCancelRun = (workspaceId?: string, options?: ActionOptions) => {
  const queryClient = useQueryClient()
  return useMutation({
    meta: options?.meta,
    mutationFn: (runId: string) => runService.cancel(workspaceId!, runId),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["UseGetRunList"] }),
  })
}

export const useDeleteRun = (workspaceId?: string, options?: ActionOptions) => {
  const queryClient = useQueryClient()
  return useMutation({
    meta: options?.meta,
    mutationFn: (runId: string) => runService.remove(workspaceId!, runId),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["UseGetRunList"] }),
  })
}

export const useDeleteRuns = (workspaceId?: string, options?: ActionOptions) => {
  const queryClient = useQueryClient()
  return useMutation({
    meta: options?.meta,
    mutationFn: (ids: string[]) => runService.removeMany(workspaceId!, { ids }),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["UseGetRunList"] }),
  })
}
