import { createFileRoute } from "@tanstack/react-router"
import { Server } from "lucide-react"

import { ChipList, Mono, StatusPill, UsageCell } from "@/components/cluster-resources/cells"
import { ResourceListPage } from "@/components/cluster-resources/resource-list-page"
import { ToneBadge } from "@/components/shared/status"
import { formatCpu, formatMemory } from "@/lib/cluster-resource"

export const Route = createFileRoute("/_app/clusters/$clusterId/nodes")({
  component: NodesPage,
})

/** Read-only in v1 (cordon / drain later). */
function NodesPage() {
  return (
    <ResourceListPage
      kind="nodes"
      title="Nodes"
      description="Machines of the cluster with their capacity and current usage."
      icon={Server}
      tone={(n) => (n.ready ? "success" : "danger")}
      searchText={(n) => `${n.roles.join(" ")} ${n.internalIp ?? ""} ${n.kubeletVersion ?? ""}`}
      metricsNote
      columns={[
        {
          id: "status",
          header: "Status",
          cell: (n) => (
            <div className="flex items-center gap-1.5">
              <StatusPill tone={n.ready ? "success" : "danger"}>
                {n.ready ? "Ready" : "NotReady"}
              </StatusPill>
              {n.unschedulable && <ToneBadge tone="warning">cordoned</ToneBadge>}
            </div>
          ),
          sort: (n) => (n.ready ? 1 : 0),
        },
        { id: "roles", header: "Roles", cell: (n) => <ChipList items={n.roles} /> },
        {
          id: "version",
          header: "Version",
          cell: (n) => <Mono>{n.kubeletVersion}</Mono>,
          sort: (n) => n.kubeletVersion ?? "",
        },
        {
          id: "ip",
          header: "Internal IP / OS",
          cell: (n) => (
            <div>
              <Mono>{n.internalIp}</Mono>
              <div className="max-w-40 truncate text-[10px] text-muted-foreground">
                {n.osImage ?? "—"}
              </div>
            </div>
          ),
        },
        {
          id: "capacity",
          header: "Capacity",
          cell: (n) => (
            <Mono muted>
              {formatCpu(n.cpuCapacityMillicores)} CPU · {formatMemory(n.memoryCapacityBytes)}
            </Mono>
          ),
        },
        {
          id: "usage",
          header: "CPU / Memory",
          cell: (n) => (
            <UsageCell
              cpu={n.cpuUsageMillicores}
              memory={n.memoryUsageBytes}
              cpuCapacity={n.cpuCapacityMillicores}
              memoryCapacity={n.memoryCapacityBytes}
            />
          ),
          sort: (n) => n.cpuUsageMillicores ?? -1,
        },
        {
          id: "pods",
          header: "Pods",
          cell: (n) => (
            <Mono>
              {n.podCount}
              {n.podCapacity ? `/${n.podCapacity}` : ""}
            </Mono>
          ),
          sort: (n) => n.podCount,
        },
      ]}
    />
  )
}
