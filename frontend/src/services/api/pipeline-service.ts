import type { ApiResponse } from "@/@types/common"
import type {
  Pipeline,
  PipelineDetail,
  PipelineRun,
  PipelineRunDetail,
  PipelineRunListQuery,
  PipelineRunPage,
  PipelineValidation,
} from "@/@types/models"
import { api } from "@/lib/api"
import { unwrapApiResponse } from "@/lib/api-response"

const pipelinesUrl = (workspaceId: string) => `/v1/workspaces/${workspaceId}/pipelines`
const runUrl = (workspaceId: string, runId: string) =>
  `/v1/workspaces/${workspaceId}/pipeline-runs/${runId}`

export const pipelineService = {
  getList: (workspaceId: string) =>
    api
      .get<ApiResponse<Pipeline[]>>(pipelinesUrl(workspaceId))
      .then((res) => unwrapApiResponse(res.data)),
  getById: (workspaceId: string, pipelineId: string) =>
    api
      .get<ApiResponse<PipelineDetail>>(`${pipelinesUrl(workspaceId)}/${pipelineId}`)
      .then((res) => unwrapApiResponse(res.data)),
  create: (workspaceId: string, yaml: string) =>
    api
      .post<ApiResponse<PipelineDetail>>(pipelinesUrl(workspaceId), { yaml })
      .then((res) => unwrapApiResponse(res.data)),
  update: (workspaceId: string, pipelineId: string, yaml: string) =>
    api
      .put<ApiResponse<PipelineDetail>>(`${pipelinesUrl(workspaceId)}/${pipelineId}`, { yaml })
      .then((res) => unwrapApiResponse(res.data)),
  remove: (workspaceId: string, pipelineId: string) =>
    api.delete(`${pipelinesUrl(workspaceId)}/${pipelineId}`).then(() => undefined),
  validate: (workspaceId: string, yaml: string) =>
    api
      .post<ApiResponse<PipelineValidation>>(`${pipelinesUrl(workspaceId)}/validate`, { yaml })
      .then((res) => unwrapApiResponse(res.data)),
}

export const pipelineRunService = {
  getList: (workspaceId: string, pipelineId: string, query: PipelineRunListQuery) =>
    api
      .get<ApiResponse<PipelineRunPage>>(`${pipelinesUrl(workspaceId)}/${pipelineId}/runs`, {
        params: query,
      })
      .then((res) => unwrapApiResponse(res.data)),
  getById: (workspaceId: string, runId: string) =>
    api
      .get<ApiResponse<PipelineRunDetail>>(runUrl(workspaceId, runId))
      .then((res) => unwrapApiResponse(res.data)),
  start: (workspaceId: string, pipelineId: string, confirmEnvironments: string[]) =>
    api
      .post<ApiResponse<PipelineRun>>(`${pipelinesUrl(workspaceId)}/${pipelineId}/runs`, {
        confirmEnvironments,
      })
      .then((res) => unwrapApiResponse(res.data)),
  /** A new run of only the deploy steps, with the tag `runId` built. */
  deploy: (workspaceId: string, runId: string, confirmEnvironments: string[]) =>
    api
      .post<ApiResponse<PipelineRun>>(`${runUrl(workspaceId, runId)}/deploy`, {
        confirmEnvironments,
      })
      .then((res) => unwrapApiResponse(res.data)),
  cancel: (workspaceId: string, runId: string) =>
    api
      .post<ApiResponse<PipelineRun>>(`${runUrl(workspaceId, runId)}/cancel`)
      .then((res) => unwrapApiResponse(res.data)),
}
