import { Link, createFileRoute } from "@tanstack/react-router"

import { PageHeader } from "@/components/shared/page-header"
import { QueryState } from "@/components/shared/query-state"
import { RunStatusBadge, StatusDot } from "@/components/shared/status"
import { Card, CardContent, CardHeader, CardTitle } from "@/components/ui/card"
import { useGetClusterList } from "@/hooks/api/use-cluster"
import { clusterHealth } from "@/lib/cluster"
import { useGetRunList } from "@/hooks/api/use-run"
import { useGetServerList } from "@/hooks/api/use-server"
import { useWorkspaceId } from "@/hooks/use-workspace-id"
import { formatAgo } from "@/lib/format"

export const Route = createFileRoute("/_app/")({
  component: OverviewPage,
})

const RECENT_RUNS = 5

function OverviewPage() {
  const workspaceId = useWorkspaceId()
  // Counts only: one row is enough to get each total.
  const servers = useGetServerList(workspaceId, { pageSize: 1 })
  const readyServers = useGetServerList(workspaceId, { status: "ready", pageSize: 1 })
  const clusters = useGetClusterList(workspaceId)
  const runs = useGetRunList(workspaceId, { pageSize: RECENT_RUNS })
  // Only the count is needed: one row is enough to get the total.
  const running = useGetRunList(workspaceId, { status: "running", pageSize: 1 })

  const nodeCount = clusters.data?.reduce((sum, c) => sum + c.nodeCount, 0) ?? 0

  return (
    <div className="space-y-5 p-5">
      <PageHeader
        title="Overview"
        description="Servers, clusters and recent activity across your infrastructure."
      />

      <div className="grid gap-4 sm:grid-cols-2 xl:grid-cols-4">
        <Stat
          label="Servers"
          value={servers.data?.total}
          hint={`${readyServers.data?.total ?? 0} ready`}
        />
        <Stat
          label="Clusters"
          value={clusters.data?.length}
          hint={`${clusters.data?.filter((c) => c.status === "ready").length ?? 0} ready`}
        />
        <Stat
          label="Nodes"
          value={clusters.data ? nodeCount : undefined}
          hint="across all clusters"
        />
        <Stat
          label="Runs in progress"
          value={running.data?.total}
          hint={`${runs.data?.total ?? 0} runs in all`}
        />
      </div>

      <div className="grid gap-4 lg:grid-cols-2">
        <Card>
          <CardHeader className="flex-row items-center justify-between">
            <CardTitle>Clusters</CardTitle>
            <Link to="/clusters" className="text-xs text-primary hover:underline">
              View all
            </Link>
          </CardHeader>
          <CardContent className="space-y-1">
            <QueryState isLoading={clusters.isLoading} error={clusters.error} rows={3} />
            {clusters.data?.map((cluster) => (
              <Link
                key={cluster.id}
                to="/clusters/$clusterId"
                params={{ clusterId: cluster.id }}
                className="flex items-center gap-3 rounded-md px-2 py-2 hover:bg-muted/50"
              >
                <StatusDot status={clusterHealth(cluster.status)} />
                <span className="flex-1 truncate text-sm font-medium">{cluster.name}</span>
                <span className="font-mono text-xs text-muted-foreground">
                  {cluster.kubeVersion}
                </span>
                <span className="w-16 text-right text-xs text-muted-foreground">
                  {cluster.nodeCount} nodes
                </span>
              </Link>
            ))}
          </CardContent>
        </Card>

        <Card>
          <CardHeader className="flex-row items-center justify-between">
            <CardTitle>Recent runs</CardTitle>
            <Link to="/runs" className="text-xs text-primary hover:underline">
              View all
            </Link>
          </CardHeader>
          <CardContent className="space-y-1">
            <QueryState isLoading={runs.isLoading} error={runs.error} rows={3} />
            {runs.data?.items.map((run) => (
              <Link
                key={run.id}
                to="/runs/$runId"
                params={{ runId: run.id }}
                className="flex items-center gap-3 rounded-md px-2 py-2 hover:bg-muted/50"
              >
                <span className="font-mono text-xs text-subtle-foreground">{run.profile}</span>
                <span className="flex-1 truncate text-sm">{run.serverName}</span>
                <RunStatusBadge status={run.status} />
                <span className="w-16 text-right text-xs text-muted-foreground">
                  {formatAgo(run.queuedAt)}
                </span>
              </Link>
            ))}
          </CardContent>
        </Card>
      </div>
    </div>
  )
}

function Stat({ label, value, hint }: { label: string; value?: number; hint: string }) {
  return (
    <Card size="sm">
      <CardContent>
        <p className="text-sm text-muted-foreground">{label}</p>
        <p className="mt-1 font-mono text-3xl font-semibold">{value ?? "–"}</p>
        <p className="mt-1 text-xs text-muted-foreground">{hint}</p>
      </CardContent>
    </Card>
  )
}
