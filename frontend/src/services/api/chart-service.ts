import type { ApiResponse } from "@/@types/common"
import type { ChartDetail, ChartList, ChartRepositories } from "@/@types/models"
import { api } from "@/lib/api"
import { unwrapApiResponse } from "@/lib/api-response"

const chartsUrl = (workspaceId: string) => `/v1/workspaces/${workspaceId}/charts`

/** Public Helm repositories read by URL (docs/api/charts.md); nothing is saved. */
export const chartService = {
  getRepositories: (workspaceId: string) =>
    api
      .get<ApiResponse<ChartRepositories>>(`${chartsUrl(workspaceId)}/repositories`)
      .then((res) => unwrapApiResponse(res.data).repositories),
  getList: (workspaceId: string, repo: string, refresh = false) =>
    api
      .get<ApiResponse<ChartList>>(chartsUrl(workspaceId), {
        params: { repo, ...(refresh ? { refresh: true } : {}) },
      })
      .then((res) => unwrapApiResponse(res.data)),
  getDetail: (workspaceId: string, repo: string, name: string, version?: string) =>
    api
      .get<ApiResponse<ChartDetail>>(`${chartsUrl(workspaceId)}/${encodeURIComponent(name)}`, {
        params: { repo, ...(version ? { version } : {}) },
      })
      .then((res) => unwrapApiResponse(res.data)),
}
