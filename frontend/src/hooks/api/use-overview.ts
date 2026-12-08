import { useQuery } from "@tanstack/react-query"

import { overviewService } from "@/services/api/overview-service"

export const OVERVIEW_QUERY_KEYS = {
  UseGetOverview: (workspaceId?: string) => ["UseGetOverview", workspaceId],
}

export const useGetOverview = (workspaceId?: string) =>
  useQuery({
    queryKey: OVERVIEW_QUERY_KEYS.UseGetOverview(workspaceId),
    queryFn: () => overviewService.get(workspaceId!),
    enabled: Boolean(workspaceId),
  })
