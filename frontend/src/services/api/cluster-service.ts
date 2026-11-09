import type { ApiResponse } from "@/@types/common"
import type { Cluster } from "@/@types/models"
import { api } from "@/lib/api"
import { unwrapApiResponse } from "@/lib/api-response"
import { useMocks } from "@/lib/env"
import { mockClusterService } from "@/mocks/services/cluster-service"

const baseUrl = "/v1/clusters"

const httpClusterService = {
  getList: () =>
    api.get<ApiResponse<Cluster[]>>(baseUrl).then((res) => unwrapApiResponse(res.data)),
  getById: (clusterId: string) =>
    api
      .get<ApiResponse<Cluster>>(`${baseUrl}/${clusterId}`)
      .then((res) => unwrapApiResponse(res.data)),
}

export type ClusterService = typeof httpClusterService

export const clusterService: ClusterService = useMocks ? mockClusterService : httpClusterService
