import { keepPreviousData, useMutation, useQuery, useQueryClient } from "@tanstack/react-query"

import type { BuildListQuery, StartBuildRequest } from "@/@types/models"
import type { ActionOptions } from "@/lib/action"
import { isActive } from "@/hooks/api/use-run"
import { buildService } from "@/services/api/build-service"

export const BUILD_QUERY_KEYS = {
  /** Without a query: the prefix of every page and filter of the workspace (for invalidation). */
  UseGetBuildList: (workspaceId?: string, query?: BuildListQuery) =>
    query ? ["UseGetBuildList", workspaceId, query] : ["UseGetBuildList", workspaceId],
  UseGetBuildById: (workspaceId?: string, runId?: string) => [
    "UseGetBuildById",
    workspaceId,
    runId,
  ],
  UseGetBuildOptions: (workspaceId?: string) => ["UseGetBuildOptions", workspaceId],
}

const ACTIVE_POLL_MS = 3000

/** One page of builds (newest first). Polls while a build on the page is active; the build page follows SignalR. */
export const useGetBuildList = (workspaceId: string | undefined, query: BuildListQuery) =>
  useQuery({
    queryKey: BUILD_QUERY_KEYS.UseGetBuildList(workspaceId, query),
    queryFn: () => buildService.getList(workspaceId!, query),
    enabled: Boolean(workspaceId),
    placeholderData: keepPreviousData,
    refetchInterval: (q) => (q.state.data?.items.some(isActive) ? ACTIVE_POLL_MS : false),
  })

export const useGetBuildById = (workspaceId?: string, runId?: string) =>
  useQuery({
    queryKey: BUILD_QUERY_KEYS.UseGetBuildById(workspaceId, runId),
    queryFn: () => buildService.getById(workspaceId!, runId!),
    enabled: Boolean(workspaceId && runId),
    retry: false,
  })

export const useGetBuildOptions = (workspaceId?: string) =>
  useQuery({
    queryKey: BUILD_QUERY_KEYS.UseGetBuildOptions(workspaceId),
    queryFn: () => buildService.getOptions(workspaceId!),
    enabled: Boolean(workspaceId),
  })

export const useStartBuild = (workspaceId?: string, options?: ActionOptions) => {
  const queryClient = useQueryClient()
  return useMutation({
    meta: options?.meta,
    mutationFn: (request: StartBuildRequest) => buildService.start(workspaceId!, request),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["UseGetBuildList"] }),
  })
}

export const useRebuild = (workspaceId?: string, options?: ActionOptions) => {
  const queryClient = useQueryClient()
  return useMutation({
    meta: options?.meta,
    mutationFn: (runId: string) => buildService.rebuild(workspaceId!, runId),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["UseGetBuildList"] }),
  })
}

export const useCancelBuild = (workspaceId?: string, options?: ActionOptions) => {
  const queryClient = useQueryClient()
  return useMutation({
    meta: options?.meta,
    mutationFn: (runId: string) => buildService.cancel(workspaceId!, runId),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["UseGetBuildList"] }),
  })
}
