import { createFileRoute } from "@tanstack/react-router"

import { ComingWithClusterResources } from "@/components/clusters/coming-soon"

export const Route = createFileRoute("/_app/clusters/$clusterId/events")({
  component: () => <ComingWithClusterResources title="Events" />,
})
