import type { ApiResponse } from "@/@types/common"
import type {
  ApplySecretRequest,
  CreateSecretRequest,
  SecretApplyResult,
  UpdateSecretRequest,
  WorkspaceSecret,
} from "@/@types/models"
import { api } from "@/lib/api"
import { unwrapApiResponse } from "@/lib/api-response"

const secretsUrl = (workspaceId: string) => `/v1/workspaces/${workspaceId}/secrets`

/** Workspace secrets (docs/api/secrets.md). Values are write-only: no response carries them. */
export const secretService = {
  getList: (workspaceId: string) =>
    api
      .get<ApiResponse<WorkspaceSecret[]>>(secretsUrl(workspaceId))
      .then((res) => unwrapApiResponse(res.data)),
  create: (workspaceId: string, request: CreateSecretRequest) =>
    api
      .post<ApiResponse<WorkspaceSecret>>(secretsUrl(workspaceId), request)
      .then((res) => unwrapApiResponse(res.data)),
  update: (workspaceId: string, secretId: string, request: UpdateSecretRequest) =>
    api
      .put<ApiResponse<WorkspaceSecret>>(`${secretsUrl(workspaceId)}/${secretId}`, request)
      .then((res) => unwrapApiResponse(res.data)),
  remove: async (workspaceId: string, secretId: string): Promise<void> => {
    await api.delete(`${secretsUrl(workspaceId)}/${secretId}`)
  },
  /** "Save and apply": re-runs each application's last successful apply with the current value. */
  apply: (workspaceId: string, secretId: string, request: ApplySecretRequest) =>
    api
      .post<ApiResponse<SecretApplyResult[]>>(
        `${secretsUrl(workspaceId)}/${secretId}/apply`,
        request
      )
      .then((res) => unwrapApiResponse(res.data)),
}
