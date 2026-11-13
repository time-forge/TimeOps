import { useInfiniteQuery } from "@tanstack/react-query"

import type { AuditEventQuery } from "@/@types/models"
import { auditService } from "@/services/api/audit-service"

type AuditFilters = Omit<AuditEventQuery, "cursor" | "from" | "to"> & {
  /** The range: the last N days, counted when the first page loads. */
  days: number
}

const DAY_MS = 24 * 60 * 60 * 1000

export const AUDIT_QUERY_KEYS = {
  UseGetAuditEvents: (workspaceId?: string, filters?: AuditFilters) => [
    "UseGetAuditEvents",
    workspaceId,
    filters,
  ],
}

/** Pages of audit events for the filters; "Load more" fetches the next (older) page with the cursor. */
export const useGetAuditEvents = (workspaceId?: string, filters?: AuditFilters) =>
  useInfiniteQuery({
    queryKey: AUDIT_QUERY_KEYS.UseGetAuditEvents(workspaceId, filters),
    queryFn: ({ pageParam }) => {
      const { days = 7, ...rest } = filters ?? {}
      return auditService.getPage(workspaceId!, {
        ...rest,
        from: new Date(Date.now() - days * DAY_MS).toISOString(),
        cursor: pageParam ?? undefined,
      })
    },
    initialPageParam: null as string | null,
    getNextPageParam: (last) => last.nextCursor ?? null,
    enabled: Boolean(workspaceId),
  })
