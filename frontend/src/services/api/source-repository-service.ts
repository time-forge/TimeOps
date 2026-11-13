import type { ApiResponse } from "@/@types/common"
import type {
  CreateSourceRepositoryRequest,
  SourceRepository,
  SourceTestResult,
  TestSourceConnectionRequest,
  TestSourceRepositoryRequest,
  UpdateSourceRepositoryRequest,
} from "@/@types/models"
import { api } from "@/lib/api"
import { unwrapApiResponse } from "@/lib/api-response"

const repositoriesUrl = (workspaceId: string) => `/v1/workspaces/${workspaceId}/source-repositories`

/** Git repositories of a workspace (docs/api/source-repositories.md). Tokens are write-only. */
export const sourceRepositoryService = {
  getList: (workspaceId: string) =>
    api
      .get<ApiResponse<SourceRepository[]>>(repositoriesUrl(workspaceId))
      .then((res) => unwrapApiResponse(res.data)),
  create: (workspaceId: string, request: CreateSourceRepositoryRequest) =>
    api
      .post<ApiResponse<SourceRepository>>(repositoriesUrl(workspaceId), request)
      .then((res) => unwrapApiResponse(res.data)),
  update: (workspaceId: string, repositoryId: string, request: UpdateSourceRepositoryRequest) =>
    api
      .put<ApiResponse<SourceRepository>>(
        `${repositoriesUrl(workspaceId)}/${repositoryId}`,
        request
      )
      .then((res) => unwrapApiResponse(res.data)),
  remove: async (workspaceId: string, repositoryId: string): Promise<void> => {
    await api.delete(`${repositoriesUrl(workspaceId)}/${repositoryId}`)
  },
  /** A failed test is a result (`ok: false`), not an error. */
  test: (workspaceId: string, repositoryId: string, request: TestSourceRepositoryRequest) =>
    api
      .post<ApiResponse<SourceTestResult>>(
        `${repositoriesUrl(workspaceId)}/${repositoryId}/test`,
        request
      )
      .then((res) => unwrapApiResponse(res.data)),
  testConnection: (workspaceId: string, request: TestSourceConnectionRequest) =>
    api
      .post<ApiResponse<SourceTestResult>>(`${repositoriesUrl(workspaceId)}/test`, request)
      .then((res) => unwrapApiResponse(res.data)),
}
