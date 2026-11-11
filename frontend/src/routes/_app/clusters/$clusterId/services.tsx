import { createFileRoute } from "@tanstack/react-router"
import { Network } from "lucide-react"

import { ChipList, Mono } from "@/components/cluster-resources/cells"
import { ResourceListPage } from "@/components/cluster-resources/resource-list-page"
import { ToneBadge } from "@/components/shared/status"

export const Route = createFileRoute("/_app/clusters/$clusterId/services")({
  component: ServicesPage,
})

function ServicesPage() {
  return (
    <ResourceListPage
      kind="services"
      title="Services"
      description="Stable addresses in front of pods: cluster IPs, node ports and load balancers."
      icon={Network}
      searchText={(s) => `${s.type ?? ""} ${s.clusterIp ?? ""} ${s.externalIps.join(" ")}`}
      columns={[
        {
          id: "type",
          header: "Type",
          cell: (s) => (
            <ToneBadge tone={s.type === "LoadBalancer" ? "info" : "muted"}>
              {s.type ?? "—"}
            </ToneBadge>
          ),
          sort: (s) => s.type ?? "",
        },
        { id: "clusterIp", header: "Cluster IP", cell: (s) => <Mono>{s.clusterIp}</Mono> },
        {
          id: "ports",
          header: "Ports",
          cell: (s) => (
            <ChipList
              items={s.ports.map(
                (p) =>
                  `${p.port}${p.nodePort ? `:${p.nodePort}` : ""}${p.targetPort ? `→${p.targetPort}` : ""}/${p.protocol}`
              )}
            />
          ),
        },
        {
          id: "external",
          header: "External IP",
          cell: (s) => <ChipList items={s.externalIps} max={2} />,
        },
      ]}
    />
  )
}
