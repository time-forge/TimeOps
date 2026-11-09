import type { ApiResponse } from "@/@types/common"
import type { KubeEvent, KubeNode, Pod } from "@/@types/models"
import { api } from "@/lib/api"
import { unwrapApiResponse } from "@/lib/api-response"
import { useMocks } from "@/lib/env"
import { mockKubeService } from "@/mocks/services/kube-service"

// Kubernetes resources of one cluster, read through the Api (which talks to the cluster's API server).
const clusterUrl = (clusterId: string) => `/v1/clusters/${clusterId}`

const httpKubeService = {
  getNamespaces: (clusterId: string) =>
    api
      .get<ApiResponse<string[]>>(`${clusterUrl(clusterId)}/namespaces`)
      .then((res) => unwrapApiResponse(res.data)),
  getNodes: (clusterId: string) =>
    api
      .get<ApiResponse<KubeNode[]>>(`${clusterUrl(clusterId)}/nodes`)
      .then((res) => unwrapApiResponse(res.data)),
  getPods: (clusterId: string, namespace?: string) =>
    api
      .get<ApiResponse<Pod[]>>(`${clusterUrl(clusterId)}/pods`, { params: { namespace } })
      .then((res) => unwrapApiResponse(res.data)),
  getEvents: (clusterId: string, namespace?: string) =>
    api
      .get<ApiResponse<KubeEvent[]>>(`${clusterUrl(clusterId)}/events`, { params: { namespace } })
      .then((res) => unwrapApiResponse(res.data)),
}

export type KubeService = typeof httpKubeService

export const kubeService: KubeService = useMocks ? mockKubeService : httpKubeService
