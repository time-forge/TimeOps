import { createFileRoute } from "@tanstack/react-router"
import { Boxes } from "lucide-react"

import { ChipList, ReadyCell } from "@/components/cluster-resources/cells"
import { ResourceListPage } from "@/components/cluster-resources/resource-list-page"
import { useWorkloadActions } from "@/components/cluster-resources/workload-actions"
import { readyTone } from "@/lib/cluster-resource"

export const Route = createFileRoute("/_app/clusters/$clusterId/statefulsets")({
  component: StatefulSetsPage,
})

function StatefulSetsPage() {
  const { clusterId } = Route.useParams()
  const actions = useWorkloadActions(clusterId, "statefulsets")

  return (
    <>
      <ResourceListPage
        kind="statefulsets"
        title="StatefulSets"
        description="Workloads with stable names and storage, such as databases."
        icon={Boxes}
        tone={(s) => readyTone(s.readyReplicas, s.replicas)}
        searchText={(s) => s.images.join(" ")}
        columns={[
          {
            id: "ready",
            header: "Ready",
            cell: (s) => <ReadyCell ready={s.readyReplicas} total={s.replicas} />,
            sort: (s) => s.readyReplicas / Math.max(1, s.replicas),
          },
          { id: "images", header: "Images", cell: (s) => <ChipList items={s.images} max={2} /> },
        ]}
        rowActions={(s) => actions.buttons(s.meta, s.replicas)}
      />
      {actions.dialogs}
    </>
  )
}
