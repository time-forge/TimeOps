import { useState } from "react"
import { createFileRoute } from "@tanstack/react-router"
import { Box } from "lucide-react"

import type { PodSummary } from "@/@types/models"
import {
  ContainersCell,
  ControlledByCell,
  Mono,
  RestartsCell,
  StatusPill,
  UsageCell,
} from "@/components/cluster-resources/cells"
import { PodLogsSheet } from "@/components/cluster-resources/pod-logs-sheet"
import { ResourceListPage } from "@/components/cluster-resources/resource-list-page"
import { IconButton } from "@/components/shared/icon-button"
import { podTone } from "@/lib/cluster-resource"
import { usePodShellStore } from "@/store/pod-shell"
import { cn } from "@/lib/utils"

export const Route = createFileRoute("/_app/clusters/$clusterId/pods")({
  component: PodsPage,
})

/** Status quick filters of the reference ("ALL" plus the common states). */
const STATUS_TABS = ["All", "Running", "CrashLoopBackOff", "Pending"] as const
type StatusTab = (typeof STATUS_TABS)[number]

function PodsPage() {
  const { clusterId } = Route.useParams()
  const [tab, setTab] = useState<StatusTab>("All")
  const [logsOf, setLogsOf] = useState<PodSummary | null>(null)
  const openShell = usePodShellStore((s) => s.open)

  return (
    <>
      <ResourceListPage
        kind="pods"
        title="Pods"
        description="Workload containers with their status, restarts and resource usage."
        icon={Box}
        tone={(p) =>
          p.status === "Running" && p.readyContainers === p.totalContainers
            ? "success"
            : podTone(p.status)
        }
        subline={(p) =>
          podTone(p.status) === "danger" ? (
            <div className="mt-0.5 max-w-md truncate font-mono text-[10px] text-destructive">
              {p.status}
            </div>
          ) : null
        }
        searchText={(p) => `${p.status} ${p.nodeName ?? ""} ${p.podIp ?? ""} ${p.ownerName ?? ""}`}
        filter={tab === "All" ? undefined : (p) => p.status === tab}
        filters={(items) => (
          <div className="flex items-center rounded-xl border bg-muted/40 p-1">
            {STATUS_TABS.map((status) => (
              <button
                key={status}
                type="button"
                onClick={() => setTab(status)}
                className={cn(
                  "rounded-lg px-3 py-1 text-xs font-semibold transition-colors",
                  tab === status
                    ? "bg-primary text-primary-foreground shadow-sm"
                    : "text-muted-foreground hover:text-foreground"
                )}
              >
                {status} (
                {status === "All" ? items.length : items.filter((p) => p.status === status).length})
              </button>
            ))}
          </div>
        )}
        metricsNote
        columns={[
          {
            id: "containers",
            header: "Containers",
            cell: (p) => <ContainersCell containers={p.containerStates} />,
            sort: (p) => p.readyContainers / Math.max(1, p.totalContainers),
          },
          {
            id: "status",
            header: "Status",
            cell: (p) => <StatusPill tone={podTone(p.status)}>{p.status}</StatusPill>,
            sort: (p) => p.status,
          },
          {
            id: "restarts",
            header: "Restarts",
            cell: (p) => <RestartsCell restarts={p.restarts} />,
            sort: (p) => p.restarts,
          },
          {
            id: "controlledBy",
            header: "Controlled by",
            cell: (p) => (
              <ControlledByCell clusterId={clusterId} kind={p.ownerKind} name={p.ownerName} />
            ),
            sort: (p) => p.ownerKind ?? "",
          },
          {
            id: "qos",
            header: "QoS",
            cell: (p) => <Mono muted>{p.qosClass}</Mono>,
            sort: (p) => p.qosClass ?? "",
          },
          {
            id: "usage",
            header: "CPU / Memory",
            cell: (p) => <UsageCell cpu={p.cpuUsageMillicores} memory={p.memoryUsageBytes} />,
            sort: (p) => p.cpuUsageMillicores ?? -1,
          },
          {
            id: "node",
            header: "IP / Node",
            cell: (p) => (
              <div>
                <Mono>{p.podIp}</Mono>
                <div className="max-w-32 truncate text-[10px] text-muted-foreground">
                  {p.nodeName ?? "—"}
                </div>
              </div>
            ),
            sort: (p) => p.nodeName ?? "",
          },
        ]}
        rowActions={(p) => (
          <>
            <IconButton
              icon="shell"
              label={
                p.status === "Running" ? `Shell in ${p.meta.name}` : `${p.meta.name} is not running`
              }
              disabled={p.status !== "Running"}
              onClick={() =>
                openShell({
                  clusterId,
                  namespace: p.meta.namespace ?? "",
                  pod: p.meta.name,
                  containers: p.containers,
                })
              }
            />
            <IconButton icon="logs" label={`Logs of ${p.meta.name}`} onClick={() => setLogsOf(p)} />
          </>
        )}
      />
      <PodLogsSheet
        clusterId={clusterId}
        pod={logsOf}
        onOpenChange={(open) => !open && setLogsOf(null)}
      />
    </>
  )
}
