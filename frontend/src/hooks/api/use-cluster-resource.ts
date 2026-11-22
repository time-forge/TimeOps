import { useCallback } from "react"
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query"

import type {
  PodLogQuery,
  PodSummary,
  CatalogKind,
  ResourceKind,
  UpdateConfigMapDataRequest,
  UpdateSecretDataRequest,
} from "@/@types/models"
import { getErrorCode, getErrorMessage } from "@/lib/api-response"
import { mapSettledLimited } from "@/lib/async"
import { clusterResourceService } from "@/services/api/cluster-resource-service"
import { useUiStore } from "@/store/ui"
import type { ActionOptions } from "@/lib/action"

/** Refetch interval of cluster resource pages while Live is on (tab visible only). */
export const RESOURCE_POLL_MS = 5_000

export const CLUSTER_RESOURCE_QUERY_KEYS = {
  UseGetResourceList: (
    workspaceId?: string,
    clusterId?: string,
    kind?: CatalogKind,
    namespace?: string
  ) => ["UseGetResourceList", workspaceId, clusterId, kind, namespace ?? null],
  UseGetResourceYaml: (
    workspaceId?: string,
    clusterId?: string,
    kind?: CatalogKind,
    name?: string,
    namespace?: string | null
  ) => ["UseGetResourceYaml", workspaceId, clusterId, kind, name, namespace ?? null],
  UseGetResourceDetail: (
    workspaceId?: string,
    clusterId?: string,
    kind?: CatalogKind,
    name?: string,
    namespace?: string | null
  ) => ["UseGetResourceDetail", workspaceId, clusterId, kind, name, namespace ?? null],
  UseRevealSecret: (
    workspaceId?: string,
    clusterId?: string,
    name?: string,
    namespace?: string
  ) => ["UseRevealSecret", workspaceId, clusterId, name, namespace],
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
  kind: CatalogKind,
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

/** Thrown by {@link useFetchPod} when the pod is not in its namespace's list. */
export class PodNotFoundError extends Error {}

/**
 * Reads one pod's summary (its containers, for logs and the shell) from its namespace's list, on demand (an
 * application's graph knows the pod's name, not its containers).
 */
export const useFetchPod = (workspaceId: string | undefined, clusterId: string) => {
  const queryClient = useQueryClient()
  return useCallback(
    async (namespace: string | null, name: string, uid: string | null): Promise<PodSummary> => {
      const ns = namespace ?? undefined
      const list = await queryClient.fetchQuery({
        queryKey: CLUSTER_RESOURCE_QUERY_KEYS.UseGetResourceList(
          workspaceId,
          clusterId,
          "pods",
          ns
        ),
        queryFn: () => clusterResourceService.list(workspaceId!, clusterId, "pods", ns),
        staleTime: 2_000,
      })
      const pod = list.items.find((p) => (uid ? p.meta.uid === uid : p.meta.name === name))
      if (pod) return pod
      throw new PodNotFoundError(
        list.truncated
          ? `Pod ${name} is not in the first ${list.items.length} pods of its namespace. Open it from the Pods page.`
          : `Pod ${name} no longer exists.`
      )
    },
    [queryClient, workspaceId, clusterId]
  )
}

const useInvalidateResources = () => {
  const queryClient = useQueryClient()
  // An application's tree shows the same objects (restart, scale, delete from its graph).
  return () =>
    Promise.all([
      queryClient.invalidateQueries({ queryKey: ["UseGetResourceList"] }),
      queryClient.invalidateQueries({ queryKey: ["UseGetAppResources"] }),
    ])
}

const NOT_FOUND = "CLUSTER_RESOURCE_NOT_FOUND"
const RECREATED = "CLUSTER_RESOURCE_RECREATED"

type ObjectRef = { kind: CatalogKind; name: string; namespace?: string | null }

export const useReplaceResource = (
  workspaceId: string | undefined,
  clusterId: string,
  options?: ActionOptions
) => {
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
    meta: options?.meta,
  })
}

export const useDeleteResource = (
  workspaceId: string | undefined,
  clusterId: string,
  options?: ActionOptions
) => {
  const invalidate = useInvalidateResources()
  return useMutation({
    meta: options?.meta,
    mutationFn: ({ kind, name, namespace, uid }: ObjectRef & { uid?: string }) =>
      clusterResourceService.remove(workspaceId!, clusterId, kind, name, namespace, uid),
    onSuccess: invalidate,
  })
}

/** Deletes sent at once for a bulk delete (the browser and the cluster API stay responsive). */
export const BULK_DELETE_CONCURRENCY = 5

export type BulkDeleteOutcome = {
  deleted: string[]
  /** Already gone (404). */
  gone: string[]
  /** Recreated under the same name since it was selected (409): left alone. */
  recreated: string[]
  failed: { name: string; message: string }[]
}

/**
 * Deletes several objects of one kind: one `DELETE` per object (each checked against its uid and audited by the Api),
 * at most `BULK_DELETE_CONCURRENCY` at a time. Never throws: the outcome says what happened to each object.
 */
