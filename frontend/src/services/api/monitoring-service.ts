import type { ApiResponse } from "@/@types/common"
import type { MonitoringOverview } from "@/@types/models"
import { api } from "@/lib/api"
import { unwrapApiResponse } from "@/lib/api-response"

/** The Monitoring page's picture of now (docs/api/monitoring.md). */
export const monitoringService = {
  getOverview: (workspaceId: string) =>
    api
      .get<ApiResponse<MonitoringOverview>>(`/v1/workspaces/${workspaceId}/monitoring/overview`)
      .then((res) => unwrapApiResponse(res.data)),
}
