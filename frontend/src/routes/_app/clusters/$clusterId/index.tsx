import { Link, createFileRoute } from "@tanstack/react-router"
import { ArrowRight, CircleCheck, TriangleAlert } from "lucide-react"
import { useState } from "react"

import { MetricCard } from "@/components/shared/metric-card"
import { useGetClusterById } from "@/hooks/api/use-cluster"
import { useGetEvents, useGetNodes, useGetPods } from "@/hooks/api/use-kube"
import { formatAgo, percent } from "@/lib/format"
import { cn } from "@/lib/utils"

// Ported from the KubeLens reference (ClusterOverview), wired to TimeOps hooks and theme tokens.
export const Route = createFileRoute("/_app/clusters/$clusterId/")({
  component: ClusterOverviewPage,
})

function ClusterOverviewPage() {
  const { clusterId } = Route.useParams()
  const { ns } = Route.useSearch()
  const { data: cluster } = useGetClusterById(clusterId)
  const { data: nodes = [] } = useGetNodes(clusterId)
  const { data: pods = [] } = useGetPods(clusterId, ns)
  const { data: events = [] } = useGetEvents(clusterId, ns)
  const [eventFilter, setEventFilter] = useState<"all" | "warning">("all")

  if (!cluster) return null
  const m = cluster.metrics
  const cpuPct = percent(m.cpuUsedCores, m.cpuCapacityCores)
  const memPct = percent(m.memoryUsedGiB, m.memoryCapacityGiB)
  const podPct = percent(m.pods, m.podCapacity)
  const diskPct = percent(m.storageUsedGiB, m.storageCapacityGiB)

  const runningPods = pods.filter((p) => p.phase === "Running" || p.phase === "Succeeded").length
  const pendingPods = pods.filter((p) => p.phase === "Pending").length
  const failedPods = pods.filter(
    (p) => p.phase === "Failed" || p.phase === "CrashLoopBackOff"
  ).length
  const filteredEvents =
    eventFilter === "warning" ? events.filter((e) => e.type === "Warning") : events
  const share = (count: number) => `${(count / Math.max(pods.length, 1)) * 100}%`

  return (
    <div className="space-y-5 p-5">
      {/* Cluster meta header */}
      <div className="flex flex-col justify-between gap-3 border-b pb-3 sm:flex-row sm:items-center">
        <div>
          <div className="flex items-center gap-2">
            <h1 className="text-xl font-bold tracking-tight">{cluster.name}</h1>
            <span className="rounded border border-info/20 bg-info/10 px-2 py-0.5 font-mono text-[11px] text-info">
              {cluster.version}
            </span>
            <span className="text-[11px] text-muted-foreground">· {cluster.location}</span>
          </div>
          <p className="mt-1 font-mono text-xs text-muted-foreground">
            API Endpoint: {cluster.endpoint}
          </p>
        </div>

        <div className="flex items-center gap-2 rounded-lg border bg-card px-3 py-1.5 text-xs">
          <span className="mr-1 text-[11px] font-medium text-muted-foreground">Control Plane:</span>
          <div className="flex items-center gap-3 font-mono text-[11px]">
            <ControlPlaneItem ok={cluster.controlPlane.api} label="API" title="Kube API server" />
            <ControlPlaneItem ok={cluster.controlPlane.etcd} label="etcd" title="Datastore" />
            <ControlPlaneItem ok={cluster.controlPlane.scheduler} label="Sched" title="Scheduler" />
            <ControlPlaneItem ok={cluster.controlPlane.dns} label="DNS" title="CoreDNS" />
          </div>
        </div>
      </div>

      {/* Metric cards */}
      <div className="grid grid-cols-1 gap-4 sm:grid-cols-2 lg:grid-cols-4">
        <MetricCard
          title="CPU Cores Allocation"
          currentValue={m.cpuUsedCores.toFixed(1)}
          totalValue={m.cpuCapacityCores.toFixed(0)}
          unit="cores"
          percentage={cpuPct}
          history={m.history.cpu}
          accent="blue"
          subText={`Requested: ${m.cpuRequestedCores.toFixed(1)} cores`}
        />
        <MetricCard
          title="Memory Allocation"
          currentValue={m.memoryUsedGiB.toFixed(1)}
          totalValue={m.memoryCapacityGiB.toFixed(0)}
          unit="GiB"
          percentage={memPct}
          history={m.history.memory}
          accent="purple"
          subText={`Allocatable: ${m.memoryAllocatableGiB} GiB`}
        />
        <MetricCard
          title="Pod Density"
          currentValue={m.pods}
          totalValue={m.podCapacity}
          unit="pods"
          percentage={podPct}
          history={m.history.pods}
          accent={podPct > 80 ? "amber" : "emerald"}
          subText={`${nodes.length} nodes`}
        />
        <MetricCard
          title="Cluster Storage (PV/PVC)"
          currentValue={m.storageUsedGiB}
          totalValue={m.storageCapacityGiB}
          unit="GiB"
          percentage={diskPct}
          history={m.history.storage}
          accent="emerald"
          subText={`Network: ↓${m.networkRxMBps}MB/s ↑${m.networkTxMBps}MB/s`}
        />
      </div>

      {/* Workload status & node resource utilization */}
      <div className="grid grid-cols-1 gap-4 lg:grid-cols-3">
        <div className="flex flex-col justify-between rounded-lg border bg-card p-4 shadow-sm">
          <div>
            <div className="mb-3 flex items-center justify-between">
              <span className="text-xs font-semibold">Workload Distribution</span>
              <Link
                to="/clusters/$clusterId/pods"
                params={{ clusterId }}
                search={{ ns }}
                className="flex items-center gap-1 text-[11px] font-medium text-info hover:opacity-80"
              >
                <span>View All Pods</span>
                <ArrowRight className="size-3" />
              </Link>
            </div>

            <div className="space-y-3">
              <div className="flex items-center justify-between font-mono text-xs">
                <span className="flex items-center gap-1.5 text-success">
                  <span className="size-2 rounded-full bg-success" />
                  Running ({runningPods})
                </span>
                <span className="flex items-center gap-1.5 text-info">
                  <span className="size-2 rounded-full bg-chart-1" />
                  Pending ({pendingPods})
                </span>
                <span className="flex items-center gap-1.5 text-destructive">
                  <span className="size-2 rounded-full bg-destructive" />
                  Degraded ({failedPods})
                </span>
              </div>

              <div className="flex h-2 w-full overflow-hidden rounded-full bg-muted">
                <div
                  className="h-full bg-success transition-all"
                  style={{ width: share(runningPods) }}
                />
                <div
                  className="h-full bg-chart-1 transition-all"
                  style={{ width: share(pendingPods) }}
                />
                <div
                  className="h-full bg-destructive transition-all"
                  style={{ width: share(failedPods) }}
                />
              </div>

              <div className="grid grid-cols-3 gap-2 border-t pt-2 text-center font-mono">
                <QuickCount
                  value={cluster.counts.deployments}
                  label="Deployments"
                  clusterId={clusterId}
                  page="deployments"
                  ns={ns}
                />
                <QuickCount
                  value={cluster.counts.services}
                  label="Services"
                  clusterId={clusterId}
                  page="services"
                  ns={ns}
                />
                <QuickCount
                  value={nodes.length}
                  label="Nodes"
                  clusterId={clusterId}
                  page="nodes"
                  ns={ns}
                />
              </div>
            </div>
          </div>
        </div>

        <div className="flex flex-col justify-between rounded-lg border bg-card p-4 shadow-sm lg:col-span-2">
          <div className="mb-3 flex items-center justify-between">
            <span className="text-xs font-semibold">Node Resource Utilization</span>
            <Link
              to="/clusters/$clusterId/nodes"
              params={{ clusterId }}
              search={{ ns }}
              className="flex items-center gap-1 text-[11px] font-medium text-info hover:opacity-80"
            >
              <span>Manage Nodes</span>
              <ArrowRight className="size-3" />
            </Link>
          </div>

          <div className="space-y-3">
            {nodes.map((node) => {
              const nodeCpuPct = percent(node.cpuUsedCores, node.cpuCapacityCores)
              const nodeMemPct = percent(node.memoryUsedGiB, node.memoryCapacityGiB)
              return (
                <div
                  key={node.name}
                  className="flex flex-col justify-between gap-3 rounded border border-border/80 bg-background/60 p-2.5 text-xs sm:flex-row sm:items-center"
                >
                  <div className="min-w-[180px]">
                    <div className="flex items-center gap-1.5">
                      <span
                        className={cn(
                          "size-2 rounded-full",
                          node.status === "Ready" ? "bg-success" : "bg-warning"
                        )}
                      />
                      <span className="truncate font-semibold">{node.name}</span>
                    </div>
                    <span className="font-mono text-[11px] text-muted-foreground">
                      {node.roles.join(", ")} · {node.internalIp}
                    </span>
                  </div>

                  <NodeMeter
                    label="CPU"
                    detail={`${node.cpuUsedCores.toFixed(1)} / ${node.cpuCapacityCores} cores (${nodeCpuPct}%)`}
                    pct={nodeCpuPct}
                    barClassName={nodeCpuPct > 80 ? "bg-chart-4" : "bg-chart-1"}
                  />
                  <NodeMeter
                    label="Mem"
                    detail={`${node.memoryUsedGiB.toFixed(1)} / ${node.memoryCapacityGiB} GiB (${nodeMemPct}%)`}
                    pct={nodeMemPct}
                    barClassName="bg-chart-2"
                  />

                  <div className="shrink-0 text-right font-mono text-xs text-foreground/80">
                    <span>{node.pods}</span>
                    <span className="text-muted-foreground">/{node.podCapacity} pods</span>
                  </div>
                </div>
              )
            })}
          </div>
        </div>
      </div>

      {/* Cluster event stream */}
      <div className="rounded-lg border bg-card p-4 shadow-sm">
        <div className="mb-3 flex items-center justify-between">
          <div className="flex items-center gap-2">
            <span className="text-xs font-semibold">Cluster Events Stream</span>
            <span className="rounded bg-muted px-1.5 font-mono text-[11px] text-muted-foreground">
              {filteredEvents.length} events
            </span>
          </div>

          <div className="flex items-center gap-2">
            <div className="flex items-center rounded border border-input bg-muted p-0.5 text-[10px]">
              <button
                type="button"
                onClick={() => setEventFilter("all")}
                className={cn(
                  "rounded px-2 py-0.5 transition-colors",
                  eventFilter === "all"
                    ? "bg-primary font-semibold text-primary-foreground"
                    : "text-muted-foreground hover:text-foreground"
                )}
              >
                All Events
              </button>
              <button
                type="button"
                onClick={() => setEventFilter("warning")}
                className={cn(
                  "rounded px-2 py-0.5 transition-colors",
                  eventFilter === "warning"
                    ? "bg-chart-4 font-semibold text-background"
                    : "text-muted-foreground hover:text-foreground"
                )}
              >
                Warnings Only
              </button>
            </div>
            <Link
              to="/clusters/$clusterId/events"
              params={{ clusterId }}
              search={{ ns }}
              className="text-[11px] font-medium text-info hover:opacity-80"
            >
              Open Full Stream
            </Link>
          </div>
        </div>

        <div className="divide-y divide-border/60 overflow-hidden rounded border border-border/80">
          {filteredEvents.slice(0, 5).map((event) => (
            <div
              key={event.id}
              className="flex items-start justify-between gap-3 bg-background/40 p-2.5 text-xs transition-colors hover:bg-card/60"
            >
              <div className="flex items-start gap-2.5 truncate">
                {event.type === "Warning" ? (
                  <TriangleAlert className="mt-0.5 size-4 shrink-0 text-warning" />
                ) : (
                  <CircleCheck className="mt-0.5 size-4 shrink-0 text-success" />
                )}
                <div className="truncate">
                  <div className="flex items-center gap-2">
                    <span className="font-mono text-[11px] font-semibold">{event.reason}</span>
                    <span className="truncate font-mono text-[11px] text-muted-foreground">
                      ({event.object})
                    </span>
                    {event.namespace && (
                      <span className="text-muted-foreground">· ns: {event.namespace}</span>
                    )}
                  </div>
                  <p className="mt-0.5 truncate text-xs text-foreground/80">{event.message}</p>
                </div>
              </div>

              <div className="flex shrink-0 items-center gap-2 font-mono text-[11px] text-muted-foreground">
                {event.count > 1 && (
                  <span className="rounded bg-muted px-1.5 py-0.5 text-warning">
                    x{event.count}
                  </span>
                )}
                <span>{formatAgo(event.lastSeenAt)}</span>
              </div>
            </div>
          ))}
        </div>
      </div>
    </div>
  )
}

