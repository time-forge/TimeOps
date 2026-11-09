import type { ApiResponse } from "@/@types/common"
import type { Run } from "@/@types/models"
import { api } from "@/lib/api"
import { unwrapApiResponse } from "@/lib/api-response"
import { useMocks } from "@/lib/env"
import { mockRunService } from "@/mocks/services/run-service"

const baseUrl = "/v1/runs"

const httpRunService = {
  getList: () => api.get<ApiResponse<Run[]>>(baseUrl).then((res) => unwrapApiResponse(res.data)),
}

export type RunService = typeof httpRunService

export const runService: RunService = useMocks ? mockRunService : httpRunService