export const useDeleteResources = (
  workspaceId: string | undefined,
  clusterId: string,
  options?: ActionOptions
) => {
  const invalidate = useInvalidateResources()
  return useMutation({
    meta: options?.meta,
    mutationFn: async ({
      kind,
      items,
    }: {
      kind: CatalogKind
      items: { name: string; namespace?: string | null; uid: string }[]
    }): Promise<BulkDeleteOutcome> => {
      const results = await mapSettledLimited(items, BULK_DELETE_CONCURRENCY, (item) =>
        clusterResourceService.remove(
          workspaceId!,
          clusterId,
          kind,
          item.name,
          item.namespace,
          item.uid
        )
      )
      const outcome: BulkDeleteOutcome = { deleted: [], gone: [], recreated: [], failed: [] }
      results.forEach((result, i) => {
        const label = items[i].namespace ? `${items[i].namespace}/${items[i].name}` : items[i].name
        if (result.status === "fulfilled") outcome.deleted.push(label)
        else if (getErrorCode(result.reason) === NOT_FOUND) outcome.gone.push(label)
        else if (getErrorCode(result.reason) === RECREATED) outcome.recreated.push(label)
        else outcome.failed.push({ name: label, message: getErrorMessage(result.reason) })
      })
      return outcome
    },
    onSettled: invalidate,
  })
}

export const useRestartWorkload = (
  workspaceId: string | undefined,
  clusterId: string,
  options?: ActionOptions
) => {
  const invalidate = useInvalidateResources()
  return useMutation({
    meta: options?.meta,
    mutationFn: ({ kind, name, namespace }: ObjectRef & { namespace: string }) =>
      clusterResourceService.restart(workspaceId!, clusterId, kind, name, namespace),
    onSuccess: invalidate,
  })
}

export const useScaleWorkload = (
  workspaceId: string | undefined,
  clusterId: string,
  options?: ActionOptions
) => {
  const invalidate = useInvalidateResources()
  return useMutation({
    meta: options?.meta,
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
    enabled: Boolean(workspaceId && clusterId),
    staleTime: 60_000,
    retry: false,
  })

/** The detail sheet; not polled (refresh by hand) so the sheet does not change under the user. */
export const useGetResourceDetail = (
  workspaceId: string | undefined,
  clusterId: string,
  kind: CatalogKind,
  name: string | undefined,
  namespace?: string | null
) =>
  useQuery({
    queryKey: CLUSTER_RESOURCE_QUERY_KEYS.UseGetResourceDetail(
      workspaceId,
      clusterId,
      kind,
      name,
      namespace
    ),
    queryFn: () =>
      clusterResourceService.getDetail(workspaceId!, clusterId, kind, name!, namespace),
    enabled: Boolean(workspaceId && name),
    retry: false,
    staleTime: Infinity,
    gcTime: 0,
  })

/**
 * A Secret's values: loaded only when `enabled` (the first eye click), kept while the sheet is open, dropped from
 * the cache when it closes. Each load is an audited reveal, so it never refetches by itself.
 */
export const useRevealSecret = (
  workspaceId: string | undefined,
  clusterId: string,
  name: string,
  namespace: string,
  enabled: boolean
) =>
  useQuery({
    queryKey: CLUSTER_RESOURCE_QUERY_KEYS.UseRevealSecret(workspaceId, clusterId, name, namespace),
    queryFn: () => clusterResourceService.revealSecret(workspaceId!, clusterId, name, namespace),
    enabled: Boolean(workspaceId) && enabled,
    retry: false,
    staleTime: Infinity,
    gcTime: 0,
    refetchOnWindowFocus: false,
    refetchOnReconnect: false,
  })

export const useUpdateSecretData = (
  workspaceId: string | undefined,
  clusterId: string,
  options?: ActionOptions
) => {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: ({
      name,
      namespace,
      request,
    }: {
      name: string
      namespace: string
      request: UpdateSecretDataRequest
    }) => clusterResourceService.updateSecret(workspaceId!, clusterId, name, namespace, request),
    onSuccess: (data, { name, namespace }) => {
      // The response holds the new values: keep them as the revealed data, refresh detail and list.
      queryClient.setQueryData(
        CLUSTER_RESOURCE_QUERY_KEYS.UseRevealSecret(workspaceId, clusterId, name, namespace),
        data
      )
      return Promise.all([
        queryClient.invalidateQueries({ queryKey: ["UseGetResourceDetail"] }),
        queryClient.invalidateQueries({ queryKey: ["UseGetResourceList"] }),
      ])
    },
    meta: options?.meta,
  })
}

export const useUpdateConfigMapData = (
  workspaceId: string | undefined,
  clusterId: string,
  options?: ActionOptions
) => {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: ({
      name,
      namespace,
      request,
    }: {
      name: string
      namespace: string
      request: UpdateConfigMapDataRequest
    }) => clusterResourceService.updateConfigMap(workspaceId!, clusterId, name, namespace, request),
    onSuccess: () =>
      Promise.all([
        queryClient.invalidateQueries({ queryKey: ["UseGetResourceDetail"] }),
        queryClient.invalidateQueries({ queryKey: ["UseGetResourceList"] }),
      ]),
    meta: options?.meta,
  })
}
