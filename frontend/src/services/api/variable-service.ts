import type { ApiResponse } from "@/@types/common"
import type {
  ApplyVariableRequest,
  CreateVariableRequest,
  SecretApplyResult,
  UpdateVariableRequest,
  WorkspaceVariable,
} from "@/@types/models"
import { api } from "@/lib/api"
import { unwrapApiResponse } from "@/lib/api-response"

const variablesUrl = (workspaceId: string) => `/v1/workspaces/${workspaceId}/variables`

/** Workspace variables (docs/api/variables.md): configuration that is not secret, so responses carry the values. */
export const variableService = {
  getList: (workspaceId: string) =>
    api
      .get<ApiResponse<WorkspaceVariable[]>>(variablesUrl(workspaceId))
      .then((res) => unwrapApiResponse(res.data)),
  create: (workspaceId: string, request: CreateVariableRequest) =>
    api
      .post<ApiResponse<WorkspaceVariable>>(variablesUrl(workspaceId), request)
      .then((res) => unwrapApiResponse(res.data)),
  update: (workspaceId: string, variableId: string, request: UpdateVariableRequest) =>
    api
      .put<ApiResponse<WorkspaceVariable>>(`${variablesUrl(workspaceId)}/${variableId}`, request)
      .then((res) => unwrapApiResponse(res.data)),
  remove: async (workspaceId: string, variableId: string): Promise<void> => {
    await api.delete(`${variablesUrl(workspaceId)}/${variableId}`)
  },
  /** "Save and apply": re-runs each Kubernetes application's last successful apply with the current value. */
  apply: (workspaceId: string, variableId: string, request: ApplyVariableRequest) =>
    api
      .post<ApiResponse<SecretApplyResult[]>>(
        `${variablesUrl(workspaceId)}/${variableId}/apply`,
        request
      )
      .then((res) => unwrapApiResponse(res.data)),
}
