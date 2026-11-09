import { useQuery } from "@tanstack/react-query"

import { kubeService } from "@/services/api/kube-service"

export const KUBE_QUERY_KEYS = {
  UseGetNamespaces: (clusterId: string) => ["UseGetNamespaces", clusterId],
  UseGetNodes: (clusterId: string) => ["UseGetNodes", clusterId],
  UseGetPods: (clusterId: string, namespace?: string) => ["UseGetPods", clusterId, namespace ?? ""],
  UseGetEvents: (clusterId: string, namespace?: string) => [
    "UseGetEvents",
    clusterId,
    namespace ?? "",
  ],
}

export const useGetNamespaces = (clusterId: string) =>
  useQuery({
    queryKey: KUBE_QUERY_KEYS.UseGetNamespaces(clusterId),
    queryFn: () => kubeService.getNamespaces(clusterId),
  })

export const useGetNodes = (clusterId: string) =>
  useQuery({
    queryKey: KUBE_QUERY_KEYS.UseGetNodes(clusterId),
    queryFn: () => kubeService.getNodes(clusterId),
  })

export const useGetPods = (clusterId: string, namespace?: string) =>
  useQuery({
    queryKey: KUBE_QUERY_KEYS.UseGetPods(clusterId, namespace),
    queryFn: () => kubeService.getPods(clusterId, namespace),
  })

export const useGetEvents = (clusterId: string, namespace?: string) =>
  useQuery({
    queryKey: KUBE_QUERY_KEYS.UseGetEvents(clusterId, namespace),
    queryFn: () => kubeService.getEvents(clusterId, namespace),
  })
