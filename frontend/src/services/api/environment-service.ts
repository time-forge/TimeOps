import type { ApiResponse } from "@/@types/common"
import type {
  CreateEnvironmentRequest,
  Environment,
  EnvironmentMatch,
  UpdateEnvironmentRequest,
} from "@/@types/models"
import { api } from "@/lib/api"
import { unwrapApiResponse } from "@/lib/api-response"

const environmentsUrl = (workspaceId: string) => `/v1/workspaces/${workspaceId}/environments`

/** Environments of a workspace (docs/api/environments.md). */
export const environmentService = {
  getList: (workspaceId: string) =>
    api
      .get<ApiResponse<Environment[]>>(environmentsUrl(workspaceId))
      .then((res) => unwrapApiResponse(res.data)),
  create: (workspaceId: string, request: CreateEnvironmentRequest) =>
    api
      .post<ApiResponse<Environment>>(environmentsUrl(workspaceId), request)
      .then((res) => unwrapApiResponse(res.data)),
  update: (workspaceId: string, environmentId: string, request: UpdateEnvironmentRequest) =>
    api
      .put<ApiResponse<Environment>>(`${environmentsUrl(workspaceId)}/${environmentId}`, request)
      .then((res) => unwrapApiResponse(res.data)),
  reorder: (workspaceId: string, ids: string[]) =>
    api
      .put<ApiResponse<Environment[]>>(`${environmentsUrl(workspaceId)}/order`, { ids })
      .then((res) => unwrapApiResponse(res.data)),
  remove: async (workspaceId: string, environmentId: string): Promise<void> => {
    await api.delete(`${environmentsUrl(workspaceId)}/${environmentId}`)
  },
  /** What the rules say about a place: the default to pre-fill and the allowed set (empty = any). */
  match: (workspaceId: string, clusterId: string, namespace: string) =>
    api
      .get<ApiResponse<EnvironmentMatch>>(`${environmentsUrl(workspaceId)}/match`, {
        params: { clusterId, namespace },
      })
      .then((res) => unwrapApiResponse(res.data)),
  /** The same for a Docker host (Docker app form). */
  matchDockerHost: (workspaceId: string, dockerHostId: string) =>
    api
      .get<ApiResponse<EnvironmentMatch>>(`${environmentsUrl(workspaceId)}/match/docker-host`, {
        params: { dockerHostId },
      })
      .then((res) => unwrapApiResponse(res.data)),
}
