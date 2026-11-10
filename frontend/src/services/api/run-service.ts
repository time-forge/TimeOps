import type { ApiResponse } from "@/@types/common"
import type { Profile, Run, RunDetail, RunLogLine, StartRunRequest } from "@/@types/models"
import { api } from "@/lib/api"
import { unwrapApiResponse } from "@/lib/api-response"

const runsUrl = (workspaceId: string) => `/v1/workspaces/${workspaceId}/runs`

export const runService = {
  getProfiles: () =>
    api.get<ApiResponse<Profile[]>>("/v1/profiles").then((res) => unwrapApiResponse(res.data)),
  getList: (workspaceId: string) =>
    api.get<ApiResponse<Run[]>>(runsUrl(workspaceId)).then((res) => unwrapApiResponse(res.data)),
  getById: (workspaceId: string, runId: string) =>
    api
      .get<ApiResponse<RunDetail>>(`${runsUrl(workspaceId)}/${runId}`)
      .then((res) => unwrapApiResponse(res.data)),
  getLogs: (workspaceId: string, runId: string, afterSeq: number) =>
    api
      .get<ApiResponse<RunLogLine[]>>(`${runsUrl(workspaceId)}/${runId}/logs`, {
        params: { afterSeq },
      })
      .then((res) => unwrapApiResponse(res.data)),
  start: (workspaceId: string, serverId: string, request: StartRunRequest) =>
    api
      .post<ApiResponse<Run>>(`/v1/workspaces/${workspaceId}/servers/${serverId}/runs`, request)
      .then((res) => unwrapApiResponse(res.data)),
  cancel: (workspaceId: string, runId: string) =>
    api
      .post<ApiResponse<Run>>(`${runsUrl(workspaceId)}/${runId}/cancel`)
      .then((res) => unwrapApiResponse(res.data)),
}
