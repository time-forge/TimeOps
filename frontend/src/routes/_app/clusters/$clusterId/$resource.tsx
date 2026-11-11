import { createFileRoute, notFound } from "@tanstack/react-router"

import { ComingWithClusterResources } from "@/components/clusters/coming-soon"
import { findClusterPage } from "@/config/navigation"

// Cluster pages listed in the navigation that do not have their own route file yet.
export const Route = createFileRoute("/_app/clusters/$clusterId/$resource")({
  beforeLoad: ({ params }) => {
    if (!findClusterPage(params.resource)) throw notFound()
  },
  component: ClusterResourcePlaceholder,
})

function ClusterResourcePlaceholder() {
  const { resource } = Route.useParams()
  return <ComingWithClusterResources title={findClusterPage(resource)?.title ?? resource} />
}
