import type { ApiResponse } from "@/@types/common"
import type {
  CreateVariableGroupRequest,
  VariableGroup,
  UpdateVariableGroupRequest,
} from "@/@types/models"
import { api } from "@/lib/api"
import { unwrapApiResponse } from "@/lib/api-response"

const groupsUrl = (workspaceId: string) => `/v1/workspaces/${workspaceId}/variable-groups`

/** Variable groups (docs/api/secrets.md "Variable groups"). The default group's id is the workspace id. */
export const variableGroupService = {
  getList: (workspaceId: string) =>
    api
      .get<ApiResponse<VariableGroup[]>>(groupsUrl(workspaceId))
      .then((res) => unwrapApiResponse(res.data)),
  create: (workspaceId: string, request: CreateVariableGroupRequest) =>
    api
      .post<ApiResponse<VariableGroup>>(groupsUrl(workspaceId), request)
      .then((res) => unwrapApiResponse(res.data)),
  update: (workspaceId: string, groupId: string, request: UpdateVariableGroupRequest) =>
    api
      .put<ApiResponse<VariableGroup>>(`${groupsUrl(workspaceId)}/${groupId}`, request)
      .then((res) => unwrapApiResponse(res.data)),
  remove: async (workspaceId: string, groupId: string): Promise<void> => {
    await api.delete(`${groupsUrl(workspaceId)}/${groupId}`)
  },
}
