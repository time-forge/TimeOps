import type { ApiResponse } from "@/@types/common"
import type {
  CreateSecretGroupRequest,
  SecretGroup,
  UpdateSecretGroupRequest,
} from "@/@types/models"
import { api } from "@/lib/api"
import { unwrapApiResponse } from "@/lib/api-response"

const groupsUrl = (workspaceId: string) => `/v1/workspaces/${workspaceId}/secret-groups`

/** Secret groups (docs/api/secrets.md "Secret groups"). The default group's id is the workspace id. */
export const secretGroupService = {
  getList: (workspaceId: string) =>
    api
      .get<ApiResponse<SecretGroup[]>>(groupsUrl(workspaceId))
      .then((res) => unwrapApiResponse(res.data)),
  create: (workspaceId: string, request: CreateSecretGroupRequest) =>
    api
      .post<ApiResponse<SecretGroup>>(groupsUrl(workspaceId), request)
      .then((res) => unwrapApiResponse(res.data)),
  update: (workspaceId: string, groupId: string, request: UpdateSecretGroupRequest) =>
    api
      .put<ApiResponse<SecretGroup>>(`${groupsUrl(workspaceId)}/${groupId}`, request)
      .then((res) => unwrapApiResponse(res.data)),
  remove: async (workspaceId: string, groupId: string): Promise<void> => {
    await api.delete(`${groupsUrl(workspaceId)}/${groupId}`)
  },
}