function ControlPlaneItem({ ok, label, title }: { ok: boolean; label: string; title: string }) {
  return (
    <span
      className={cn("flex items-center gap-1", ok ? "text-success" : "text-warning")}
      title={title}
    >
      {ok ? <CircleCheck className="size-3.5" /> : <TriangleAlert className="size-3.5" />}
      {label}
    </span>
  )
}

function QuickCount({
  value,
  label,
  clusterId,
  page,
  ns,
}: {
  value: number
  label: string
  clusterId: string
  page: string
  ns?: string
}) {
  return (
    <Link
      to="/clusters/$clusterId/$resource"
      params={{ clusterId, resource: page }}
      search={{ ns }}
      className="rounded bg-background/60 p-2 transition-colors hover:bg-muted/60"
    >
      <p className="text-base font-bold">{value}</p>
      <p className="font-sans text-[10px] text-muted-foreground">{label}</p>
    </Link>
  )
}

function NodeMeter({
  label,
  detail,
  pct,
  barClassName,
}: {
  label: string
  detail: string
  pct: number
  barClassName: string
}) {
  return (
    <div className="w-32">
      <div className="mb-0.5 flex justify-between font-mono text-[10px] text-muted-foreground">
        <span>{label}</span>
        <span>{detail}</span>
      </div>
      <div className="h-1.5 w-full overflow-hidden rounded-full bg-muted">
        <div
          className={cn("h-full rounded-full", barClassName)}
          style={{ width: `${Math.min(pct, 100)}%` }}
        />
      </div>
    </div>
  )
}
