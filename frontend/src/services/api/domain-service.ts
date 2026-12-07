import type { ApiResponse } from "@/@types/common"
import type {
  BaseDomain,
  BaseDomainList,
  CreateBaseDomainRequest,
  DomainListQuery,
  DomainPage,
  InstanceDomain,
  SetInstanceDomainRequest,
  UpdateBaseDomainRequest,
} from "@/@types/models"
import { api } from "@/lib/api"
import { unwrapApiResponse } from "@/lib/api-response"

const domainsUrl = (workspaceId: string) => `/v1/workspaces/${workspaceId}/domains`
const baseDomainsUrl = (workspaceId: string) => `/v1/workspaces/${workspaceId}/base-domains`
const instanceDomainUrl = (workspaceId: string) => `/v1/workspaces/${workspaceId}/instance-domain`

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

/** Settings → Instance domain: TimeOps' own domain (system admins only). */
export const instanceDomainService = {
  get: (workspaceId: string) =>
    api
      .get<ApiResponse<InstanceDomain>>(instanceDomainUrl(workspaceId))
      .then((res) => unwrapApiResponse(res.data)),
  set: (workspaceId: string, body: SetInstanceDomainRequest) =>
    api
      .put<ApiResponse<InstanceDomain>>(instanceDomainUrl(workspaceId), body)
      .then((res) => unwrapApiResponse(res.data)),
  remove: (workspaceId: string) => api.delete(instanceDomainUrl(workspaceId)).then(() => undefined),
}
