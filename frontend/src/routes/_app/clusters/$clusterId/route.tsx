import { Outlet, createFileRoute } from "@tanstack/react-router"

import { QueryState } from "@/components/shared/query-state"
import { useGetClusterById } from "@/hooks/api/use-cluster"
import { useWorkspaceId } from "@/hooks/use-workspace-id"

export type ClusterSearch = { ns?: string }

export const Route = createFileRoute("/_app/clusters/$clusterId")({
  // The namespace filter lives in the URL so every cluster page and link keeps it.
  validateSearch: (search: Record<string, unknown>): ClusterSearch => ({
    ns: typeof search.ns === "string" && search.ns.length > 0 ? search.ns : undefined,
  }),
  component: ClusterLayout,
})

function ClusterLayout() {
  const { clusterId } = Route.useParams()
  const { isLoading, error } = useGetClusterById(useWorkspaceId(), clusterId)

  if (isLoading || error) {
    return (
      <div className="p-5">
        <QueryState isLoading={isLoading} error={error} />
      </div>
    )
  }
  return <Outlet />
}
