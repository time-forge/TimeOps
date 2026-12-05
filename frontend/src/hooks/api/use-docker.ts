import { keepPreviousData, useMutation, useQuery, useQueryClient } from "@tanstack/react-query"

import type {
  CreateDockerAppRequest,
  CreateDockerHostRequest,
  DockerAppListQuery,
  DockerAppRunListQuery,
  StartDockerAppRunRequest,
  UpdateDockerAppRequest,
} from "@/@types/models"
import { isActive } from "@/hooks/api/use-run"
import type { ActionOptions } from "@/lib/action"
import {
  dockerAppRunService,
  dockerAppService,
  dockerHostService,
  dockerTemplateService,
} from "@/services/api/docker-service"

export const DOCKER_QUERY_KEYS = {
  UseGetDockerHostList: (workspaceId?: string) => ["UseGetDockerHostList", workspaceId],
  UseGetDockerTemplateList: (workspaceId?: string) => ["UseGetDockerTemplateList", workspaceId],
  UseGetDockerAppList: (workspaceId?: string, query?: DockerAppListQuery) =>
    query ? ["UseGetDockerAppList", workspaceId, query] : ["UseGetDockerAppList", workspaceId],
  UseGetDockerAppById: (workspaceId?: string, appId?: string) => [
    "UseGetDockerAppById",
    workspaceId,
    appId,
  ],
  UseGetDockerAppRunList: (workspaceId?: string, query?: DockerAppRunListQuery) =>
    query
      ? ["UseGetDockerAppRunList", workspaceId, query]
      : ["UseGetDockerAppRunList", workspaceId],
  UseGetDockerAppRunById: (workspaceId?: string, runId?: string) => [
    "UseGetDockerAppRunById",
    workspaceId,
    runId,
  ],
}

const ACTIVE_POLL_MS = 3000

export const useGetDockerHostList = (workspaceId?: string) =>
  useQuery({
    queryKey: DOCKER_QUERY_KEYS.UseGetDockerHostList(workspaceId),
    queryFn: () => dockerHostService.getList(workspaceId!),
    enabled: Boolean(workspaceId),
  })

const useInvalidateHosts = () => {
  const queryClient = useQueryClient()
  return () =>
    Promise.all([
      queryClient.invalidateQueries({ queryKey: ["UseGetDockerHostList"] }),
      queryClient.invalidateQueries({ queryKey: ["UseGetServerList"] }),
    ])
}

export const useCreateDockerHost = (workspaceId?: string, options?: ActionOptions) => {
  const invalidate = useInvalidateHosts()
  return useMutation({
    mutationFn: (request: CreateDockerHostRequest) =>
      dockerHostService.create(workspaceId!, request),
    onSuccess: invalidate,
    meta: options?.meta,
  })
}

export const useCheckDockerHost = (workspaceId?: string, options?: ActionOptions) => {
  const invalidate = useInvalidateHosts()
  return useMutation({
    mutationFn: (hostId: string) => dockerHostService.check(workspaceId!, hostId),
    onSuccess: invalidate,
    meta: options?.meta,
  })
}

export const useDeleteDockerHost = (workspaceId?: string, options?: ActionOptions) => {
  const invalidate = useInvalidateHosts()
  return useMutation({
    mutationFn: (hostId: string) => dockerHostService.remove(workspaceId!, hostId),
    onSuccess: invalidate,
    meta: options?.meta,
  })
}

export const useGetDockerAppList = (workspaceId: string | undefined, query: DockerAppListQuery) =>
  useQuery({
    queryKey: DOCKER_QUERY_KEYS.UseGetDockerAppList(workspaceId, query),
    queryFn: () => dockerAppService.getList(workspaceId!, query),
    enabled: Boolean(workspaceId),
    placeholderData: keepPreviousData,
  })

export const useGetDockerAppById = (workspaceId?: string, appId?: string) =>
  useQuery({
    queryKey: DOCKER_QUERY_KEYS.UseGetDockerAppById(workspaceId, appId),
    queryFn: () => dockerAppService.getById(workspaceId!, appId!),
    enabled: Boolean(workspaceId && appId),
    retry: false,
  })

