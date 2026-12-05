import type { ApiResponse } from "@/@types/common"
import type { AppHealthQuery, AppHealthRecord } from "@/@types/models"
import { api } from "@/lib/api"
import { unwrapApiResponse } from "@/lib/api-response"

const url = (workspaceId: string) => `/v1/workspaces/${workspaceId}/app-health`

/** The stored health of the workspace's applications, any kind (`GET …/app-health`). */
export const appHealthService = {
  getList: (workspaceId: string, query: AppHealthQuery) =>
    api
      .get<ApiResponse<AppHealthRecord[]>>(url(workspaceId), {
        params: query,
        // appIds=a&appIds=b (repeated), what the Api binds; not appIds[]=a.
        paramsSerializer: { indexes: null },
      })
      .then((res) => unwrapApiResponse(res.data)),
}
