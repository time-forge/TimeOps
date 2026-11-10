import type { ApiResponse } from "@/@types/common"
import type {
  CreateServerRequest,
  DeleteServersRequest,
  ServerDetail,
  ServerListQuery,
  ServerPage,
  TestConnectionRequest,
  TestConnectionResponse,
  UpdateServerRequest,
  WorkspaceSshKey,
} from "@/@types/models"
import { api } from "@/lib/api"
import { unwrapApiResponse } from "@/lib/api-response"

const serversUrl = (workspaceId: string) => `/v1/workspaces/${workspaceId}/servers`

export const serverService = {
  getList: (workspaceId: string, query: ServerListQuery) =>
    api
      .get<ApiResponse<ServerPage>>(serversUrl(workspaceId), { params: query })
      .then((res) => unwrapApiResponse(res.data)),
  getSshKey: (workspaceId: string) =>
    api
      .get<ApiResponse<WorkspaceSshKey>>(`${serversUrl(workspaceId)}/ssh-key`)
      .then((res) => unwrapApiResponse(res.data)),
  getById: (workspaceId: string, serverId: string) =>
    api
      .get<ApiResponse<ServerDetail>>(`${serversUrl(workspaceId)}/${serverId}`)
      .then((res) => unwrapApiResponse(res.data)),
  testConnection: (workspaceId: string, request: TestConnectionRequest) =>
    api
      .post<ApiResponse<TestConnectionResponse>>(
        `${serversUrl(workspaceId)}/test-connection`,
        request
      )
      .then((res) => unwrapApiResponse(res.data)),
  create: (workspaceId: string, request: CreateServerRequest) =>
    api
      .post<ApiResponse<ServerDetail>>(serversUrl(workspaceId), request)
      .then((res) => unwrapApiResponse(res.data)),
  update: (workspaceId: string, serverId: string, request: UpdateServerRequest) =>
    api
      .put<ApiResponse<ServerDetail>>(`${serversUrl(workspaceId)}/${serverId}`, request)
      .then((res) => unwrapApiResponse(res.data)),
  remove: async (workspaceId: string, serverId: string): Promise<void> => {
    await api.delete(`${serversUrl(workspaceId)}/${serverId}`)
  },
  /** All or none: an unknown id deletes nothing (404). */
  removeMany: async (workspaceId: string, request: DeleteServersRequest): Promise<void> => {
    await api.post(`${serversUrl(workspaceId)}/delete`, request)
  },
}
