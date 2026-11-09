import type { ApiResponse } from "@/@types/common"
import type { Server } from "@/@types/models"
import { api } from "@/lib/api"
import { unwrapApiResponse } from "@/lib/api-response"
import { useMocks } from "@/lib/env"
import { mockServerService } from "@/mocks/services/server-service"

const baseUrl = "/v1/servers"

const httpServerService = {
  getList: () => api.get<ApiResponse<Server[]>>(baseUrl).then((res) => unwrapApiResponse(res.data)),
}

export type ServerService = typeof httpServerService

export const serverService: ServerService = useMocks ? mockServerService : httpServerService
