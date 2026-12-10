import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query"

import type { CreateEnvironmentRequest, UpdateEnvironmentRequest } from "@/@types/models"
import type { ActionOptions } from "@/lib/action"
import { environmentService } from "@/services/api/environment-service"

export const ENVIRONMENT_QUERY_KEYS = {
  UseGetEnvironmentList: (workspaceId?: string) => ["UseGetEnvironmentList", workspaceId],
  UseEnvironmentMatch: (workspaceId?: string, clusterId?: string, namespace?: string) => [
    "UseEnvironmentMatch",
    workspaceId,
    clusterId,
    namespace,
  ],
  UseDockerHostEnvironmentMatch: (workspaceId?: string, dockerHostId?: string) => [
    "UseEnvironmentMatch",
    workspaceId,
    "docker-host",
    dockerHostId,
  ],
}

export const useGetEnvironmentList = (workspaceId?: string) =>
  useQuery({
    queryKey: ENVIRONMENT_QUERY_KEYS.UseGetEnvironmentList(workspaceId),
    queryFn: () => environmentService.getList(workspaceId!),
    enabled: Boolean(workspaceId),
  })

/** The rules' answer for a cluster + namespace (form pre-fill); off until both are known. */
export const useEnvironmentMatch = (workspaceId?: string, clusterId?: string, namespace?: string) =>
  useQuery({
    queryKey: ENVIRONMENT_QUERY_KEYS.UseEnvironmentMatch(workspaceId, clusterId, namespace),
    queryFn: () => environmentService.match(workspaceId!, clusterId!, namespace!),
    enabled: Boolean(workspaceId && clusterId && namespace),
  })

/** The rules' answer for a Docker host (Docker app form pre-fill); off until the host is known. */
export const useDockerHostEnvironmentMatch = (workspaceId?: string, dockerHostId?: string) =>
  useQuery({
    queryKey: ENVIRONMENT_QUERY_KEYS.UseDockerHostEnvironmentMatch(workspaceId, dockerHostId),
    queryFn: () => environmentService.matchDockerHost(workspaceId!, dockerHostId!),
    enabled: Boolean(workspaceId && dockerHostId),
  })

/** Applications show their environment's name and colour, and the match depends on the rules. */
const useInvalidateEnvironments = (workspaceId?: string) => {
  const queryClient = useQueryClient()
  return () =>
    Promise.all([
      queryClient.invalidateQueries({
        queryKey: ENVIRONMENT_QUERY_KEYS.UseGetEnvironmentList(workspaceId),
      }),
      queryClient.invalidateQueries({ queryKey: ["UseEnvironmentMatch"] }),
      queryClient.invalidateQueries({ queryKey: ["UseGetAppList"] }),
      queryClient.invalidateQueries({ queryKey: ["UseGetAppById"] }),
      queryClient.invalidateQueries({ queryKey: ["UseGetDockerAppList"] }),
      queryClient.invalidateQueries({ queryKey: ["UseGetDockerAppById"] }),
    ])
}

export const useCreateEnvironment = (workspaceId?: string, options?: ActionOptions) => {
  const invalidate = useInvalidateEnvironments(workspaceId)
  return useMutation({
    mutationFn: (request: CreateEnvironmentRequest) =>
      environmentService.create(workspaceId!, request),
    onSuccess: invalidate,
    meta: options?.meta,
  })
}

export const useUpdateEnvironment = (workspaceId?: string, options?: ActionOptions) => {
  const invalidate = useInvalidateEnvironments(workspaceId)
  return useMutation({
    mutationFn: ({
      environmentId,
      request,
    }: {
      environmentId: string
      request: UpdateEnvironmentRequest
    }) => environmentService.update(workspaceId!, environmentId, request),
    onSuccess: invalidate,
    meta: options?.meta,
  })
}

export const useReorderEnvironments = (workspaceId?: string, options?: ActionOptions) => {
  const invalidate = useInvalidateEnvironments(workspaceId)
  return useMutation({
    mutationFn: (ids: string[]) => environmentService.reorder(workspaceId!, ids),
    onSuccess: invalidate,
    meta: options?.meta,
  })
}

export const useDeleteEnvironment = (workspaceId?: string, options?: ActionOptions) => {
  const invalidate = useInvalidateEnvironments(workspaceId)
  return useMutation({
    mutationFn: (environmentId: string) => environmentService.remove(workspaceId!, environmentId),
    onSuccess: invalidate,
    meta: options?.meta,
  })
}
