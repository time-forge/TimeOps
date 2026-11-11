import { createFileRoute } from "@tanstack/react-router"
import { Layers } from "lucide-react"

import { ChipList, Mono, ReadyCell } from "@/components/cluster-resources/cells"
import { ResourceListPage } from "@/components/cluster-resources/resource-list-page"
import { useWorkloadActions } from "@/components/cluster-resources/workload-actions"
import { readyTone } from "@/lib/cluster-resource"

export const Route = createFileRoute("/_app/clusters/$clusterId/deployments")({
  component: DeploymentsPage,
})

function DeploymentsPage() {
  const { clusterId } = Route.useParams()
  const actions = useWorkloadActions(clusterId, "deployments")

  return (
    <>
      <ResourceListPage
        kind="deployments"
        title="Deployments"
        description="Stateless workloads: scale them, roll them, edit their manifests."
        icon={Layers}
        tone={(d) => readyTone(d.readyReplicas, d.replicas)}
        searchText={(d) => d.images.join(" ")}
        columns={[
          {
            id: "ready",
            header: "Ready",
            cell: (d) => <ReadyCell ready={d.readyReplicas} total={d.replicas} />,
            sort: (d) => d.readyReplicas / Math.max(1, d.replicas),
          },
          {
            id: "updated",
            header: "Up-to-date",
            cell: (d) => <Mono>{d.updatedReplicas}</Mono>,
            sort: (d) => d.updatedReplicas,
          },
          {
            id: "available",
            header: "Available",
            cell: (d) => <Mono>{d.availableReplicas}</Mono>,
            sort: (d) => d.availableReplicas,
          },
          { id: "images", header: "Images", cell: (d) => <ChipList items={d.images} max={2} /> },
          { id: "strategy", header: "Strategy", cell: (d) => <Mono muted>{d.strategy}</Mono> },
        ]}
        rowActions={(d) => actions.buttons(d.meta, d.replicas)}
      />
      {actions.dialogs}
    </>
  )
}
