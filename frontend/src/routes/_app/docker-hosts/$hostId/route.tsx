import { Outlet, createFileRoute } from "@tanstack/react-router"

import { QueryState } from "@/components/shared/query-state"
import { useGetDockerHostList } from "@/hooks/api/use-docker"
import { useWorkspaceId } from "@/hooks/use-workspace-id"

export const Route = createFileRoute("/_app/docker-hosts/$hostId")({
  component: DockerHostLayout,
})

/** A Docker host's pages (containers, images, volumes) under its own sidebar menu; the host must exist. */
function DockerHostLayout() {
  const { hostId } = Route.useParams()
  const { data: hosts, isLoading, error } = useGetDockerHostList(useWorkspaceId())

  if (isLoading || error) {
    return (
      <div className="p-5">
        <QueryState isLoading={isLoading} error={error} />
      </div>
    )
  }
  if (!hosts?.some((h) => h.id === hostId)) {
    return <div className="p-5 text-sm text-muted-foreground">This Docker host does not exist.</div>
  }
  return <Outlet />
}
