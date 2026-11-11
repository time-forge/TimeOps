import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query"

import type { PodLogQuery, ResourceKind } from "@/@types/models"
import { clusterResourceService } from "@/services/api/cluster-resource-service"
import { useUiStore } from "@/store/ui"

/** Refetch interval of cluster resource pages while Live is on (tab visible only). */
export const RESOURCE_POLL_MS = 5_000

export const CLUSTER_RESOURCE_QUERY_KEYS = {
  UseGetResourceList: (
    workspaceId?: string,
    clusterId?: string,
    kind?: ResourceKind,
    namespace?: string
  ) => ["UseGetResourceList", workspaceId, clusterId, kind, namespace ?? null],
  UseGetResourceYaml: (
    workspaceId?: string,
    clusterId?: string,
    kind?: ResourceKind,
    name?: string,
    namespace?: string | null
  ) => ["UseGetResourceYaml", workspaceId, clusterId, kind, name, namespace ?? null],
  UseGetPodLogs: (
    workspaceId?: string,
    clusterId?: string,
    namespace?: string,
    pod?: string,
    query?: PodLogQuery
  ) => ["UseGetPodLogs", workspaceId, clusterId, namespace, pod, query],
}

/**
 * The whole list of a kind (one namespace or all). Polls while Live is on: the Kubernetes API has no push to the
 * browser here (watch comes later).
 */
export const useGetResourceList = <K extends ResourceKind>(
  workspaceId: string | undefined,
  clusterId: string,
  kind: K,
  namespace?: string
) => {
  const live = useUiStore((s) => s.livePolling)
  return useQuery({
    queryKey: CLUSTER_RESOURCE_QUERY_KEYS.UseGetResourceList(
      workspaceId,
      clusterId,
      kind,
      namespace
    ),
    queryFn: () => clusterResourceService.list(workspaceId!, clusterId, kind, namespace),
    enabled: Boolean(workspaceId),
    refetchInterval: live ? RESOURCE_POLL_MS : false,
    refetchIntervalInBackground: false,
    retry: false,
    placeholderData: (previous) => previous,
  })
}

/** YAML for the editor; never polled (an open editor must not change under the user). */
export const useGetResourceYaml = (
  workspaceId: string | undefined,
  clusterId: string,
  kind: ResourceKind,
  name: string | undefined,
  namespace?: string | null
) =>
  useQuery({
    queryKey: CLUSTER_RESOURCE_QUERY_KEYS.UseGetResourceYaml(
      workspaceId,
      clusterId,
      kind,
      name,
      namespace
    ),
    queryFn: () => clusterResourceService.getYaml(workspaceId!, clusterId, kind, name!, namespace),
    enabled: Boolean(workspaceId && name),
    retry: false,
    staleTime: Infinity,
    gcTime: 0,
  })

export const useGetPodLogs = (
  workspaceId: string | undefined,
  clusterId: string,
  namespace: string | undefined,
  pod: string | undefined,
  query: PodLogQuery,
  follow: boolean
) =>
  useQuery({
    queryKey: CLUSTER_RESOURCE_QUERY_KEYS.UseGetPodLogs(
      workspaceId,
      clusterId,
      namespace,
      pod,
      query
    ),
    queryFn: () => clusterResourceService.logs(workspaceId!, clusterId, namespace!, pod!, query),
    enabled: Boolean(workspaceId && namespace && pod),
    refetchInterval: follow ? RESOURCE_POLL_MS : false,
    refetchIntervalInBackground: false,
    retry: false,
    placeholderData: (previous) => previous,
    // Logs are shown only: drop them from the cache as soon as the Sheet closes.
    gcTime: 0,
  })

const useInvalidateResources = () => {
  const queryClient = useQueryClient()
  return () => queryClient.invalidateQueries({ queryKey: ["UseGetResourceList"] })
}

type ObjectRef = { kind: ResourceKind; name: string; namespace?: string | null }

export const useReplaceResource = (workspaceId: string | undefined, clusterId: string) => {
  const invalidate = useInvalidateResources()
  return useMutation({
    mutationFn: ({
      kind,
      name,
      namespace,
      yaml,
      resourceVersion,
    }: ObjectRef & { yaml: string; resourceVersion: string }) =>
      clusterResourceService.replace(workspaceId!, clusterId, kind, name, namespace, {
        yaml,
        resourceVersion,
      }),
    onSuccess: invalidate,
    // The editor shows the error next to the YAML (conflict, invalid).
    meta: { skipErrorToast: true },
  })
}

export const useDeleteResource = (workspaceId: string | undefined, clusterId: string) => {
  const invalidate = useInvalidateResources()
  return useMutation({
    mutationFn: ({ kind, name, namespace }: ObjectRef) =>
      clusterResourceService.remove(workspaceId!, clusterId, kind, name, namespace),
    onSuccess: invalidate,
  })
}

export const useRestartWorkload = (workspaceId: string | undefined, clusterId: string) => {
  const invalidate = useInvalidateResources()
  return useMutation({
    mutationFn: ({ kind, name, namespace }: ObjectRef & { namespace: string }) =>
      clusterResourceService.restart(workspaceId!, clusterId, kind, name, namespace),
    onSuccess: invalidate,
  })
}

export const useScaleWorkload = (workspaceId: string | undefined, clusterId: string) => {
  const invalidate = useInvalidateResources()
  return useMutation({
    mutationFn: ({
      kind,
      name,
      namespace,
      replicas,
    }: ObjectRef & { namespace: string; replicas: number }) =>
      clusterResourceService.scale(workspaceId!, clusterId, kind, name, namespace, replicas),
    onSuccess: invalidate,
  })
}

/** Namespace names for the filter; refreshed every minute, not on the Live interval. */
export const useGetNamespaceNames = (workspaceId: string | undefined, clusterId: string) =>
  useQuery({
    queryKey: ["UseGetNamespaceNames", workspaceId, clusterId],
    queryFn: async () =>
      (await clusterResourceService.list(workspaceId!, clusterId, "namespaces")).items
        .map((n) => n.meta.name)
        .sort((a, b) => a.localeCompare(b)),
    enabled: Boolean(workspaceId),
    staleTime: 60_000,
    retry: false,
  })
