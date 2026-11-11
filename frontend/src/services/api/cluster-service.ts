import type { ApiResponse } from "@/@types/common"
import type {
  Cluster,
  CreateClusterFromServerRequest,
  ImportClusterRequest,
  ReplaceKubeconfigRequest,
} from "@/@types/models"
import { api } from "@/lib/api"
import { unwrapApiResponse } from "@/lib/api-response"

const clustersUrl = (workspaceId: string) => `/v1/workspaces/${workspaceId}/clusters`

export const clusterService = {
  getList: (workspaceId: string) =>
    api
      .get<ApiResponse<Cluster[]>>(clustersUrl(workspaceId))
      .then((res) => unwrapApiResponse(res.data)),
  getById: (workspaceId: string, clusterId: string) =>
    api
      .get<ApiResponse<Cluster>>(`${clustersUrl(workspaceId)}/${clusterId}`)
      .then((res) => unwrapApiResponse(res.data)),
  createFromServer: (workspaceId: string, request: CreateClusterFromServerRequest) =>
    api
      .post<ApiResponse<Cluster>>(`${clustersUrl(workspaceId)}/from-server`, request)
      .then((res) => unwrapApiResponse(res.data)),
  /** The kubeconfig is stored encrypted by the Api and never comes back. */
  importKubeconfig: (workspaceId: string, request: ImportClusterRequest) =>
    api
      .post<ApiResponse<Cluster>>(`${clustersUrl(workspaceId)}/import`, request)
      .then((res) => unwrapApiResponse(res.data)),
  replaceKubeconfig: (workspaceId: string, clusterId: string, request: ReplaceKubeconfigRequest) =>
    api
      .put<ApiResponse<Cluster>>(`${clustersUrl(workspaceId)}/${clusterId}/kubeconfig`, request)
      .then((res) => unwrapApiResponse(res.data)),
  /** Server clusters: read the k3s kubeconfig over SSH again and check the cluster. */
  refreshCredentials: (workspaceId: string, clusterId: string) =>
    api
      .post<ApiResponse<Cluster>>(`${clustersUrl(workspaceId)}/${clusterId}/refresh-credentials`)
      .then((res) => unwrapApiResponse(res.data)),
  test: (workspaceId: string, clusterId: string) =>
    api
      .post<ApiResponse<Cluster>>(`${clustersUrl(workspaceId)}/${clusterId}/test`)
      .then((res) => unwrapApiResponse(res.data)),
  remove: async (workspaceId: string, clusterId: string): Promise<void> => {
    await api.delete(`${clustersUrl(workspaceId)}/${clusterId}`)
  },
}
