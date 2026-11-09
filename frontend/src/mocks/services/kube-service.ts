import { eventsByCluster, nodesByCluster, podsByCluster } from "@/mocks/data"
import { delay } from "@/mocks/delay"

const inNamespace = <T extends { namespace: string }>(items: T[], namespace?: string) =>
  namespace ? items.filter((item) => item.namespace === namespace) : items

export const mockKubeService = {
  getNamespaces: async (clusterId: string) => {
    await delay()
    const names = (podsByCluster[clusterId] ?? []).map((p) => p.namespace)
    return [...new Set(names)].sort()
  },
  getNodes: async (clusterId: string) => {
    await delay()
    return nodesByCluster[clusterId] ?? []
  },
  getPods: async (clusterId: string, namespace?: string) => {
    await delay()
    return inNamespace(podsByCluster[clusterId] ?? [], namespace)
  },
  getEvents: async (clusterId: string, namespace?: string) => {
    await delay()
    return inNamespace(eventsByCluster[clusterId] ?? [], namespace)
  },
}
