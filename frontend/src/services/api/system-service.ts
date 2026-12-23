import type { ApiResponse } from "@/@types/common"
import type { SystemInfo } from "@/@types/models"
import { api } from "@/lib/api"
import { unwrapApiResponse } from "@/lib/api-response"

export const systemService = {
  getInfo: () =>
    api.get<ApiResponse<SystemInfo>>("/v1/system").then((res) => unwrapApiResponse(res.data)),
}
