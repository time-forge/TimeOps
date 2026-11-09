import type { ApiResponse } from "@/@types/common"
import type { UiSettings } from "@/@types/models"
import { api } from "@/lib/api"
import { unwrapApiResponse } from "@/lib/api-response"

export const settingsService = {
  getUi: () =>
    api.get<ApiResponse<UiSettings>>("/v1/settings/ui").then((res) => unwrapApiResponse(res.data)),
}
