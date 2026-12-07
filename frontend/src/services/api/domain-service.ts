import type { ApiResponse } from "@/@types/common"
import type {
  BaseDomain,
  BaseDomainList,
  CreateBaseDomainRequest,
  DomainListQuery,
  DomainPage,
  UpdateBaseDomainRequest,
} from "@/@types/models"
import { api } from "@/lib/api"
import { unwrapApiResponse } from "@/lib/api-response"

const domainsUrl = (workspaceId: string) => `/v1/workspaces/${workspaceId}/domains`
const baseDomainsUrl = (workspaceId: string) => `/v1/workspaces/${workspaceId}/base-domains`

/** The workspace's domains (every runtime), read-only: changes go through the application's Domains tab. */
export const domainService = {
  getList: (workspaceId: string, query: DomainListQuery) =>
    api
      .get<ApiResponse<DomainPage>>(domainsUrl(workspaceId), { params: query })
      .then((res) => unwrapApiResponse(res.data)),
}

/** Base domains: wildcard suffixes pointing at a Docker host's proxy. */
export const baseDomainService = {
  getList: (workspaceId: string, dockerHostId?: string) =>
    api
      .get<ApiResponse<BaseDomainList>>(baseDomainsUrl(workspaceId), {
        params: dockerHostId ? { dockerHostId } : undefined,
      })
      .then((res) => unwrapApiResponse(res.data)),
  create: (workspaceId: string, body: CreateBaseDomainRequest) =>
    api
      .post<ApiResponse<BaseDomain>>(baseDomainsUrl(workspaceId), body)
      .then((res) => unwrapApiResponse(res.data)),
  update: (workspaceId: string, id: string, body: UpdateBaseDomainRequest) =>
    api
      .put<ApiResponse<BaseDomain>>(`${baseDomainsUrl(workspaceId)}/${id}`, body)
      .then((res) => unwrapApiResponse(res.data)),
  remove: (workspaceId: string, id: string) =>
    api.delete(`${baseDomainsUrl(workspaceId)}/${id}`).then(() => undefined),
  check: (workspaceId: string, id: string) =>
    api
      .post<ApiResponse<BaseDomain>>(`${baseDomainsUrl(workspaceId)}/${id}/check`)
      .then((res) => unwrapApiResponse(res.data)),
}
