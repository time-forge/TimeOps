import { keepPreviousData, useMutation, useQuery, useQueryClient } from "@tanstack/react-query"

import type {
  AppListQuery,
  AppRunListQuery,
  CreateAppRequest,
  StartAppRunRequest,
  UpdateAppRequest,
} from "@/@types/models"
import { isActive } from "@/hooks/api/use-run"
import { appRunService, appService } from "@/services/api/app-service"
import type { ActionOptions } from "@/lib/action"

export const APP_QUERY_KEYS = {
  UseGetAppList: (workspaceId?: string, query?: AppListQuery) =>
    query ? ["UseGetAppList", workspaceId, query] : ["UseGetAppList", workspaceId],
  UseGetAppById: (workspaceId?: string, appId?: string) => ["UseGetAppById", workspaceId, appId],
  UseGetAppResources: (workspaceId?: string, appId?: string) => [
    "UseGetAppResources",
    workspaceId,
    appId,
  ],
  UseGetAppRunList: (workspaceId?: string, query?: AppRunListQuery) =>
    query ? ["UseGetAppRunList", workspaceId, query] : ["UseGetAppRunList", workspaceId],
  UseGetAppRunById: (workspaceId?: string, runId?: string) => [
    "UseGetAppRunById",
    workspaceId,
    runId,
  ],
}

const ACTIVE_POLL_MS = 3000

export const useGetAppList = (workspaceId: string | undefined, query: AppListQuery) =>
  useQuery({
    queryKey: APP_QUERY_KEYS.UseGetAppList(workspaceId, query),
    queryFn: () => appService.getList(workspaceId!, query),
    enabled: Boolean(workspaceId),
    placeholderData: keepPreviousData,
  })

export const useGetAppById = (workspaceId?: string, appId?: string) =>
  useQuery({
    queryKey: APP_QUERY_KEYS.UseGetAppById(workspaceId, appId),
    queryFn: () => appService.getById(workspaceId!, appId!),
    enabled: Boolean(workspaceId && appId),
    retry: false,
  })

/** Poll interval of the live tree (like the cluster pages; paused by the Live toggle). */
const RESOURCES_POLL_MS = 5000

/** The application's live tree; polls while `live` (cluster errors show in the page, never retried in a loop). */
export const useGetAppResources = (workspaceId?: string, appId?: string, live = true) =>
  useQuery({
    queryKey: APP_QUERY_KEYS.UseGetAppResources(workspaceId, appId),
    queryFn: () => appService.getResources(workspaceId!, appId!),
    enabled: Boolean(workspaceId && appId),
    refetchInterval: live ? RESOURCES_POLL_MS : false,
    retry: false,
  })

const useInvalidateApps = () => {
  const queryClient = useQueryClient()
  return () =>
    Promise.all([
      queryClient.invalidateQueries({ queryKey: ["UseGetAppList"] }),
      queryClient.invalidateQueries({ queryKey: ["UseGetAppById"] }),
      queryClient.invalidateQueries({ queryKey: ["UseGetAppResources"] }),
      queryClient.invalidateQueries({ queryKey: ["UseGetClusterById"] }),
      queryClient.invalidateQueries({ queryKey: ["UseGetClusterList"] }),
      // "Attached to" of the groups and "used by" of the secrets follow the application's groups and references.
      queryClient.invalidateQueries({ queryKey: ["UseGetVariableGroupList"] }),
      queryClient.invalidateQueries({ queryKey: ["UseGetSecretList"] }),
    ])
}

export const useCreateApp = (workspaceId?: string, options?: ActionOptions) => {
  const invalidate = useInvalidateApps()
  return useMutation({
    mutationFn: (request: CreateAppRequest) => appService.create(workspaceId!, request),
    onSuccess: invalidate,
    meta: options?.meta,
  })
}

export const useUpdateApp = (workspaceId?: string, options?: ActionOptions) => {
  const invalidate = useInvalidateApps()
  return useMutation({
    mutationFn: ({ appId, request }: { appId: string; request: UpdateAppRequest }) =>
      appService.update(workspaceId!, appId, request),
    onSuccess: invalidate,
    meta: options?.meta,
  })
}

export const useDeleteApp = (workspaceId?: string, options?: ActionOptions) => {
  const invalidate = useInvalidateApps()
  return useMutation({
    meta: options?.meta,
    mutationFn: ({ appId, forget }: { appId: string; forget: boolean }) =>
      appService.remove(workspaceId!, appId, forget),
    onSuccess: invalidate,
  })
}

/** Runs of one application or of all (newest first); polls while one on the page is active. */
export const useGetAppRunList = (workspaceId: string | undefined, query: AppRunListQuery) =>
  useQuery({
    queryKey: APP_QUERY_KEYS.UseGetAppRunList(workspaceId, query),
    queryFn: () => appRunService.getList(workspaceId!, query),
    enabled: Boolean(workspaceId),
    placeholderData: keepPreviousData,
    refetchInterval: (q) => (q.state.data?.items.some(isActive) ? ACTIVE_POLL_MS : false),
  })

export const useGetAppRunById = (workspaceId?: string, runId?: string) =>
  useQuery({
    queryKey: APP_QUERY_KEYS.UseGetAppRunById(workspaceId, runId),
    queryFn: () => appRunService.getById(workspaceId!, runId!),
    enabled: Boolean(workspaceId && runId),
    retry: false,
  })

export const useStartAppRun = (workspaceId?: string, options?: ActionOptions) => {
  const queryClient = useQueryClient()
  return useMutation({
    meta: options?.meta,
    mutationFn: ({ appId, request }: { appId: string; request: StartAppRunRequest }) =>
      appRunService.start(workspaceId!, appId, request),
    onSuccess: () =>
      Promise.all([
        queryClient.invalidateQueries({ queryKey: ["UseGetAppRunList"] }),
        queryClient.invalidateQueries({ queryKey: ["UseGetAppById"] }),
      ]),
  })
}

export const useCancelAppRun = (workspaceId?: string, options?: ActionOptions) => {
  const queryClient = useQueryClient()
  return useMutation({
    meta: options?.meta,
    mutationFn: (runId: string) => appRunService.cancel(workspaceId!, runId),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["UseGetAppRunList"] }),
  })
}
