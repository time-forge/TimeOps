import { createFileRoute } from "@tanstack/react-router"
import { Repeat } from "lucide-react"

import { ChipList, Mono, ReadyCell } from "@/components/cluster-resources/cells"
import { ResourceListPage } from "@/components/cluster-resources/resource-list-page"
import { useWorkloadActions } from "@/components/cluster-resources/workload-actions"
import { readyTone } from "@/lib/cluster-resource"

export const Route = createFileRoute("/_app/clusters/$clusterId/daemonsets")({
  component: DaemonSetsPage,
})

function DaemonSetsPage() {
  const { clusterId } = Route.useParams()
  const actions = useWorkloadActions(clusterId, "daemonsets")

  return (
    <>
      <ResourceListPage
        kind="daemonsets"
        title="DaemonSets"
        description="One pod per node: agents, log shippers, network plugins."
        icon={Repeat}
        tone={(d) => readyTone(d.ready, d.desired)}
        searchText={(d) => d.images.join(" ")}
        columns={[
          {
            id: "desired",
            header: "Desired",
            cell: (d) => <Mono>{d.desired}</Mono>,
            sort: (d) => d.desired,
          },
          {
            id: "current",
            header: "Current",
            cell: (d) => <Mono>{d.current}</Mono>,
            sort: (d) => d.current,
          },
          {
            id: "ready",
            header: "Ready",
            cell: (d) => <ReadyCell ready={d.ready} total={d.desired} />,
            sort: (d) => d.ready / Math.max(1, d.desired),
          },
          {
            id: "available",
            header: "Available",
            cell: (d) => <Mono>{d.available}</Mono>,
            sort: (d) => d.available,
          },
          { id: "images", header: "Images", cell: (d) => <ChipList items={d.images} max={2} /> },
        ]}
        rowActions={(d) => actions.buttons(d.meta)}
      />
      {actions.dialogs}
    </>
  )
}
