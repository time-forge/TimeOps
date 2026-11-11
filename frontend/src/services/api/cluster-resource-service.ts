import type { ApiResponse } from "@/@types/common"
import type {
  PodLog,
  PodLogQuery,
  ReplaceResourceRequest,
  ResourceKind,
  ResourceList,
  ResourceYaml,
} from "@/@types/models"
import { api } from "@/lib/api"
import { unwrapApiResponse } from "@/lib/api-response"

const resourcesUrl = (workspaceId: string, clusterId: string) =>
  `/v1/workspaces/${workspaceId}/clusters/${clusterId}/resources`

const objectUrl = (workspaceId: string, clusterId: string, kind: ResourceKind, name: string) =>
  `${resourcesUrl(workspaceId, clusterId)}/${kind}/${encodeURIComponent(name)}`

/** `namespace` is required for namespaced kinds and ignored for cluster-scoped ones (nodes, namespaces). */
const nsParams = (namespace?: string | null) => (namespace ? { namespace } : undefined)

/** Kubernetes objects of a cluster (docs/api/cluster-resources.md). Lists are whole (capped), not paged. */
export const clusterResourceService = {
  list: <K extends ResourceKind>(
    workspaceId: string,
    clusterId: string,
    kind: K,
    namespace?: string
  ) =>
    api
      .get<ApiResponse<ResourceList<K>>>(`${resourcesUrl(workspaceId, clusterId)}/${kind}`, {
        params: nsParams(namespace),
      })
      .then((res) => unwrapApiResponse(res.data)),
  getYaml: (
    workspaceId: string,
    clusterId: string,
    kind: ResourceKind,
    name: string,
    namespace?: string | null
  ) =>
    api
      .get<ApiResponse<ResourceYaml>>(`${objectUrl(workspaceId, clusterId, kind, name)}/yaml`, {
        params: nsParams(namespace),
      })
      .then((res) => unwrapApiResponse(res.data)),
  replace: (
    workspaceId: string,
    clusterId: string,
    kind: ResourceKind,
    name: string,
    namespace: string | null | undefined,
    request: ReplaceResourceRequest
  ) =>
    api
      .put<ApiResponse<ResourceYaml>>(objectUrl(workspaceId, clusterId, kind, name), request, {
        params: nsParams(namespace),
      })
      .then((res) => unwrapApiResponse(res.data)),
  remove: async (
    workspaceId: string,
    clusterId: string,
    kind: ResourceKind,
    name: string,
    namespace?: string | null
  ): Promise<void> => {
    await api.delete(objectUrl(workspaceId, clusterId, kind, name), { params: nsParams(namespace) })
  },
  restart: async (
    workspaceId: string,
    clusterId: string,
    kind: ResourceKind,
    name: string,
    namespace: string
  ): Promise<void> => {
    await api.post(`${objectUrl(workspaceId, clusterId, kind, name)}/restart`, undefined, {
      params: nsParams(namespace),
    })
  },
  scale: async (
    workspaceId: string,
    clusterId: string,
    kind: ResourceKind,
    name: string,
    namespace: string,
    replicas: number
  ): Promise<void> => {
    await api.post(
      `${objectUrl(workspaceId, clusterId, kind, name)}/scale`,
      { replicas },
      { params: nsParams(namespace) }
    )
  },
  /** Log text is shown only; never stored. */
  logs: (
    workspaceId: string,
    clusterId: string,
    namespace: string,
    pod: string,
    query: PodLogQuery
  ) =>
    api
      .get<ApiResponse<PodLog>>(`${objectUrl(workspaceId, clusterId, "pods", pod)}/logs`, {
        params: { namespace, ...query },
      })
      .then((res) => unwrapApiResponse(res.data)),
}
