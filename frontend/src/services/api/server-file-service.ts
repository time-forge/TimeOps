import type { ApiResponse } from "@/@types/common"
import type {
  CreateServerDirectoryRequest,
  DeleteServerFileRequest,
  RenameServerFileRequest,
  ServerDirectory,
  UploadServerFileResult,
} from "@/@types/models"
import { api } from "@/lib/api"
import { unwrapApiResponse } from "@/lib/api-response"

const filesUrl = (workspaceId: string, serverId: string) =>
  `/v1/workspaces/${workspaceId}/servers/${serverId}/files`

export type UploadTarget = { directory: string; name: string; overwrite: boolean }

export const serverFileService = {
  /** No path: the login user's home. */
  list: (workspaceId: string, serverId: string, path?: string) =>
    api
      .get<ApiResponse<ServerDirectory>>(filesUrl(workspaceId, serverId), { params: { path } })
      .then((res) => unwrapApiResponse(res.data)),
  createDirectory: async (
    workspaceId: string,
    serverId: string,
    request: CreateServerDirectoryRequest
  ): Promise<void> => {
    await api.post(`${filesUrl(workspaceId, serverId)}/directories`, request)
  },
  rename: async (
    workspaceId: string,
    serverId: string,
    request: RenameServerFileRequest
  ): Promise<void> => {
    await api.post(`${filesUrl(workspaceId, serverId)}/rename`, request)
  },
  remove: async (
    workspaceId: string,
    serverId: string,
    request: DeleteServerFileRequest
  ): Promise<void> => {
    await api.post(`${filesUrl(workspaceId, serverId)}/delete`, request)
  },
  checkDownload: async (workspaceId: string, serverId: string, path: string): Promise<void> => {
    await api.get(`${filesUrl(workspaceId, serverId)}/content/check`, { params: { path } })
  },
  /** For the browser's own download (it streams to disk): not an axios call, so with the full path. */
  downloadUrl: (workspaceId: string, serverId: string, path: string) =>
    api.getUri({ url: `${filesUrl(workspaceId, serverId)}/content`, params: { path } }),
  upload: (
    workspaceId: string,
    serverId: string,
    file: File,
    target: UploadTarget,
    options: { signal: AbortSignal; onProgress: (sentBytes: number) => void }
  ) =>
    api
      .put<ApiResponse<UploadServerFileResult>>(
        `${filesUrl(workspaceId, serverId)}/content`,
        file,
        {
          params: target,
          headers: { "Content-Type": "application/octet-stream" },
          signal: options.signal,
          onUploadProgress: (event) => options.onProgress(event.loaded),
        }
      )
      .then((res) => unwrapApiResponse(res.data)),
}
