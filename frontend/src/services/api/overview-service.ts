import type { ApiResponse } from "@/@types/common"
import type { Overview } from "@/@types/models"
import { api } from "@/lib/api"
import { unwrapApiResponse } from "@/lib/api-response"

/** The Overview page, shaped by the workspace's runtime mode (docs/api/overview.md). */
export const overviewService = {
  get: (workspaceId: string) =>
    api
      .get<ApiResponse<Overview>>(`/v1/workspaces/${workspaceId}/overview`)
      .then((res) => unwrapApiResponse(res.data)),
}
