import { keepPreviousData, useQuery } from "@tanstack/react-query"

import type { DomainListQuery } from "@/@types/models"
import { domainService } from "@/services/api/domain-service"

export const DOMAIN_QUERY_KEYS = {
  UseGetDomainList: (workspaceId?: string, query?: DomainListQuery) =>
    query ? ["UseGetDomainList", workspaceId, query] : ["UseGetDomainList", workspaceId],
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
