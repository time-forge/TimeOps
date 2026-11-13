import type { ApiResponse } from "@/@types/common"
import type { CreateCredentialRequest, Credential, UpdateCredentialRequest } from "@/@types/models"
import { api } from "@/lib/api"
import { unwrapApiResponse } from "@/lib/api-response"

const credentialsUrl = (workspaceId: string) => `/v1/workspaces/${workspaceId}/credentials`

/** The workspace credential library (docs/api/credentials.md). Secrets are write-only. */
export const credentialService = {
  getList: (workspaceId: string) =>
    api
      .get<ApiResponse<Credential[]>>(credentialsUrl(workspaceId))
      .then((res) => unwrapApiResponse(res.data)),
  create: (workspaceId: string, request: CreateCredentialRequest) =>
    api
      .post<ApiResponse<Credential>>(credentialsUrl(workspaceId), request)
      .then((res) => unwrapApiResponse(res.data)),
  update: (workspaceId: string, credentialId: string, request: UpdateCredentialRequest) =>
    api
      .put<ApiResponse<Credential>>(`${credentialsUrl(workspaceId)}/${credentialId}`, request)
      .then((res) => unwrapApiResponse(res.data)),
  remove: async (workspaceId: string, credentialId: string): Promise<void> => {
    await api.delete(`${credentialsUrl(workspaceId)}/${credentialId}`)
  },
}
