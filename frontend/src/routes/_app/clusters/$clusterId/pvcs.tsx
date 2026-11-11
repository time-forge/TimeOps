import { createFileRoute } from "@tanstack/react-router"
import { HardDrive } from "lucide-react"

import { Mono, StatusPill } from "@/components/cluster-resources/cells"
import { ResourceListPage } from "@/components/cluster-resources/resource-list-page"

export const Route = createFileRoute("/_app/clusters/$clusterId/pvcs")({
  component: PvcsPage,
})

function PvcsPage() {
  return (
    <ResourceListPage
      kind="pvcs"
      title="Volume claims"
      description="Persistent storage requested by pods."
      icon={HardDrive}
      tone={(p) => (p.phase === "Bound" ? "success" : p.phase === "Lost" ? "danger" : "warning")}
      searchText={(p) => `${p.storageClass ?? ""} ${p.volumeName ?? ""}`}
      columns={[
        {
          id: "status",
          header: "Status",
          cell: (p) => (
            <StatusPill
              tone={p.phase === "Bound" ? "success" : p.phase === "Lost" ? "danger" : "warning"}
            >
              {p.phase ?? "Unknown"}
            </StatusPill>
          ),
          sort: (p) => p.phase ?? "",
        },
        { id: "capacity", header: "Capacity", cell: (p) => <Mono>{p.capacity}</Mono> },
        {
          id: "access",
          header: "Access modes",
          cell: (p) => <Mono muted>{p.accessModes.join(", ") || "—"}</Mono>,
        },
        {
          id: "class",
          header: "Storage class",
          cell: (p) => <Mono muted>{p.storageClass}</Mono>,
          sort: (p) => p.storageClass ?? "",
        },
        { id: "volume", header: "Volume", cell: (p) => <Mono muted>{p.volumeName}</Mono> },
      ]}
    />
  )
}