const useInvalidateApps = () => {
  const queryClient = useQueryClient()
  return () =>
    Promise.all([
      queryClient.invalidateQueries({ queryKey: ["UseGetDockerAppList"] }),
      queryClient.invalidateQueries({ queryKey: ["UseGetDockerAppById"] }),
      queryClient.invalidateQueries({ queryKey: ["UseGetDockerHostList"] }),
    ])
}

export const useCreateDockerApp = (workspaceId?: string, options?: ActionOptions) => {
  const invalidate = useInvalidateApps()
  return useMutation({
    mutationFn: (request: CreateDockerAppRequest) => dockerAppService.create(workspaceId!, request),
    onSuccess: invalidate,
    meta: options?.meta,
  })
}

export const useUpdateDockerApp = (workspaceId?: string, options?: ActionOptions) => {
  const invalidate = useInvalidateApps()
  return useMutation({
    mutationFn: ({ appId, request }: { appId: string; request: UpdateDockerAppRequest }) =>
      dockerAppService.update(workspaceId!, appId, request),
    onSuccess: invalidate,
    meta: options?.meta,
  })
}

export const useRefreshDockerApp = (workspaceId?: string, options?: ActionOptions) => {
  const invalidate = useInvalidateApps()
  return useMutation({
    mutationFn: (appId: string) => dockerAppService.refresh(workspaceId!, appId),
    onSuccess: invalidate,
    meta: options?.meta,
  })
}

/** Reveals a stored template secret input; the value is never put in the query cache. */
export const useRevealDockerTemplateValue = (workspaceId?: string, options?: ActionOptions) =>
  useMutation({
    mutationFn: ({ appId, input }: { appId: string; input: string }) =>
      dockerAppService.revealTemplateValue(workspaceId!, appId, input),
    meta: options?.meta,
  })

export const useDeleteDockerApp = (workspaceId?: string, options?: ActionOptions) => {
  const invalidate = useInvalidateApps()
  return useMutation({
    mutationFn: ({ appId, forget }: { appId: string; forget: boolean }) =>
      dockerAppService.remove(workspaceId!, appId, forget),
    onSuccess: invalidate,
    meta: options?.meta,
  })
}

/** Runs of one Docker application or of all (newest first); polls while one on the page is active. */
export const useGetDockerAppRunList = (
  workspaceId: string | undefined,
  query: DockerAppRunListQuery
) =>
  useQuery({
    queryKey: DOCKER_QUERY_KEYS.UseGetDockerAppRunList(workspaceId, query),
    queryFn: () => dockerAppRunService.getList(workspaceId!, query),
    enabled: Boolean(workspaceId),
    placeholderData: keepPreviousData,
    refetchInterval: (q) => (q.state.data?.items.some(isActive) ? ACTIVE_POLL_MS : false),
  })

export const useGetDockerAppRunById = (workspaceId?: string, runId?: string) =>
  useQuery({
    queryKey: DOCKER_QUERY_KEYS.UseGetDockerAppRunById(workspaceId, runId),
    queryFn: () => dockerAppRunService.getById(workspaceId!, runId!),
    enabled: Boolean(workspaceId && runId),
    retry: false,
  })

export const useStartDockerAppRun = (workspaceId?: string, options?: ActionOptions) => {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: ({ appId, request }: { appId: string; request: StartDockerAppRunRequest }) =>
      dockerAppRunService.start(workspaceId!, appId, request),
    onSuccess: () =>
      Promise.all([
        queryClient.invalidateQueries({ queryKey: ["UseGetDockerAppRunList"] }),
        queryClient.invalidateQueries({ queryKey: ["UseGetDockerAppById"] }),
      ]),
    meta: options?.meta,
  })
}

export const useCancelDockerAppRun = (workspaceId?: string, options?: ActionOptions) => {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: (runId: string) => dockerAppRunService.cancel(workspaceId!, runId),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["UseGetDockerAppRunList"] }),
    meta: options?.meta,
  })
}

/** Built-in templates; they change only with a TimeOps release. */
export const useGetDockerTemplateList = (workspaceId?: string) =>
  useQuery({
    queryKey: DOCKER_QUERY_KEYS.UseGetDockerTemplateList(workspaceId),
    queryFn: () => dockerTemplateService.getList(workspaceId!),
    enabled: Boolean(workspaceId),
    staleTime: Infinity,
  })
