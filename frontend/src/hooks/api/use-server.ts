import { keepPreviousData, useMutation, useQuery, useQueryClient } from "@tanstack/react-query"

import type {
  CreateServerRequest,
  ServerListQuery,
  TestConnectionRequest,
  UpdateServerRequest,
} from "@/@types/models"
import { CREDENTIAL_QUERY_KEYS } from "@/hooks/api/use-credential"
import { useMetricsRefreshMs } from "@/hooks/api/use-settings"
import { serverService } from "@/services/api/server-service"
import type { ActionOptions } from "@/lib/action"

export const SERVER_QUERY_KEYS = {
  UseGetServerList: (workspaceId?: string, query?: ServerListQuery) =>
    query ? ["UseGetServerList", workspaceId, query] : ["UseGetServerList", workspaceId],
  UseGetServerById: (workspaceId?: string, serverId?: string) => [
    "UseGetServerById",
    workspaceId,
    serverId,
  ],
  All: ["UseGetServerList"],
  AllDetails: ["UseGetServerById"],
}

/**
 * One page of servers (searched, filtered and sorted by the Api). Polls at the Api's sampling interval and keeps
 * showing the last data while refetching or loading another page.
 */
export const useGetServerList = (workspaceId: string | undefined, query: ServerListQuery) => {
  const refetchInterval = useMetricsRefreshMs()
  return useQuery({
    queryKey: SERVER_QUERY_KEYS.UseGetServerList(workspaceId, query),
    queryFn: () => serverService.getList(workspaceId!, query),
    enabled: Boolean(workspaceId),
    refetchInterval,
    placeholderData: keepPreviousData,
  })
}

/** The workspace's "TimeOps key" (created by the Api on first request); it never changes on its own. */
export const useGetWorkspaceSshKey = (workspaceId?: string) =>
  useQuery({
    queryKey: ["UseGetWorkspaceSshKey", workspaceId],
    queryFn: () => serverService.getSshKey(workspaceId!),
    enabled: Boolean(workspaceId),
    staleTime: Infinity,
  })

export const useGetServerById = (workspaceId?: string, serverId?: string) => {
  const refetchInterval = useMetricsRefreshMs()
  return useQuery({
    queryKey: SERVER_QUERY_KEYS.UseGetServerById(workspaceId, serverId),
    queryFn: () => serverService.getById(workspaceId!, serverId!),
    enabled: Boolean(workspaceId && serverId),
    refetchInterval,
    placeholderData: keepPreviousData,
    retry: false,
  })
}

function useInvalidateServers() {
  const queryClient = useQueryClient()
  return () =>
    Promise.all([
      queryClient.invalidateQueries({ queryKey: SERVER_QUERY_KEYS.All }),
      queryClient.invalidateQueries({ queryKey: SERVER_QUERY_KEYS.AllDetails }),
      // "Used by" of the credential library changes with the servers.
      queryClient.invalidateQueries({ queryKey: CREDENTIAL_QUERY_KEYS.All }),
    ])
}

// The dialog shows these errors itself (fields + alert), so the global toast is skipped.
export const useTestConnection = (workspaceId?: string, options?: ActionOptions) =>
  useMutation({
    mutationFn: (request: TestConnectionRequest) =>
      serverService.testConnection(workspaceId!, request),
    meta: options?.meta,
  })

export const useCreateServer = (workspaceId?: string, options?: ActionOptions) => {
  const invalidate = useInvalidateServers()
  return useMutation({
    mutationFn: (request: CreateServerRequest) => serverService.create(workspaceId!, request),
    onSuccess: invalidate,
    meta: options?.meta,
  })
}

export const useUpdateServer = (workspaceId?: string, options?: ActionOptions) => {
  const invalidate = useInvalidateServers()
  return useMutation({
    mutationFn: ({ serverId, request }: { serverId: string; request: UpdateServerRequest }) =>
      serverService.update(workspaceId!, serverId, request),
    onSuccess: invalidate,
    meta: options?.meta,
  })
}

export const useDeleteServer = (workspaceId?: string, options?: ActionOptions) => {
  const queryClient = useQueryClient()
  return useMutation({
    meta: options?.meta,
    mutationFn: (serverId: string) => serverService.remove(workspaceId!, serverId),
    // Only the list: refetching the deleted server's detail would 404 (its cache is garbage-collected).
    onSuccess: () =>
      Promise.all([
        queryClient.invalidateQueries({ queryKey: SERVER_QUERY_KEYS.All }),
        queryClient.invalidateQueries({ queryKey: CREDENTIAL_QUERY_KEYS.All }),
      ]),
  })
}

export const useDeleteServers = (workspaceId?: string, options?: ActionOptions) => {
  const queryClient = useQueryClient()
  return useMutation({
    meta: options?.meta,
    mutationFn: (ids: string[]) => serverService.removeMany(workspaceId!, { ids }),
    onSuccess: () =>
      Promise.all([
        queryClient.invalidateQueries({ queryKey: SERVER_QUERY_KEYS.All }),
        queryClient.invalidateQueries({ queryKey: CREDENTIAL_QUERY_KEYS.All }),
      ]),
  })
}
