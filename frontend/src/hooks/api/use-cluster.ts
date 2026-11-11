import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query"

import type {
  CreateClusterFromServerRequest,
  ImportClusterRequest,
  ReplaceKubeconfigRequest,
} from "@/@types/models"
import type { ActionOptions } from "@/lib/action"
import { clusterService } from "@/services/api/cluster-service"

export const CLUSTER_QUERY_KEYS = {
  UseGetClusterList: (workspaceId?: string) => ["UseGetClusterList", workspaceId],
  UseGetClusterById: (workspaceId?: string, clusterId?: string) => [
    "UseGetClusterById",
    workspaceId,
    clusterId,
  ],
}

export const useGetClusterList = (workspaceId?: string) =>
  useQuery({
    queryKey: CLUSTER_QUERY_KEYS.UseGetClusterList(workspaceId),
    queryFn: () => clusterService.getList(workspaceId!),
    enabled: Boolean(workspaceId),
  })

export const useGetClusterById = (workspaceId?: string, clusterId?: string) =>
  useQuery({
    queryKey: CLUSTER_QUERY_KEYS.UseGetClusterById(workspaceId, clusterId),
    queryFn: () => clusterService.getById(workspaceId!, clusterId!),
    enabled: Boolean(workspaceId && clusterId),
    retry: false,
  })

const useInvalidateClusters = () => {
  const queryClient = useQueryClient()
  return () =>
    Promise.all([
      queryClient.invalidateQueries({ queryKey: ["UseGetClusterList"] }),
      queryClient.invalidateQueries({ queryKey: ["UseGetClusterById"] }),
    ])
}

export const useCreateClusterFromServer = (workspaceId?: string, options?: ActionOptions) => {
  const invalidate = useInvalidateClusters()
  return useMutation({
    mutationFn: (request: CreateClusterFromServerRequest) =>
      clusterService.createFromServer(workspaceId!, request),
    onSuccess: invalidate,
    meta: options?.meta,
  })
}

export const useImportCluster = (workspaceId?: string, options?: ActionOptions) => {
  const invalidate = useInvalidateClusters()
  return useMutation({
    mutationFn: (request: ImportClusterRequest) =>
      clusterService.importKubeconfig(workspaceId!, request),
    onSuccess: invalidate,
    meta: options?.meta,
  })
}

export const useReplaceKubeconfig = (workspaceId?: string, options?: ActionOptions) => {
  const invalidate = useInvalidateClusters()
  return useMutation({
    mutationFn: ({
      clusterId,
      request,
    }: {
      clusterId: string
      request: ReplaceKubeconfigRequest
    }) => clusterService.replaceKubeconfig(workspaceId!, clusterId, request),
    onSuccess: invalidate,
    meta: options?.meta,
  })
}

export const useTestCluster = (workspaceId?: string, options?: ActionOptions) => {
  const invalidate = useInvalidateClusters()
  return useMutation({
    meta: options?.meta,
    mutationFn: (clusterId: string) => clusterService.test(workspaceId!, clusterId),
    // A failed test is recorded on the cluster too: refresh either way.
    onSettled: invalidate,
  })
}

export const useRefreshClusterCredentials = (workspaceId?: string, options?: ActionOptions) => {
  const invalidate = useInvalidateClusters()
  return useMutation({
    meta: options?.meta,
    mutationFn: (clusterId: string) => clusterService.refreshCredentials(workspaceId!, clusterId),
    // A failed refresh is recorded on the cluster too: refresh either way.
    onSettled: invalidate,
  })
}

export const useDeleteCluster = (workspaceId?: string, options?: ActionOptions) => {
  const invalidate = useInvalidateClusters()
  return useMutation({
    meta: options?.meta,
    mutationFn: (clusterId: string) => clusterService.remove(workspaceId!, clusterId),
    onSuccess: invalidate,
  })
}
