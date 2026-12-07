import type { ApiResponse } from "@/@types/common"
import type { DomainListQuery, DomainPage } from "@/@types/models"
import { api } from "@/lib/api"
import { unwrapApiResponse } from "@/lib/api-response"

const domainsUrl = (workspaceId: string) => `/v1/workspaces/${workspaceId}/domains`

/** The workspace's domains (every runtime), read-only: changes go through the application's Domains tab. */
export const domainService = {
  getList: (workspaceId: string, query: DomainListQuery) =>
    api
      .get<ApiResponse<DomainPage>>(domainsUrl(workspaceId), { params: query })
      .then((res) => unwrapApiResponse(res.data)),
}
