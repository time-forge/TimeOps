import { createFileRoute, notFound } from "@tanstack/react-router"

import { PageHeader } from "@/components/shared/page-header"
import { EmptyState } from "@/components/shared/query-state"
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
  const page = findClusterPage(resource)

  return (
    <div className="space-y-5 p-5">
      <PageHeader title={page?.title ?? resource} />
      <EmptyState
        title="Not built yet"
        description="This page arrives in a later phase (see docs/ui.md). Overview, Nodes, Pods and Events work today."
      />
    </div>
  )
}
