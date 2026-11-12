import type { ApiResponse } from "@/@types/common"
import type {
  App,
  AppListQuery,
  AppPage,
  AppResourceTree,
  AppRun,
  AppRunDetail,
  AppRunListQuery,
  AppRunPage,
  CreateAppRequest,
  RunLogLine,
  StartAppRunRequest,
  UpdateAppRequest,
} from "@/@types/models"
import { api } from "@/lib/api"
import { unwrapApiResponse } from "@/lib/api-response"

const appsUrl = (workspaceId: string) => `/v1/workspaces/${workspaceId}/applications`
const runsUrl = (workspaceId: string) => `/v1/workspaces/${workspaceId}/application-runs`

export const appService = {
  getList: (workspaceId: string, query: AppListQuery) =>
    api
      .get<ApiResponse<AppPage>>(appsUrl(workspaceId), { params: query })
      .then((res) => unwrapApiResponse(res.data)),
  getById: (workspaceId: string, appId: string) =>
    api
      .get<ApiResponse<App>>(`${appsUrl(workspaceId)}/${appId}`)
      .then((res) => unwrapApiResponse(res.data)),
  create: (workspaceId: string, request: CreateAppRequest) =>
    api
      .post<ApiResponse<App>>(appsUrl(workspaceId), request)
      .then((res) => unwrapApiResponse(res.data)),
  update: (workspaceId: string, appId: string, request: UpdateAppRequest) =>
    api
      .put<ApiResponse<App>>(`${appsUrl(workspaceId)}/${appId}`, request)
      .then((res) => unwrapApiResponse(res.data)),
  /** The application's objects read live, with their children and health (nothing stored). */
  getResources: (workspaceId: string, appId: string) =>
    api
      .get<ApiResponse<AppResourceTree>>(`${appsUrl(workspaceId)}/${appId}/resources`)
      .then((res) => unwrapApiResponse(res.data)),
  /** `forget`: remove it from TimeOps without touching the cluster. */
  remove: async (workspaceId: string, appId: string, forget: boolean): Promise<void> => {
    await api.delete(`${appsUrl(workspaceId)}/${appId}`, {
      params: forget ? { forget } : undefined,
    })
  },
}

export const appRunService = {
  start: (workspaceId: string, appId: string, request: StartAppRunRequest) =>
    api
      .post<ApiResponse<AppRun>>(`${appsUrl(workspaceId)}/${appId}/runs`, request)
      .then((res) => unwrapApiResponse(res.data)),
  getList: (workspaceId: string, query: AppRunListQuery) =>
    api
      .get<ApiResponse<AppRunPage>>(runsUrl(workspaceId), { params: query })
      .then((res) => unwrapApiResponse(res.data)),
  getById: (workspaceId: string, runId: string) =>
    api
      .get<ApiResponse<AppRunDetail>>(`${runsUrl(workspaceId)}/${runId}`)
      .then((res) => unwrapApiResponse(res.data)),
  getLogs: (workspaceId: string, runId: string, afterSeq: number) =>
    api
      .get<ApiResponse<RunLogLine[]>>(`${runsUrl(workspaceId)}/${runId}/logs`, {
        params: { afterSeq },
      })
      .then((res) => unwrapApiResponse(res.data)),
  cancel: (workspaceId: string, runId: string) =>
    api
      .post<ApiResponse<AppRun>>(`${runsUrl(workspaceId)}/${runId}/cancel`)
      .then((res) => unwrapApiResponse(res.data)),
}
