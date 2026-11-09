import { clusters } from "@/mocks/data"
import { delay } from "@/mocks/delay"

export const mockClusterService = {
  getList: async () => {
    await delay()
    return clusters
  },
  getById: async (clusterId: string) => {
    await delay()
    const cluster = clusters.find((c) => c.id === clusterId)
    if (!cluster) throw new Error(`Cluster '${clusterId}' not found.`)
    return cluster
  },
}
