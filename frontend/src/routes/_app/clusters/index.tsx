import { Link, createFileRoute } from "@tanstack/react-router"
import { ArrowRight } from "lucide-react"

import { UsageBar } from "@/components/shared/metric-card"
import { PageHeader } from "@/components/shared/page-header"
import { QueryState } from "@/components/shared/query-state"
import { StatusDot, ToneBadge } from "@/components/shared/status"
import { Card, CardContent, CardHeader, CardTitle } from "@/components/ui/card"
import { useGetClusterList } from "@/hooks/api/use-cluster"
import { percent } from "@/lib/format"

export const Route = createFileRoute("/_app/clusters/")({
  component: ClustersPage,
})

function ClustersPage() {
  const { data: clusters, isLoading, error } = useGetClusterList()

  const totals = clusters?.reduce(
    (t, c) => ({
      nodes: t.nodes + c.nodeCount,
      pods: t.pods + c.metrics.pods,
      cpuUsed: t.cpuUsed + c.metrics.cpuUsedCores,
      cpu: t.cpu + c.metrics.cpuCapacityCores,
      memUsed: t.memUsed + c.metrics.memoryUsedGiB,
      mem: t.mem + c.metrics.memoryCapacityGiB,
    }),
    { nodes: 0, pods: 0, cpuUsed: 0, cpu: 0, memUsed: 0, mem: 0 }
  )

  return (
    <div className="space-y-5 p-5">
      <PageHeader
        title="Clusters"
        meta={clusters && <ToneBadge tone="info">{clusters.length} clusters</ToneBadge>}
        description="Clusters TimeOps provisioned and clusters imported from a kubeconfig."
      />
      <QueryState isLoading={isLoading} error={error} />

      {totals && (
        <div className="grid gap-4 sm:grid-cols-2 xl:grid-cols-4">
          <Summary label="Nodes" value={`${totals.nodes}`} />
          <Summary label="Pods" value={`${totals.pods}`} />
          <Summary
            label="CPU"
            value={`${totals.cpuUsed.toFixed(1)} / ${totals.cpu} cores`}
            pct={percent(totals.cpuUsed, totals.cpu)}
          />
          <Summary
            label="Memory"
            value={`${totals.memUsed.toFixed(1)} / ${totals.mem} GiB`}
            pct={percent(totals.memUsed, totals.mem)}
            bar="bg-chart-2"
          />
        </div>
      )}

      <div className="grid gap-4 lg:grid-cols-2 2xl:grid-cols-3">
        {clusters?.map((cluster) => {
          const m = cluster.metrics
          return (
            <Card key={cluster.id}>
              <CardHeader>
                <CardTitle className="flex items-center gap-2">
                  <StatusDot status={cluster.status} />
                  <span className="truncate">{cluster.name}</span>
                  <ToneBadge tone="warning" className="uppercase">
                    {cluster.distribution}
                  </ToneBadge>
                  <ToneBadge tone={cluster.source === "provisioned" ? "success" : "muted"}>
                    {cluster.source}
                  </ToneBadge>
                </CardTitle>
                <p className="truncate font-mono text-xs text-muted-foreground">
                  {cluster.version} · {cluster.endpoint}
                </p>
              </CardHeader>
              <CardContent className="space-y-3">
                <Usage
                  label="CPU"
                  detail={`${m.cpuUsedCores} / ${m.cpuCapacityCores} cores`}
                  pct={percent(m.cpuUsedCores, m.cpuCapacityCores)}
                />
                <Usage
                  label="Memory"
                  detail={`${m.memoryUsedGiB} / ${m.memoryCapacityGiB} GiB`}
                  pct={percent(m.memoryUsedGiB, m.memoryCapacityGiB)}
                  bar="bg-chart-2"
                />
                <div className="flex items-center justify-between pt-1 text-xs text-muted-foreground">
                  <span>
                    {cluster.nodeCount} nodes · {m.pods} pods
                  </span>
                  <Link
                    to="/clusters/$clusterId"
                    params={{ clusterId: cluster.id }}
                    className="flex items-center gap-1 text-primary hover:underline"
                  >
                    Open <ArrowRight className="size-3.5" />
                  </Link>
                </div>
              </CardContent>
            </Card>
          )
        })}
      </div>
    </div>
  )
}

function Summary({
  label,
  value,
  pct,
  bar,
}: {
  label: string
  value: string
  pct?: number
  bar?: string
}) {
  return (
    <Card size="sm">
      <CardContent className="space-y-2">
        <p className="text-sm text-muted-foreground">{label}</p>
        <p className="font-mono text-lg font-semibold">{value}</p>
        {pct !== undefined && <UsageBar value={pct} className={bar} />}
      </CardContent>
    </Card>
  )
}

function Usage({
  label,
  detail,
  pct,
  bar,
}: {
  label: string
  detail: string
  pct: number
  bar?: string
}) {
  return (
    <div className="space-y-1.5">
      <div className="flex justify-between text-xs">
        <span className="text-muted-foreground">{label}</span>
        <span className="font-mono">{detail}</span>
      </div>
      <UsageBar value={pct} className={bar} />
    </div>
  )
}
