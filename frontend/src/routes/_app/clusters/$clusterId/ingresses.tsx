import { createFileRoute } from "@tanstack/react-router"
import { Globe, Lock } from "lucide-react"

import { ChipList, Mono } from "@/components/cluster-resources/cells"
import { ResourceListPage } from "@/components/cluster-resources/resource-list-page"

export const Route = createFileRoute("/_app/clusters/$clusterId/ingresses")({
  component: IngressesPage,
})

function IngressesPage() {
  return (
    <ResourceListPage
      kind="ingresses"
      title="Ingresses"
      description="HTTP routes from host names to services."
      icon={Globe}
      searchText={(i) => `${i.hosts.join(" ")} ${i.className ?? ""}`}
      columns={[
        { id: "hosts", header: "Hosts", cell: (i) => <ChipList items={i.hosts} /> },
        { id: "address", header: "Address", cell: (i) => <ChipList items={i.addresses} max={2} /> },
        {
          id: "class",
          header: "Class",
          cell: (i) => <Mono muted>{i.className}</Mono>,
          sort: (i) => i.className ?? "",
        },
        {
          id: "tls",
          header: "TLS",
          cell: (i) =>
            i.tls ? (
              <Lock className="size-3.5 text-success" aria-label="TLS" />
            ) : (
              <span className="text-muted-foreground">—</span>
            ),
          sort: (i) => (i.tls ? 1 : 0),
        },
      ]}
    />
  )
}
