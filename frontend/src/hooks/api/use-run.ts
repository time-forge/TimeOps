import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query"

import type { Run, StartRunRequest } from "@/@types/models"
import { runService } from "@/services/api/run-service"

export const RUN_QUERY_KEYS = {
  UseGetRunList: (workspaceId?: string) => ["UseGetRunList", workspaceId],
  UseGetRunById: (workspaceId?: string, runId?: string) => ["UseGetRunById", workspaceId, runId],
  UseGetProfiles: () => ["UseGetProfiles"],
}

const ACTIVE_POLL_MS = 3000
export const isActive = (run: Pick<Run, "status">) =>
  run.status === "queued" || run.status === "running"

export const useGetProfiles = () =>
  useQuery({
    queryKey: RUN_QUERY_KEYS.UseGetProfiles(),
    queryFn: runService.getProfiles,
    staleTime: Infinity,
  })

/** Polls while a run is active (the run page itself follows SignalR). */
export const useGetRunList = (workspaceId?: string) =>
  useQuery({
    queryKey: RUN_QUERY_KEYS.UseGetRunList(workspaceId),
    queryFn: () => runService.getList(workspaceId!),
    enabled: Boolean(workspaceId),
    refetchInterval: (query) => (query.state.data?.some(isActive) ? ACTIVE_POLL_MS : false),
  })

export const useGetRunById = (workspaceId?: string, runId?: string) =>
  useQuery({
    queryKey: RUN_QUERY_KEYS.UseGetRunById(workspaceId, runId),
    queryFn: () => runService.getById(workspaceId!, runId!),
    enabled: Boolean(workspaceId && runId),
    retry: false,
  })

export const useStartRun = (workspaceId?: string) => {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: ({ serverId, request }: { serverId: string; request: StartRunRequest }) =>
      runService.start(workspaceId!, serverId, request),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["UseGetRunList"] }),
    meta: { skipErrorToast: true },
  })
}

export const useCancelRun = (workspaceId?: string) => {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: (runId: string) => runService.cancel(workspaceId!, runId),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["UseGetRunList"] }),
  })
}
