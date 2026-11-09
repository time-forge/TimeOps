import { useParams } from "@tanstack/react-router"

/** The cluster id when the current route is inside /clusters/$clusterId, otherwise undefined (global level). */
export function useClusterContext(): string | undefined {
  return useParams({ strict: false }).clusterId
}
