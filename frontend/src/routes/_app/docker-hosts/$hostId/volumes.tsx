import { createFileRoute } from "@tanstack/react-router"
import { HardDrive } from "lucide-react"

import { DockerVolumesTab } from "@/components/docker/docker-volumes-tab"
import { ListPage } from "@/components/shared/data-list"
import { PageHeader } from "@/components/shared/page-header"
import { useGetDockerHostList } from "@/hooks/api/use-docker"
import { useWorkspaceId } from "@/hooks/use-workspace-id"

export const Route = createFileRoute("/_app/docker-hosts/$hostId/volumes")({
  component: DockerHostVolumesPage,
})

/** Every volume of the Docker host, with who owns it (the app page's Volumes table, host-wide). */
function DockerHostVolumesPage() {
  const { hostId } = Route.useParams()
  const workspaceId = useWorkspaceId()
  const host = useGetDockerHostList(workspaceId).data?.find((h) => h.id === hostId)

  return (
    <ListPage className="pb-6">
      <PageHeader
        icon={<HardDrive className="size-6 text-primary" />}
        title="Volumes"
        description="Where containers keep their data. Back one up, or delete one no container uses."
      />
      {workspaceId && (
        <DockerVolumesTab workspaceId={workspaceId} hostId={hostId} hostName={host?.name ?? null} />
      )}
    </ListPage>
  )
}
