import type { ApiResponse } from "@/@types/common"
import type {
  Build,
  BuildDetail,
  BuildListQuery,
  BuildOptions,
  BuildPage,
  RunLogLine,
  StartBuildRequest,
} from "@/@types/models"
import { api } from "@/lib/api"
import { unwrapApiResponse } from "@/lib/api-response"

const buildsUrl = (workspaceId: string) => `/v1/workspaces/${workspaceId}/builds`

export const buildService = {
  getList: (workspaceId: string, query: BuildListQuery) =>
    api
      .get<ApiResponse<BuildPage>>(buildsUrl(workspaceId), { params: query })
      .then((res) => unwrapApiResponse(res.data)),
  getOptions: (workspaceId: string) =>
    api
      .get<ApiResponse<BuildOptions>>(`${buildsUrl(workspaceId)}/options`)
      .then((res) => unwrapApiResponse(res.data)),
  getById: (workspaceId: string, runId: string) =>
    api
      .get<ApiResponse<BuildDetail>>(`${buildsUrl(workspaceId)}/${runId}`)
      .then((res) => unwrapApiResponse(res.data)),
  getLogs: (workspaceId: string, runId: string, afterSeq: number) =>
    api
      .get<ApiResponse<RunLogLine[]>>(`${buildsUrl(workspaceId)}/${runId}/logs`, {
        params: { afterSeq },
      })
      .then((res) => unwrapApiResponse(res.data)),
  start: (workspaceId: string, request: StartBuildRequest) =>
    api
      .post<ApiResponse<Build>>(buildsUrl(workspaceId), request)
      .then((res) => unwrapApiResponse(res.data)),
  cancel: (workspaceId: string, runId: string) =>
    api
      .post<ApiResponse<Build>>(`${buildsUrl(workspaceId)}/${runId}/cancel`)
      .then((res) => unwrapApiResponse(res.data)),
  rebuild: (workspaceId: string, runId: string) =>
    api
      .post<ApiResponse<Build>>(`${buildsUrl(workspaceId)}/${runId}/rebuild`)
      .then((res) => unwrapApiResponse(res.data)),
}
