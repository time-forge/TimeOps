import type { ApiResponse } from "@/@types/common"
import type {
  CreateDockerAppRequest,
  CreateDockerHostRequest,
  DockerApp,
  DockerAppListQuery,
  DockerAppPage,
  DockerAppRun,
  DockerAppRunDetail,
  DockerAppRunListQuery,
  DockerAppRunPage,
  DockerContainerLog,
  DockerContainerLogQuery,
  DockerHost,
  DockerTemplate,
  DockerTemplateValue,
  RunLogLine,
  StartDockerAppRunRequest,
  UpdateDockerAppRequest,
} from "@/@types/models"
import { api } from "@/lib/api"
import { unwrapApiResponse } from "@/lib/api-response"

const hostsUrl = (workspaceId: string) => `/v1/workspaces/${workspaceId}/docker-hosts`
const appsUrl = (workspaceId: string) => `/v1/workspaces/${workspaceId}/docker-apps`
const runsUrl = (workspaceId: string) => `/v1/workspaces/${workspaceId}/docker-app-runs`

export const dockerHostService = {
  getList: (workspaceId: string) =>
    api
      .get<ApiResponse<DockerHost[]>>(hostsUrl(workspaceId))
      .then((res) => unwrapApiResponse(res.data)),
  create: (workspaceId: string, request: CreateDockerHostRequest) =>
    api
      .post<ApiResponse<DockerHost>>(hostsUrl(workspaceId), request)
      .then((res) => unwrapApiResponse(res.data)),
  /** Connects over SSH and reads the Docker and compose versions. */
  check: (workspaceId: string, hostId: string) =>
    api
      .post<ApiResponse<DockerHost>>(`${hostsUrl(workspaceId)}/${hostId}/check`)
      .then((res) => unwrapApiResponse(res.data)),
  remove: async (workspaceId: string, hostId: string): Promise<void> => {
    await api.delete(`${hostsUrl(workspaceId)}/${hostId}`)
  },
}

export const dockerAppService = {
  getList: (workspaceId: string, query: DockerAppListQuery) =>
    api
      .get<ApiResponse<DockerAppPage>>(appsUrl(workspaceId), { params: query })
      .then((res) => unwrapApiResponse(res.data)),
  getById: (workspaceId: string, appId: string) =>
    api
      .get<ApiResponse<DockerApp>>(`${appsUrl(workspaceId)}/${appId}`)
      .then((res) => unwrapApiResponse(res.data)),
  create: (workspaceId: string, request: CreateDockerAppRequest) =>
    api
      .post<ApiResponse<DockerApp>>(appsUrl(workspaceId), request)
      .then((res) => unwrapApiResponse(res.data)),
  update: (workspaceId: string, appId: string, request: UpdateDockerAppRequest) =>
    api
      .put<ApiResponse<DockerApp>>(`${appsUrl(workspaceId)}/${appId}`, request)
      .then((res) => unwrapApiResponse(res.data)),
  /** Reads the containers on the host now (SSH). */
  refresh: (workspaceId: string, appId: string) =>
    api
      .post<ApiResponse<DockerApp>>(`${appsUrl(workspaceId)}/${appId}/refresh`)
      .then((res) => unwrapApiResponse(res.data)),
  /** A template secret input stored on the app (audited by the Api). */
  revealTemplateValue: (workspaceId: string, appId: string, input: string) =>
    api
      .post<ApiResponse<DockerTemplateValue>>(
        `${appsUrl(workspaceId)}/${appId}/template-values/${encodeURIComponent(input)}/reveal`
      )
      .then((res) => unwrapApiResponse(res.data)),
  /** `forget`: remove it from TimeOps without touching the host. */
  remove: async (workspaceId: string, appId: string, forget: boolean): Promise<void> => {
    await api.delete(`${appsUrl(workspaceId)}/${appId}`, {
      params: forget ? { forget } : undefined,
    })
  },
}

export const dockerAppRunService = {
  start: (workspaceId: string, appId: string, request: StartDockerAppRunRequest) =>
    api
      .post<ApiResponse<DockerAppRun>>(`${appsUrl(workspaceId)}/${appId}/runs`, request)
      .then((res) => unwrapApiResponse(res.data)),
  getList: (workspaceId: string, query: DockerAppRunListQuery) =>
    api
      .get<ApiResponse<DockerAppRunPage>>(runsUrl(workspaceId), { params: query })
      .then((res) => unwrapApiResponse(res.data)),
  getById: (workspaceId: string, runId: string) =>
    api
      .get<ApiResponse<DockerAppRunDetail>>(`${runsUrl(workspaceId)}/${runId}`)
      .then((res) => unwrapApiResponse(res.data)),
  getLogs: (workspaceId: string, runId: string, afterSeq: number) =>
    api
      .get<ApiResponse<RunLogLine[]>>(`${runsUrl(workspaceId)}/${runId}/logs`, {
        params: { afterSeq },
      })
      .then((res) => unwrapApiResponse(res.data)),
  cancel: (workspaceId: string, runId: string) =>
    api
      .post<ApiResponse<DockerAppRun>>(`${runsUrl(workspaceId)}/${runId}/cancel`)
      .then((res) => unwrapApiResponse(res.data)),
}

/** Containers of a Docker host (any container of the daemon), by name or id. */
export const dockerContainerService = {
  getLogs: (
    workspaceId: string,
    hostId: string,
    container: string,
    query: DockerContainerLogQuery
  ) =>
    api
      .get<ApiResponse<DockerContainerLog>>(
        `${hostsUrl(workspaceId)}/${hostId}/containers/${encodeURIComponent(container)}/logs`,
        { params: query }
      )
      .then((res) => unwrapApiResponse(res.data)),
}

export const dockerTemplateService = {
  getList: (workspaceId: string) =>
    api
      .get<ApiResponse<DockerTemplate[]>>(`/v1/workspaces/${workspaceId}/docker-templates`)
      .then((res) => unwrapApiResponse(res.data)),
}
