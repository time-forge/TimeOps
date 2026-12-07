import { keepPreviousData, useMutation, useQuery, useQueryClient } from "@tanstack/react-query"

import type {
  CreateBaseDomainRequest,
  DomainListQuery,
  SetInstanceDomainRequest,
  UpdateBaseDomainRequest,
} from "@/@types/models"
import type { ActionOptions } from "@/lib/action"
import {
  baseDomainService,
  domainService,
  instanceDomainService,
} from "@/services/api/domain-service"

export const DOMAIN_QUERY_KEYS = {
  UseGetDomainList: (workspaceId?: string, query?: DomainListQuery) =>
    query ? ["UseGetDomainList", workspaceId, query] : ["UseGetDomainList", workspaceId],
  UseGetBaseDomainList: (workspaceId?: string, dockerHostId?: string) =>
    ["UseGetBaseDomainList", workspaceId, dockerHostId ?? null] as const,
  UseGetInstanceDomain: (workspaceId?: string) => ["UseGetInstanceDomain", workspaceId] as const,
}

/** Stored state only (no SSH): refreshed every 30 s while pending certificates may change. */
export const useGetDomainList = (workspaceId: string | undefined, query: DomainListQuery) =>
  useQuery({
    queryKey: DOMAIN_QUERY_KEYS.UseGetDomainList(workspaceId, query),
    queryFn: () => domainService.getList(workspaceId!, query),
    enabled: Boolean(workspaceId),
    placeholderData: keepPreviousData,
    refetchInterval: (q) =>
      q.state.data?.items.some((d) => d.certStatus === "pending") ? 30_000 : false,
  })

/** Every base domain of the workspace, or one Docker host's (the Add domain dialog's suffixes). */
export const useGetBaseDomainList = (
  workspaceId: string | undefined,
  dockerHostId?: string,
  enabled = true
) =>
  useQuery({
    queryKey: DOMAIN_QUERY_KEYS.UseGetBaseDomainList(workspaceId, dockerHostId),
    queryFn: () => baseDomainService.getList(workspaceId!, dockerHostId),
    enabled: Boolean(workspaceId) && enabled,
  })

const useInvalidateBaseDomains = () => {
  const queryClient = useQueryClient()
  return () => queryClient.invalidateQueries({ queryKey: ["UseGetBaseDomainList"] })
}

export const useCreateBaseDomain = (workspaceId?: string, options?: ActionOptions) => {
  const invalidate = useInvalidateBaseDomains()
  return useMutation({
    mutationFn: (body: CreateBaseDomainRequest) => baseDomainService.create(workspaceId!, body),
    onSuccess: invalidate,
    meta: options?.meta,
  })
}

export const useUpdateBaseDomain = (workspaceId?: string, options?: ActionOptions) => {
  const invalidate = useInvalidateBaseDomains()
  return useMutation({
    mutationFn: ({ id, body }: { id: string; body: UpdateBaseDomainRequest }) =>
      baseDomainService.update(workspaceId!, id, body),
    onSuccess: invalidate,
    meta: options?.meta,
  })
}

export const useDeleteBaseDomain = (workspaceId?: string, options?: ActionOptions) => {
  const invalidate = useInvalidateBaseDomains()
  return useMutation({
    mutationFn: (id: string) => baseDomainService.remove(workspaceId!, id),
    onSuccess: invalidate,
    meta: options?.meta,
  })
}

export const useCheckBaseDomain = (workspaceId?: string, options?: ActionOptions) => {
  const invalidate = useInvalidateBaseDomains()
  return useMutation({
    mutationFn: (id: string) => baseDomainService.check(workspaceId!, id),
    onSuccess: invalidate,
    meta: options?.meta,
  })
}

/** TimeOps' own domain (stored state, no SSH); polled while its route (5 s) or certificate (30 s) is pending. */
export const useGetInstanceDomain = (workspaceId: string | undefined, enabled = true) =>
  useQuery({
    queryKey: DOMAIN_QUERY_KEYS.UseGetInstanceDomain(workspaceId),
    queryFn: () => instanceDomainService.get(workspaceId!),
    enabled: Boolean(workspaceId) && enabled,
    refetchInterval: (q) => {
      const domain = q.state.data?.domain
      if (domain?.routeStatus === "pending") return 5_000
      return domain?.certStatus === "pending" ? 30_000 : false
    },
  })

const useInvalidateInstanceDomain = () => {
  const queryClient = useQueryClient()
  return () =>
    Promise.all([
      queryClient.invalidateQueries({ queryKey: ["UseGetInstanceDomain"] }),
      queryClient.invalidateQueries({ queryKey: ["UseGetDomainList"] }),
      queryClient.invalidateQueries({ queryKey: ["UseGetDockerDomainList"] }),
    ])
}

export const useSetInstanceDomain = (workspaceId?: string, options?: ActionOptions) => {
  const invalidate = useInvalidateInstanceDomain()
  return useMutation({
    mutationFn: (body: SetInstanceDomainRequest) => instanceDomainService.set(workspaceId!, body),
    onSuccess: invalidate,
    meta: options?.meta,
  })
}

export const useDeleteInstanceDomain = (workspaceId?: string, options?: ActionOptions) => {
  const invalidate = useInvalidateInstanceDomain()
  return useMutation({
    mutationFn: () => instanceDomainService.remove(workspaceId!),
    onSuccess: invalidate,
    meta: options?.meta,
  })
}
