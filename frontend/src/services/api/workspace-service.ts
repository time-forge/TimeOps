import type { ApiResponse } from "@/@types/common"
import type { Workspace } from "@/@types/models"
import { api } from "@/lib/api"
import { unwrapApiResponse } from "@/lib/api-response"

export const workspaceService = {
  getList: () =>
    api.get<ApiResponse<Workspace[]>>("/v1/workspaces").then((res) => unwrapApiResponse(res.data)),
}
