import { Link, createFileRoute } from "@tanstack/react-router"

import { PageHeader } from "@/components/shared/page-header"
import { QueryState } from "@/components/shared/query-state"
import { RunStatusBadge, StatusDot } from "@/components/shared/status"
import { Card, CardContent, CardHeader, CardTitle } from "@/components/ui/card"
import { useGetClusterList } from "@/hooks/api/use-cluster"
import { useGetRunList } from "@/hooks/api/use-run"
import { useGetServerList } from "@/hooks/api/use-server"
import { useWorkspaceId } from "@/hooks/use-workspace-id"
import { formatAgo } from "@/lib/format"

export const Route = createFileRoute("/_app/")({
  component: OverviewPage,
})

function OverviewPage() {
  const workspaceId = useWorkspaceId()
  const servers = useGetServerList(workspaceId)
  const clusters = useGetClusterList()
  const runs = useGetRunList(workspaceId)

  const nodeCount = clusters.data?.reduce((sum, c) => sum + c.nodeCount, 0) ?? 0
  const runningRuns = runs.data?.filter((r) => r.status === "running").length ?? 0

  return (
    <div className="space-y-5 p-5">
      <PageHeader
        title="Overview"
        description="Servers, clusters and recent activity across your infrastructure."
      />

      <div className="grid gap-4 sm:grid-cols-2 xl:grid-cols-4">
        <Stat
          label="Servers"
          value={servers.data?.length}
          hint={`${servers.data?.filter((s) => s.status === "ready").length ?? 0} ready`}
        />
        <Stat
          label="Clusters"
          value={clusters.data?.length}
          hint={`${clusters.data?.filter((c) => c.source === "provisioned").length ?? 0} provisioned by TimeOps`}
        />
        <Stat
          label="Nodes"
          value={clusters.data ? nodeCount : undefined}
          hint="across all clusters"
        />
        <Stat
          label="Runs in progress"
          value={runs.data ? runningRuns : undefined}
          hint={`${runs.data?.length ?? 0} recent runs`}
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
                <StatusDot status={cluster.status} />
                <span className="flex-1 truncate text-sm font-medium">{cluster.name}</span>
                <span className="font-mono text-xs text-muted-foreground">{cluster.version}</span>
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
            {runs.data?.slice(0, 5).map((run) => (
              <Link
                key={run.id}
                to="/runs/$runId"
                params={{ runId: run.id }}
                className="flex items-center gap-3 rounded-md px-2 py-2 hover:bg-muted/50"
              >
                <span className="font-mono text-xs text-muted-foreground">{run.profile}</span>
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
