import type { ApiResponse } from "@/@types/common"
import type { ApiToken, CreateApiTokenRequest, CreatedApiToken } from "@/@types/models"
import { api } from "@/lib/api"
import { unwrapApiResponse } from "@/lib/api-response"

const mineUrl = "/v1/auth/tokens"
const adminUrl = "/v1/admin/tokens"

/** Personal access tokens for MCP clients (docs/api/auth.md "Access tokens"). The value comes back only from create. */
export const apiTokenService = {
  listMine: () =>
    api.get<ApiResponse<ApiToken[]>>(mineUrl).then((res) => unwrapApiResponse(res.data)),
  create: (request: CreateApiTokenRequest) =>
    api
      .post<ApiResponse<CreatedApiToken>>(mineUrl, request)
      .then((res) => unwrapApiResponse(res.data)),
  revokeMine: async (tokenId: string): Promise<void> => {
    await api.delete(`${mineUrl}/${tokenId}`)
  },
  listAll: () =>
    api.get<ApiResponse<ApiToken[]>>(adminUrl).then((res) => unwrapApiResponse(res.data)),
  revokeAny: async (tokenId: string): Promise<void> => {
    await api.delete(`${adminUrl}/${tokenId}`)
  },
}
