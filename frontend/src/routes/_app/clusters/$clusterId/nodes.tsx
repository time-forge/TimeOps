import { createFileRoute } from "@tanstack/react-router"

import { ComingWithClusterResources } from "@/components/clusters/coming-soon"

export const Route = createFileRoute("/_app/clusters/$clusterId/nodes")({
  component: () => <ComingWithClusterResources title="Nodes" />,
})
