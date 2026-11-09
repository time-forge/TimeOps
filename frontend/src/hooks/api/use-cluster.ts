import { useQuery } from "@tanstack/react-query"

import { clusterService } from "@/services/api/cluster-service"

export const CLUSTER_QUERY_KEYS = {
  UseGetClusterList: () => ["UseGetClusterList"],
  UseGetClusterById: (clusterId: string) => ["UseGetClusterById", clusterId],
}

export const useGetClusterList = () =>
  useQuery({
    queryKey: CLUSTER_QUERY_KEYS.UseGetClusterList(),
    queryFn: clusterService.getList,
  })

export const useGetClusterById = (clusterId: string) =>
  useQuery({
    queryKey: CLUSTER_QUERY_KEYS.UseGetClusterById(clusterId),
    queryFn: () => clusterService.getById(clusterId),
    enabled: Boolean(clusterId),
  })
