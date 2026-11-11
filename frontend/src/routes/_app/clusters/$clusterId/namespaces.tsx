import { createFileRoute } from "@tanstack/react-router"
import { FolderTree } from "lucide-react"

import { StatusPill } from "@/components/cluster-resources/cells"
import { ResourceListPage } from "@/components/cluster-resources/resource-list-page"

export const Route = createFileRoute("/_app/clusters/$clusterId/namespaces")({
  component: NamespacesPage,
})

/** Read-only: TimeOps never deletes a namespace (it would delete everything in it). */
function NamespacesPage() {
  return (
    <ResourceListPage
      kind="namespaces"
      title="Namespaces"
      description="Read-only. Pick one in the filter of the other pages to narrow them."
      icon={FolderTree}
      tone={(n) => (n.phase === "Active" ? "success" : "warning")}
      columns={[
        {
          id: "status",
          header: "Status",
          cell: (n) => (
            <StatusPill tone={n.phase === "Active" ? "success" : "warning"}>
              {n.phase ?? "Unknown"}
            </StatusPill>
          ),
          sort: (n) => n.phase ?? "",
        },
      ]}
    />
  )
}
