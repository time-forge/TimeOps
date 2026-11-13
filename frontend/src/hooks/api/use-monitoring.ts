import { useQuery } from "@tanstack/react-query"

import { monitoringService } from "@/services/api/monitoring-service"

/** Refresh period of the Monitoring page (it reads every cluster live). */
export const MONITORING_REFRESH_MS = 30_000

export const MONITORING_QUERY_KEYS = {
  UseGetMonitoringOverview: (workspaceId?: string) => ["UseGetMonitoringOverview", workspaceId],
}

export const useGetMonitoringOverview = (workspaceId?: string, live = true) =>
  useQuery({
    queryKey: MONITORING_QUERY_KEYS.UseGetMonitoringOverview(workspaceId),
    queryFn: () => monitoringService.getOverview(workspaceId!),
    enabled: Boolean(workspaceId),
    refetchInterval: live ? MONITORING_REFRESH_MS : false,
  })
